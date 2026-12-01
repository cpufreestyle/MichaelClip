using System.Globalization;
using System.Windows.Media;

namespace MichaelClip.Models;

// MARK: - Paste card view model, mirrors PasteboardContentView item shape.
// Adds the per-type colour chip and icon used in the list row, resolved from
// PasteType (same palette as macOS ColorTokens).
//
// Every display string is computed once in the constructor: the row template
// binds Title, Subtitle, TypeIcon and TypeColor, and re-deriving those on each
// binding evaluation (500 rows × several passes) was pure overhead.
public sealed class PasteCardVm
{
    public PasteData Data { get; }

    public long Id { get; }

    /// Capture time the cached strings were built from. A repeat copy of the
    /// same content bumps this, which tells the list the row has to be rebuilt
    /// so its relative time is not stale.
    public long CreatedAt { get; }

    /// Raw payload, kept for copy/relay actions.
    public string Text { get; }

    /// One-line headline shown in the list.
    public string Title { get; }

    /// Secondary line: source · relative time.
    public string Subtitle { get; }

    /// Right-hand label, e.g. "12 分钟前".
    public string Time { get; }

    public string Source { get; }
    public string TypeLabel { get; }

    /// Human readable size ("1.2 MB"), never the raw byte count.
    public string Size { get; }

    /// Source · type · size, used by the search window.
    public string Meta { get; }

    /// True when the row is a file-backed item, so the template can show the
    /// small "file" badge instead of a text preview.
    public bool IsFileBacked { get; }

    public PasteType Kind => Data.Type;

    public PasteCardVm(PasteData data)
    {
        Data = data;
        Id = data.Id;
        CreatedAt = data.CreateTime;
        Source = string.IsNullOrWhiteSpace(data.Source) ? "未知来源" : data.Source;
        TypeLabel = LabelFor(data.Type);
        Size = FormatSize(data.Size);
        IsFileBacked = data.Item.IsFileBacked;

        Text = data.Item.Text ?? data.Item.Url ?? data.Item.Color ?? "";
        Title = BuildTitle(data);
        Time = RelativeTime(data.CreateTime);
        // Time gets its own right-hand column, so the sub-line carries the
        // provenance instead of repeating the timestamp.
        Meta = $"{Source} · {TypeLabel} · {Size}";
        Subtitle = Meta;
    }

    private static string BuildTitle(PasteData data)
    {
        var text = data.Item.Text;
        if (!string.IsNullOrWhiteSpace(text))
        {
            // Collapse newlines/tabs so a multi-line paste stays one row high.
            var flat = text.Replace('\r', ' ').Replace('\n', ' ').Replace('\t', ' ').Trim();
            return flat.Length > 240 ? flat[..240] + "…" : flat;
        }

        if (!string.IsNullOrWhiteSpace(data.Item.Url)) return data.Item.Url!;
        if (data.Type == PasteType.Color && !string.IsNullOrWhiteSpace(data.Item.Color))
            return data.Item.Color!;

        var files = data.Item.RelativePathList;
        if (files is { Count: > 0 })
        {
            var name = System.IO.Path.GetFileName(files[0]);
            return files.Count > 1 ? $"{name}  等 {files.Count} 个文件" : name;
        }

        if (data.Type == PasteType.Image) return "图片";
        return string.IsNullOrWhiteSpace(data.SearchContent) ? "(空)" : data.SearchContent!;
    }

    private static string LabelFor(PasteType type) => type switch
    {
        PasteType.Text => "文本",
        PasteType.Url => "链接",
        PasteType.Html => "网页",
        PasteType.Color => "颜色",
        PasteType.Image => "图片",
        PasteType.File => "文件",
        PasteType.Rtf => "富文本",
        _ => "其他"
    };

    private static string FormatSize(long bytes)
    {
        if (bytes <= 0) return "0 B";
        if (bytes < 1024) return $"{bytes} B";
        if (bytes < 1024 * 1024) return string.Format(CultureInfo.InvariantCulture, "{0:0.#} KB", bytes / 1024.0);
        if (bytes < 1024L * 1024 * 1024) return string.Format(CultureInfo.InvariantCulture, "{0:0.#} MB", bytes / 1048576.0);
        return string.Format(CultureInfo.InvariantCulture, "{0:0.##} GB", bytes / 1073741824.0);
    }

    private static string RelativeTime(long ms)
    {
        if (ms <= 0) return "";
        var when = DateTimeOffset.FromUnixTimeMilliseconds(ms).ToLocalTime();
        var delta = DateTimeOffset.Now - when;
        if (delta.TotalSeconds < 45) return "刚刚";
        if (delta.TotalMinutes < 60) return $"{(int)delta.TotalMinutes} 分钟前";
        if (delta.TotalHours < 24) return $"{(int)delta.TotalHours} 小时前";
        if (delta.TotalDays < 30) return $"{(int)delta.TotalDays} 天前";
        return when.ToString("yyyy-MM-dd");
    }

    // Frozen brushes: one instance shared by every row of that type instead of
    // a new SolidColorBrush per binding evaluation (which also kept the
    // dispatcher busy creating and collecting them).
    private static readonly Brush TextBrush = Freeze(0x60, 0xA5, 0xFA);
    private static readonly Brush UrlBrush = Freeze(0x3B, 0x82, 0xF6);
    private static readonly Brush HtmlBrush = Freeze(0x81, 0x8C, 0xF8);
    private static readonly Brush ImageBrush = Freeze(0xF4, 0x72, 0xB6);
    private static readonly Brush FileBrush = Freeze(0xEC, 0x48, 0x99);
    private static readonly Brush ColorBrush = Freeze(0xF5, 0x9E, 0x0B);
    private static readonly Brush FallbackBrush = Freeze(0x9C, 0xA3, 0xAF);

    private static Brush Freeze(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    /// Colour of the left icon chip, per paste type.
    public Brush TypeColor => Data.Type switch
    {
        PasteType.Text => TextBrush,
        PasteType.Url => UrlBrush,
        PasteType.Html => HtmlBrush,
        PasteType.Image => ImageBrush,
        PasteType.File => FileBrush,
        PasteType.Color => ColorBrush,
        _ => FallbackBrush,
    };

    /// Segoe MDL2 Assets glyph per paste type.
    public string TypeIcon => Data.Type switch
    {
        PasteType.Text => "\uE8FD",      // Document
        PasteType.Url => "\uE71B",       // Link
        PasteType.Html => "\uE72C",      // Web
        PasteType.Image => "\uE790",     // Picture
        PasteType.File => "\uE8B2",      // Folder
        PasteType.Rtf => "\uE8C9",       // TextField
        PasteType.Color => "\uE792",     // Color
        _ => "\uE7C3",                   // Info
    };
}