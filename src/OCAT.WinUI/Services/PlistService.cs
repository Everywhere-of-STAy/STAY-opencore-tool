using System.Text;
using System.Xml;
using System.Xml.Linq;
using OCAT.WinUI.Models;

namespace OCAT.WinUI.Services;

/// <summary>
/// Apple plist 的读写服务。
/// 移植自原项目 src/plistparser.cpp / plistserializer.cpp / pugixml.cpp 的职责，
/// 改用 .NET 的 XDocument，保留注释与全部数据类型。
/// </summary>
public static class PlistService
{
    public static PlistDocument LoadFromFile(string path)
    {
        var doc = Load(XDocument.Load(path));
        doc.FilePath = path;
        doc.Name = Path.GetFileNameWithoutExtension(path);
        return doc;
    }

    public static PlistDocument LoadFromString(string xml) => Load(XDocument.Parse(xml));

    private static PlistDocument Load(XDocument xdoc)
    {
        var result = new PlistDocument();
        var plist = xdoc.Root;
        if (plist is null || plist.Name.LocalName != "plist")
            throw new FormatException("不是有效的 plist 文件：缺少 <plist> 根节点。");

        var payload = plist.Elements().FirstOrDefault();
        result.Root = payload is null
            ? new PlistNode { Kind = PlistValueKind.Dictionary }
            : ParseNode(payload);
        return result;
    }

    private static PlistNode ParseNode(XElement element)
    {
        string? pendingComment = null;
        var node = new PlistNode();

        switch (element.Name.LocalName)
        {
            case "dict":
                node.Kind = PlistValueKind.Dictionary;
                foreach (var child in element.Nodes())
                {
                    if (child is XComment comment)
                    {
                        pendingComment = comment.Value.Trim();
                        continue;
                    }
                    if (child is not XElement el)
                        continue;

                    if (el.Name.LocalName == "key")
                    {
                        var key = el.Value;
                        // 修复：必须取紧邻的下一个元素作为值。标准 plist 中 <key> 后紧跟值节点；
                        // 旧代码用 FirstOrDefault(e => e.Name != "key") 会跳过相邻的 key，
                        // 在畸形 plist（key 缺值）时把后面的值错配给前面的 key。
                        var valueElement = el.ElementsAfterSelf().FirstOrDefault();
                        if (valueElement is null || valueElement.Name.LocalName == "key")
                            continue;
                        var childNode = ParseNode(valueElement);
                        childNode.Key = key;
                        childNode.Comment = pendingComment;
                        pendingComment = null;
                        node.Children.Add(childNode);
                    }
                }
                break;

            case "array":
                node.Kind = PlistValueKind.Array;
                foreach (var el in element.Elements())
                {
                    if (el.Name.LocalName == "key")
                        continue;
                    node.Children.Add(ParseNode(el));
                }
                break;

            case "string":
                node.Kind = PlistValueKind.String;
                node.Scalar = element.Value;
                break;

            case "integer":
                node.Kind = PlistValueKind.Integer;
                node.Scalar = element.Value;
                break;

            case "real":
                node.Kind = PlistValueKind.Real;
                node.Scalar = element.Value;
                break;

            case "true":
                node.Kind = PlistValueKind.Boolean;
                node.Scalar = "true";
                break;

            case "false":
                node.Kind = PlistValueKind.Boolean;
                node.Scalar = "false";
                break;

            case "data":
                node.Kind = PlistValueKind.Data;
                node.Scalar = element.Value;
                break;

            case "date":
                node.Kind = PlistValueKind.Date;
                node.Scalar = element.Value;
                break;

            default:
                node.Kind = PlistValueKind.String;
                node.Scalar = element.Value;
                break;
        }
        return node;
    }

    public static void SaveToFile(PlistDocument doc, string path)
    {
        // 原子写：先写同目录临时文件，完整落盘后再替换目标。
        // 直接 XmlWriter.Create(path) 会立即清空原文件，一旦磁盘满/字符非法/权限不足，
        // 用户的 config.plist 会被截断成半截，整个 EFI 配置报废。
        var fullPath = Path.GetFullPath(path);
        var dir = Path.GetDirectoryName(fullPath) ?? string.Empty;
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        var temp = Path.Combine(dir, "." + Path.GetFileName(fullPath) + "." + Guid.NewGuid().ToString("N") + ".tmp");
        var xdoc = Serialize(doc);
        var settings = new XmlWriterSettings
        {
            Encoding = new UTF8Encoding(false),
            Indent = true,
            IndentChars = "    ",
            OmitXmlDeclaration = false
        };
        try
        {
            using (var writer = XmlWriter.Create(temp, settings))
                xdoc.Save(writer);
            File.Move(temp, fullPath, true);
            doc.FilePath = path;
            doc.IsDirty = false;
        }
        finally
        {
            try { if (File.Exists(temp)) File.Delete(temp); } catch { /* 清理失败可忽略 */ }
        }
    }

    public static string ToXmlString(PlistDocument doc)
    {
        var settings = new XmlWriterSettings
        {
            Encoding = new UTF8Encoding(false),
            Indent = true,
            IndentChars = "    ",
            OmitXmlDeclaration = false
        };
        using var stream = new MemoryStream();
        using (var writer = XmlWriter.Create(stream, settings))
            Serialize(doc).Save(writer);
        return Encoding.UTF8.GetString(stream.ToArray());
    }

    private static XDocument Serialize(PlistDocument doc)
    {
        var plist = new XElement("plist", new XAttribute("version", "1.0"), SerializeNode(doc.Root));
        var xdoc = new XDocument(
            new XDocumentType("plist", "-//Apple//DTD PLIST 1.0//EN",
                "http://www.apple.com/DTDs/PropertyList-1.0.dtd", null),
            plist);
        return xdoc;
    }

    private static XElement SerializeNode(PlistNode node)
    {
        switch (node.Kind)
        {
            case PlistValueKind.Dictionary:
            {
                var dict = new XElement("dict");
                foreach (var child in node.Children)
                {
                    if (!string.IsNullOrWhiteSpace(child.Comment))
                        dict.Add(new XComment(" " + child.Comment + " "));
                    dict.Add(new XElement("key", child.Key));
                    dict.Add(SerializeNode(child));
                }
                return dict;
            }
            case PlistValueKind.Array:
            {
                var array = new XElement("array");
                foreach (var child in node.Children)
                    array.Add(SerializeNode(child));
                return array;
            }
            case PlistValueKind.Boolean:
                return new XElement(node.Scalar.Equals("true", StringComparison.OrdinalIgnoreCase) ? "true" : "false");
            case PlistValueKind.Integer:
                return new XElement("integer", string.IsNullOrEmpty(node.Scalar) ? "0" : node.Scalar);
            case PlistValueKind.Real:
                return new XElement("real", string.IsNullOrEmpty(node.Scalar) ? "0" : node.Scalar);
            case PlistValueKind.Data:
                return new XElement("data", node.Scalar);
            case PlistValueKind.Date:
                return new XElement("date", node.Scalar);
            default:
                return new XElement("string", node.Scalar);
        }
    }
}
