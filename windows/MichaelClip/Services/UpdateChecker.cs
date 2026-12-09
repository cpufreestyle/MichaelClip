using System.Net.Http;
using System.Text.Json;

namespace MichaelClip.Services;

// MARK: - Update check
// Deliberately "check only": the app never downloads or replaces its own
// executable while it is running (Windows locks the file, and a half-written
// exe is worse than an old one). A check failure is silent — being offline
// must never make the app look broken.

public sealed record UpdateInfo(
    bool Available, string Version, string ReleaseUrl, string DownloadUrl, bool Checked = false)
{
    /// A failed check: distinct from a successful check that found nothing.
    public static readonly UpdateInfo None = new(false, "", "", "", false);
    public static readonly UpdateInfo Fresh = new(false, "", "", "", true);
}

public static class UpdateChecker
{
    public const string LatestUrl =
        "https://api.github.com/repos/cpufreestyle/MichaelClip/releases/latest";
    public const string ReleasesUrl =
        "https://github.com/cpufreestyle/MichaelClip/releases/latest";

    private const string UserAgent = "MichaelClip-Updater";

    /// Fetches the newest GitHub release and compares its tag with
    /// <paramref name="currentVersion"/>. Returns None on any failure.
    /// An HttpClient can be injected so tests use a fake handler.
    public static async Task<UpdateInfo> CheckAsync(
        string currentVersion, HttpClient? client = null, CancellationToken ct = default)
    {
        var owned = client is null;
        client ??= new HttpClient { Timeout = TimeSpan.FromSeconds(6) };
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, LatestUrl);
            request.Headers.UserAgent.ParseAdd(UserAgent);
            request.Headers.Accept.ParseAdd("application/vnd.github+json");
            using var response = await client.SendAsync(
                request, HttpCompletionOption.ResponseHeadersRead, ct);
            if (!response.IsSuccessStatusCode) return UpdateInfo.None;
            var json = await response.Content.ReadAsStringAsync(ct);
            return Parse(currentVersion, json);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Offline, proxy error, malformed JSON: all mean "no news".
            return UpdateInfo.None;
        }
        finally
        {
            if (owned) client.Dispose();
        }
    }

    /// Pure parser, separated from I/O so version and asset rules are testable.
    public static UpdateInfo Parse(string currentVersion, string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (!root.TryGetProperty("tag_name", out var tagElement)) return UpdateInfo.None;
            var tag = tagElement.GetString() ?? "";
            if (!IsNewer(currentVersion, tag)) return UpdateInfo.Fresh;

            var releaseUrl = root.TryGetProperty("html_url", out var html)
                ? html.GetString() ?? ReleasesUrl
                : ReleasesUrl;

            // Prefer the self-contained Windows zip. Other platforms' assets,
            // source archives and installer stubs must not be picked.
            var downloadUrl = "";
            if (root.TryGetProperty("assets", out var assets)
                && assets.ValueKind == JsonValueKind.Array)
            {
                foreach (var asset in assets.EnumerateArray())
                {
                    var name = asset.TryGetProperty("name", out var n)
                        ? n.GetString() ?? "" : "";
                    var url = asset.TryGetProperty("browser_download_url", out var u)
                        ? u.GetString() ?? "" : "";
                    if (url.Length > 0
                        && name.Contains("win-x64", StringComparison.OrdinalIgnoreCase)
                        && name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                    {
                        downloadUrl = url;
                        break;
                    }
                }
            }
            return new UpdateInfo(true, tag, releaseUrl, downloadUrl, true);
        }
        catch (JsonException)
        {
            return UpdateInfo.None;
        }
    }

    /// Compares versions after dropping a leading "v" and any prerelease
    /// suffix. Unknown formats lose the comparison rather than causing a
    /// false "new version available" pop-up.
    public static bool IsNewer(string current, string latest)
    {
        if (!TryVersion(current, out var a) || !TryVersion(latest, out var b)) return false;
        return b.CompareTo(a) > 0;
    }

    private static bool TryVersion(string text, out Version version)
    {
        version = new Version(0, 0, 0);
        if (string.IsNullOrWhiteSpace(text)) return false;
        var core = text.Trim().TrimStart('v', 'V').Split('-')[0];
        var parts = core.Split('.');
        if (parts.Length is < 2 or > 4) return false;
        var numbers = new int[4];
        for (var i = 0; i < parts.Length; i++)
        {
            if (!int.TryParse(parts[i], out numbers[i])) return false;
        }
        version = new Version(numbers[0], numbers[1], numbers[2], numbers[3]);
        return true;
    }
}
