using System.Windows.Media;

namespace MichaelClip.Models;

// MARK: - Paste card view model, mirrors PasteboardContentView item shape.
// Adds the per-type colour chip and icon used in the list row, resolved from
// PasteType (same palette as macOS ColorTokens).
public sealed class PasteCardVm
{
    public PasteData Data { get; }

    public PasteCardVm(PasteData data) => Data = data;

    public string Text => Data.Item.Text ?? Data.Item.Url ?? Data.Item.Color ?? "";
    public string Source => Data.Source;
    public string Type => Data.Type.ToString();
    public string Size => Data.Size.ToString();
    public long Id => Data.Id;

    /// Sub-line used by the search window: source · type · size.
    public string Meta => $"{Source} · {Type} · {Size} B";

    /// Relative time shown on the right of a search result.
    public string Time
    {
        get
        {
            var ms = Data.CreateTime;
            if (ms <= 0) return "";
            var when = DateTimeOffset.FromUnixTimeMilliseconds(ms).ToLocalTime();
            var delta = DateTimeOffset.Now - when;
            if (delta.TotalMinutes < 1) return "刚刚";
            if (delta.TotalHours < 1) return $"{(int)delta.TotalMinutes} 分钟前";
            if (delta.TotalDays < 1) return $"{(int)delta.TotalHours} 小时前";
            if (delta.TotalDays < 30) return $"{(int)delta.TotalDays} 天前";
            return when.ToString("yyyy-MM-dd");
        }
    }

    /// Colour of the left icon chip, per paste type.
    public Brush TypeColor => Data.Type switch
    {
        PasteType.Text => new SolidColorBrush(Color.FromRgb(0x60, 0xA5, 0xFA)),   // blue
        PasteType.Url => new SolidColorBrush(Color.FromRgb(0x3B, 0x82, 0xF6)),   // blue
        PasteType.Html => new SolidColorBrush(Color.FromRgb(0x81, 0x8C, 0xF8)),  // indigo
        PasteType.Image => new SolidColorBrush(Color.FromRgb(0xF4, 0x72, 0xB6)), // pink
        PasteType.File => new SolidColorBrush(Color.FromRgb(0xEC, 0x48, 0x99)),  // pink
        PasteType.Rtf => new SolidColorBrush(Color.FromRgb(0xA8, 0x55, 0xF7)),   // purple
        PasteType.Color => new SolidColorBrush(Color.FromRgb(0xF4, 0x72, 0xB6)), // pink
        _ => new SolidColorBrush(Color.FromRgb(0x9C, 0xA3, 0xAF)),               // gray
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
