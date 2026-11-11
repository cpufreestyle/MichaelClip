using System.Text.Json.Serialization;

namespace MichaelClip.Models;

// MARK: - Paste data, mirrors com.crosspaste.paste.PasteDataEntity
// The JSON property names are the wire contract: changing them breaks
// interoperability with the macOS, iOS and Android builds.

public enum PasteType
{
    Invalid = -1,
    Text = 1,
    Url = 2,
    Html = 3,
    Color = 4,
    Image = 5,
    File = 6,
    Rtf = 7
}

public sealed class PasteItem
{
    [JsonPropertyName("hash")] public string Hash { get; set; } = "";
    [JsonPropertyName("size")] public long Size { get; set; }
    [JsonPropertyName("extraInfo")] public Dictionary<string, string> ExtraInfo { get; set; } = new();
    [JsonPropertyName("text")] public string? Text { get; set; }
    [JsonPropertyName("url")] public string? Url { get; set; }
    [JsonPropertyName("html")] public string? Html { get; set; }
    [JsonPropertyName("color")] public string? Color { get; set; }
    [JsonPropertyName("relativePathList")] public List<string>? RelativePathList { get; set; }
    [JsonPropertyName("basePath")] public string? BasePath { get; set; }

    public PasteType Type()
    {
        if (RelativePathList is { Count: > 0 } && BasePath == "files") return PasteType.File;
        if (RelativePathList is { Count: > 0 } && BasePath == "images") return PasteType.Image;
        if (!string.IsNullOrEmpty(Text)) return PasteType.Text;
        if (!string.IsNullOrEmpty(Url)) return PasteType.Url;
        if (!string.IsNullOrEmpty(Html)) return PasteType.Html;
        if (!string.IsNullOrEmpty(Color)) return PasteType.Color;
        return PasteType.Invalid;
    }

    /// MD5 of the stored JSON payload, matching the Kotlin and Swift hashes.
    public static string HashOf(string content)
    {
        using var md5 = System.Security.Cryptography.MD5.Create();
        var bytes = md5.ComputeHash(System.Text.Encoding.UTF8.GetBytes(content));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }
}

public sealed class PasteData
{
    [JsonPropertyName("id")] public long Id { get; set; }
    [JsonPropertyName("appInstanceId")] public string AppInstanceId { get; set; } = "";
    [JsonPropertyName("favorite")] public bool Favorite { get; set; }
    [JsonPropertyName("pasteAppearItem")] public PasteItem Item { get; set; } = new();
    [JsonPropertyName("pasteType")] public PasteType Type { get; set; }
    [JsonPropertyName("source")] public string Source { get; set; } = "";
    [JsonPropertyName("size")] public long Size { get; set; }
    [JsonPropertyName("hash")] public string Hash { get; set; } = "";
    [JsonPropertyName("createTime")] public long CreateTime { get; set; }
    [JsonPropertyName("pasteSearchContent")] public string? SearchContent { get; set; }
    [JsonPropertyName("pasteState")] public int State { get; set; } = 1;
    [JsonPropertyName("remote")] public bool Remote { get; set; }
}
