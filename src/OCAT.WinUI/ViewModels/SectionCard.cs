using OCAT.WinUI.Helpers;

namespace OCAT.WinUI.ViewModels;

/// <summary>概览页分区卡片的展示模型。</summary>
public sealed record SectionCard(string Key, string Title, string Subtitle, string Glyph)
{
    public static SectionCard From(SectionInfo info) =>
        new(info.Key, info.Title, info.Subtitle, info.Glyph);
}
