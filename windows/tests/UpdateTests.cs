using System.Net;
using System.Net.Http;
using System.Text;
using MichaelClip.Services;

// Update checks happen at startup on every machine, including offline ones.
// These rules keep a bad response, a proxy page or an older tag from ever
// turning into a "new version" prompt.

var failures = 0;
void Check(string name, bool ok)
{
    Console.WriteLine((ok ? "PASS " : "FAIL ") + name);
    if (!ok) failures++;
}

// --- version comparison ---
Check("same version is not newer", !UpdateChecker.IsNewer("2.2.1", "v2.2.1"));
Check("v prefix is ignored", UpdateChecker.IsNewer("2.2.1", "v2.2.2"));
Check("patch bump is detected", UpdateChecker.IsNewer("2.2.1", "2.2.3"));
Check("minor bump is detected", UpdateChecker.IsNewer("2.2.1", "2.3.0"));
Check("older tag loses", !UpdateChecker.IsNewer("2.2.1", "2.1.9"));
Check("prerelease suffix is stripped", UpdateChecker.IsNewer("2.2.1", "v2.2.2-beta.1"));
Check("short version pads with zeros", UpdateChecker.IsNewer("2.2", "2.2.0.1"));
Check("garbage tag never prompts", !UpdateChecker.IsNewer("2.2.1", "latest"));
Check("empty current never prompts", !UpdateChecker.IsNewer("", "9.9.9"));

// --- JSON parsing ---
const string newer = """
{
  "tag_name": "v2.3.0",
  "html_url": "https://github.com/cpufreestyle/MichaelClip/releases/tag/v2.3.0",
  "assets": [
    {"name": "source.tar.gz", "browser_download_url": "https://x/source.tar.gz"},
    {"name": "MichaelClip-2.3.0-win-x64.zip", "browser_download_url": "https://x/win.zip"},
    {"name": "MichaelClip-2.3.0-mac.zip", "browser_download_url": "https://x/mac.zip"}
  ]
}
""";

var info = UpdateChecker.Parse("2.2.1", newer);
Check("newer release is available", info.Available);
Check("tag is reported without guessing", info.Version == "v2.3.0");
Check("windows zip wins over other assets", info.DownloadUrl == "https://x/win.zip");
Check("release page url is kept", info.ReleaseUrl.EndsWith("/v2.3.0"));

var old = UpdateChecker.Parse("2.3.0", newer);
Check("older release yields no update", !old.Available && old.DownloadUrl == "");
Check("successful check is distinct from failure", old.Checked && !UpdateInfo.None.Checked);

var noZip = UpdateChecker.Parse("2.2.1", """
{"tag_name":"v2.2.2","html_url":"https://x/r","assets":[{"name":"a.dmg","browser_download_url":"https://x/a"}]}
""");
Check("no windows asset is tolerated", noZip.Available && noZip.DownloadUrl == "");

var malformed = UpdateChecker.Parse("2.2.1", "<html>proxy error</html>");
Check("proxy html is ignored", !malformed.Available);
Check("missing tag is ignored", !UpdateChecker.Parse("2.2.1", "{}").Available);

// --- HTTP layer: a failing endpoint must never surface as an update ---
using (var client = new HttpClient(new FakeHandler(HttpStatusCode.ServiceUnavailable, "502")))
{
    var failed = await UpdateChecker.CheckAsync("2.2.1", client);
    Check("502 is silent", !failed.Available);
}

using (var client = new HttpClient(new FakeHandler(HttpStatusCode.OK, newer)))
{
    var live = await UpdateChecker.CheckAsync("2.2.1", client);
    Check("http 200 parses a real update", live.Available && live.DownloadUrl == "https://x/win.zip");
}

Check("endpoint is the GitHub releases API",
    UpdateChecker.LatestUrl == "https://api.github.com/repos/cpufreestyle/MichaelClip/releases/latest");

Console.WriteLine(failures == 0 ? "ALL PASS" : $"{failures} FAILED");
return failures == 0 ? 0 : 1;

sealed class FakeHandler(HttpStatusCode code, string body) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request, CancellationToken cancellationToken)
        => Task.FromResult(new HttpResponseMessage(code)
        {
            Content = new StringContent(body, Encoding.UTF8)
        });
}
