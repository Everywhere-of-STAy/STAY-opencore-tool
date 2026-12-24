using System.Collections.ObjectModel;
using OCAT.WinUI.Models;
using OCAT.WinUI.Services;

namespace OCAT.WinUI.ViewModels;

/// <summary>可勾选的位标志项。</summary>
public sealed class FlagItem : ObservableObject
{
    public string Name { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public uint Bit { get; init; }
    private bool _isChecked;
    public bool IsChecked { get => _isChecked; set => SetProperty(ref _isChecked, value); }
}

/// <summary>
/// 工具箱页：ASCII/HEX 转换 + 位标志参数编辑 + 新增键字段。
/// 聚合原 dlgmisc / dlgParameters / dlgnewkeyfield。
/// </summary>
public sealed class ToolboxViewModel : ObservableObject
{
    private readonly MainViewModel _main;

    // HEX 转换
    private string _asciiInput = string.Empty;
    private string _hexResult = string.Empty;
    private string _hexInput = string.Empty;
    private string _asciiResult = string.Empty;

    // 参数
    private string _paramKind = "DisplayLevel";
    private string _paramHex = "0x00000000";
    private string _paramStatus = string.Empty;

    // 新键
    private string _newKeyName = string.Empty;
    private string _newKeyType = "string";
    private string _newKeyValue = string.Empty;
    private string _newKeySection = "Misc";
    private string _newKeyStatus = string.Empty;

    // 身份生成器
    private string _serial = string.Empty;
    private string _mlb = string.Empty;
    private string _uuid = string.Empty;
    private string _rom = string.Empty;
    private string _fvPassword = string.Empty;
    private string _fvHash = string.Empty;
    private string _fvSalt = string.Empty;
    private string _identityStatus = string.Empty;

    // 全局搜索
    private string _searchQuery = string.Empty;
    private string _searchStatus = string.Empty;
    public ObservableCollection<SearchHit> SearchResults { get; } = new();

    public ObservableCollection<FlagItem> Flags { get; } = new();

    public string AsciiInput { get => _asciiInput; set => SetProperty(ref _asciiInput, value); }
    public string HexResult { get => _hexResult; set => SetProperty(ref _hexResult, value); }
    public string HexInput { get => _hexInput; set => SetProperty(ref _hexInput, value); }
    public string AsciiResult { get => _asciiResult; set => SetProperty(ref _asciiResult, value); }

    public string ParamKind { get => _paramKind; set { if (SetProperty(ref _paramKind, value)) LoadFlags(); } }
    public string ParamHex { get => _paramHex; set => SetProperty(ref _paramHex, value); }
    public string ParamStatus { get => _paramStatus; set => SetProperty(ref _paramStatus, value); }

    public string NewKeyName { get => _newKeyName; set => SetProperty(ref _newKeyName, value); }
    public string NewKeyType { get => _newKeyType; set => SetProperty(ref _newKeyType, value); }
    public string NewKeyValue { get => _newKeyValue; set => SetProperty(ref _newKeyValue, value); }
    public string NewKeySection { get => _newKeySection; set => SetProperty(ref _newKeySection, value); }
    public string NewKeyStatus { get => _newKeyStatus; set => SetProperty(ref _newKeyStatus, value); }

    public string Serial { get => _serial; set => SetProperty(ref _serial, value); }
    public string Mlb { get => _mlb; set => SetProperty(ref _mlb, value); }
    public string Uuid { get => _uuid; set => SetProperty(ref _uuid, value); }
    public string Rom { get => _rom; set => SetProperty(ref _rom, value); }
    public string FvPassword { get => _fvPassword; set => SetProperty(ref _fvPassword, value); }
    public string FvHash { get => _fvHash; set => SetProperty(ref _fvHash, value); }
    public string FvSalt { get => _fvSalt; set => SetProperty(ref _fvSalt, value); }
    public string IdentityStatus { get => _identityStatus; set => SetProperty(ref _identityStatus, value); }

    public string SearchQuery { get => _searchQuery; set => SetProperty(ref _searchQuery, value); }
    public string SearchStatus { get => _searchStatus; set => SetProperty(ref _searchStatus, value); }

    public static readonly string[] KeyTypesStatic = { "string", "integer", "data", "bool", "real", "date", "array", "dict" };
    public static readonly string[] SectionsStatic = { "Root", "ACPI", "Booter", "DeviceProperties", "Kernel", "Misc", "NVRAM", "PlatformInfo", "UEFI" };
    public static readonly string[] ParamKindsStatic = { "DisplayLevel", "ScanPolicy" };

    public string[] KeyTypes => KeyTypesStatic;
    public string[] Sections => SectionsStatic;
    public string[] ParamKinds => ParamKindsStatic;

    public RelayCommand AsciiToHexCommand { get; }
    public RelayCommand HexToAsciiCommand { get; }
    public RelayCommand RefreshFlagsCommand { get; }
    public RelayCommand ApplyFlagsCommand { get; }
    public RelayCommand AddKeyCommand { get; }
    public RelayCommand GenIdentityCommand { get; }
    public RelayCommand GenPasswordCommand { get; }
    public RelayCommand ApplyIdentityCommand { get; }
    public RelayCommand WarrantyCommand { get; }
    public RelayCommand SearchCommand { get; }

    public ToolboxViewModel(MainViewModel main)
    {
        _main = main;
        AsciiToHexCommand = new RelayCommand(_ => HexResult = HexConverter.AsciiToHex(AsciiInput));
        HexToAsciiCommand = new RelayCommand(_ => AsciiResult = HexConverter.HexToAscii(HexInput));
        RefreshFlagsCommand = new RelayCommand(_ => LoadFlagsFromValue());
        ApplyFlagsCommand = new RelayCommand(_ => ApplyFlags());
        AddKeyCommand = new RelayCommand(_ => AddKey());
        GenIdentityCommand = new RelayCommand(_ => GenIdentity());
        GenPasswordCommand = new RelayCommand(_ => GenPassword());
        ApplyIdentityCommand = new RelayCommand(_ => ApplyIdentity());
        WarrantyCommand = new RelayCommand(_ => GitHubService.OpenUrl("https://checkcoverage.apple.com/"));
        SearchCommand = new RelayCommand(_ => DoSearch());
        LoadFlags();
    }

    private void LoadFlags()
    {
        Flags.Clear();
        var defs = ParamKind == "ScanPolicy" ? ParameterService.ScanPolicy : ParameterService.DisplayLevels;
        foreach (var d in defs)
            Flags.Add(new FlagItem { Name = d.Name, Description = d.Description, Bit = d.Bit });
        LoadFlagsFromValue();
    }

    private void LoadFlagsFromValue()
    {
        var v = ParameterService.ParseValue(ParamHex);
        foreach (var f in Flags) f.IsChecked = (v & f.Bit) != 0;
    }

    private void ApplyFlags()
    {
        uint knownMask = 0;
        foreach (var f in Flags) knownMask |= f.Bit;
        uint v = 0;
        foreach (var f in Flags.Where(f => f.IsChecked)) v |= f.Bit;

        // 写回当前文档
        PlistNode? target = null;
        if (_main.Document is not null)
        {
            var misc = OcValidateService.Find(_main.Document.Root, "Misc");
            if (misc is not null)
            {
                if (ParamKind == "DisplayLevel")
                {
                    var dbg = OcValidateService.Find(misc, "Debug");
                    if (dbg is not null) target = OcValidateService.Find(dbg, "DisplayLevel");
                }
                else
                {
                    var boot = OcValidateService.Find(misc, "Boot");
                    if (boot is not null) target = OcValidateService.Find(boot, "ScanPolicy");
                }
            }
        }
        // 位标志表没有覆盖全部 32 位（SampleConfig 的 DisplayLevel=0x80000000 就属于表外位），
        // 写回时保留这些未列出的位，否则「应用」会静默抹掉原有配置。
        if (target is not null) v |= ParameterService.ParseValue(target.Scalar) & ~knownMask;
        ParamHex = ParameterService.ToHex(v);

        if (_main.Document is null) { ParamStatus = "请先打开配置文档（转换结果仍可用）。"; return; }
        if (target is not null)
        {
            // 修复【高危】：DisplayLevel / ScanPolicy 在 plist 里是 <integer>，其值必须是十进制数字文本。
            // 原实现把 "0x0000000F" 写进 integer 节点，序列化成 <integer>0x0000000F</integer>，
            // 这是非法 plist 整数——ocvalidate 报错、OpenCore 启动时也无法解析该配置。
            // UI 仍显示 hex 方便阅读，但写回文档时按节点类型转换成十进制。
            target.Scalar = target.Kind == PlistValueKind.Integer
                ? v.ToString(System.Globalization.CultureInfo.InvariantCulture)
                : ParamHex;
            _main.MarkDirty();
            ParamStatus = $"已写入 {ParamKind} = {ParamHex}" +
                (target.Kind == PlistValueKind.Integer ? $"（十进制 {v}）" : "");
        }
        else ParamStatus = $"当前文档未找到 {ParamKind} 节点，仅计算了数值。";
    }

    private void AddKey()
    {
        if (_main.Document is null) { NewKeyStatus = "请先打开配置文档。"; return; }
        if (string.IsNullOrWhiteSpace(NewKeyName)) { NewKeyStatus = "请输入键名。"; return; }

        PlistNode? section = null;
        if (NewKeySection == "Root") section = _main.Document.Root;
        else section = OcValidateService.Find(_main.Document.Root, NewKeySection);

        if (section is null) { NewKeyStatus = $"未找到分区：{NewKeySection}"; return; }
        if (section.Children.Any(c => c.Key.Equals(NewKeyName, StringComparison.OrdinalIgnoreCase)))
        {
            NewKeyStatus = "该键已存在。";
            return;
        }
        var node = NewKeyService.Create(new NewKeyRequest { KeyName = NewKeyName.Trim(), KeyType = NewKeyType, Value = NewKeyValue });
        section.Children.Add(node);
        _main.MarkDirty();
        NewKeyStatus = $"已在 {NewKeySection} 添加键“{NewKeyName}”（{NewKeyType}）。";
    }

    private void GenIdentity()
    {
        Serial = IdentityService.GenerateSerial();
        Mlb = IdentityService.GenerateMlb();
        Uuid = IdentityService.GenerateUuid();
        Rom = IdentityService.GenerateRom();
        IdentityStatus = "已生成序列号 / MLB / UUID / ROM。序列号仅用于测试，生产环境请使用真实设备序列号。";
    }

    private void GenPassword()
    {
        if (string.IsNullOrEmpty(FvPassword)) { IdentityStatus = "请先输入密码。"; return; }
        var (hash, salt) = IdentityService.GeneratePasswordHash(FvPassword);
        FvHash = hash;
        FvSalt = salt;
        IdentityStatus = "已生成 FileVault 密码哈希与盐（注意：不同 OC 版本算法可能不同，请核对）。";
    }

    private void ApplyIdentity()
    {
        if (_main.Document is null) { IdentityStatus = "请先打开配置文档。"; return; }
        var pi = OcValidateService.Find(_main.Document.Root, "PlatformInfo");
        var generic = pi is null ? null : OcValidateService.Find(pi, "Generic");
        if (generic is null) { IdentityStatus = "当前文档未找到 PlatformInfo.Generic。"; return; }

        int n = 0;
        void Set(string key, string val, bool skipEmpty = true)
        {
            if (skipEmpty && string.IsNullOrWhiteSpace(val)) return;
            var node = OcValidateService.Find(generic, key);
            if (node is null) { node = new PlistNode { Key = key, Kind = PlistValueKind.String }; generic.Children.Add(node); }
            node.Scalar = val;
            n++;
        }
        Set("SystemSerialNumber", Serial);
        Set("MLB", Mlb);
        Set("SystemUUID", Uuid);
        // OpenCore 的 PlatformInfo.Generic.ROM 是 <data>（默认 6 字节 MAC 的 base64），
        // 样例配置里就是 <data></data>；写成 <string> 十六进制文本会让 OpenCore 忽略或报错。
        var romHex = new string((Rom ?? string.Empty).Where(Uri.IsHexDigit).ToArray());
        if (romHex.Length > 0 && romHex.Length % 2 == 0 && romHex.Length <= 64)
        {
            var node = OcValidateService.Find(generic, "ROM");
            if (node is null) { node = new PlistNode { Key = "ROM", Kind = PlistValueKind.Data }; generic.Children.Add(node); }
            node.Kind = PlistValueKind.Data;
            node.Scalar = Convert.ToBase64String(Convert.FromHexString(romHex));
            n++;
        }

        if (n > 0) _main.MarkDirty();
        IdentityStatus = $"已写入 {n} 项到 PlatformInfo.Generic。";
    }

    private void DoSearch()
    {
        SearchResults.Clear();
        if (_main.Document is null) { SearchStatus = "请先打开配置文档。"; return; }
        if (string.IsNullOrWhiteSpace(SearchQuery)) { SearchStatus = "请输入搜索关键词。"; return; }
        var hits = SearchService.Search(_main.Document, SearchQuery);
        foreach (var h in hits)
            SearchResults.Add(h);
        SearchStatus = hits.Count == 0 ? "未找到匹配项。" : $"找到 {hits.Count} 处匹配。";
    }
}
