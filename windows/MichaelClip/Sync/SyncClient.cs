
using System.IO;
using System.Text;
using System.Net.Http;
using System.Text.Json;
using MichaelClip.Models;

namespace MichaelClip.Sync;

// MARK: - Client, mirrors SyncClientApi
// Pushes a local item to a peer's sync server and reads its SyncInfo.

public static class SyncClient
{
    /// A client for talking to peers on the local network. Proxy is disabled
    /// on purpose: with a system proxy installed (Clash/Shadowrocket and
    /// friends) every request to 172.16.x.x otherwise goes through it, so a
    /// request to our own address came back with a *peer's* syncInfo and the
    /// device list showed the wrong IP.
    internal static HttpClient CreateLanClient(TimeSpan timeout) =>
        new(new SocketsHttpHandler
        {
            UseProxy = false,
            AllowAutoRedirect = false,
            ConnectTimeout = TimeSpan.FromSeconds(3),
            PooledConnectionLifetime = TimeSpan.FromMinutes(2)
        })
        {
            Timeout = timeout
        };

    private static readonly HttpClient Http = CreateLanClient(TimeSpan.FromSeconds(5));

    public static async Task<SyncInfo?> FetchSyncInfoAsync(string host, int port)
        => await FetchSyncInfoAsync(host, port, CancellationToken.None);

    public static async Task<SyncInfo?> FetchSyncInfoAsync(
        string host, int port, CancellationToken cancellationToken)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get,
                $"http://{host}:{port}/sync/syncInfo");
            using var response = await Http.SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode) return null;
            var json = await response.Content.ReadAsStringAsync(cancellationToken);
            return JsonSerializer.Deserialize<SyncInfo>(json);
        }
        catch (Exception ex)
        {
            // A caller-imposed deadline (the discovery sweeps cut each port at
            // 1 s) is expected on a closed or filtered port, not an error.
            // Logging it as a warning turned a single wedged peer into a wall
            // of identical lines.
            if (!cancellationToken.IsCancellationRequested)
            {
                Log.Warn($"syncInfo fetch {host}:{port} failed: {ex.Message}");
            }
            return null;
        }
    }

    /// Result of one push attempt. The status code matters to the caller: 403
    /// means the peer is online but has not paired with us, which is a pairing
    /// problem the user can fix, not a network failure.
    public readonly record struct PushOutcome(bool Ok, int Status)
    {
        public bool NeedsPairing => Status is 401 or 403;
    }

    /// POST /sync/paste. Returns true when the peer answered 200.
    public static async Task<bool> PushPasteAsync(PasteData item, string host, int port,
        string? originId = null)
        => (await PushPasteExAsync(item, host, port, originId)).Ok;

    /// POST /sync/paste, keeping the status code so the UI can explain a 403
    /// (peer not paired) differently from a timeout.
    public static async Task<PushOutcome> PushPasteExAsync(PasteData item, string host, int port,
        string? originId = null)
    {
        try
        {
            var payload = new Dictionary<string, object>
            {
                ["id"] = item.Id,
                ["appInstanceId"] = item.AppInstanceId,
                ["favorite"] = item.Favorite,
                ["pasteType"] = (int)item.Type,
                ["source"] = item.Source,
                ["size"] = item.Size,
                ["hash"] = item.Hash,
                ["createTime"] = item.CreateTime,
                ["remote"] = false,
                ["text"] = item.Item.Text ?? ""
            };
            if (!string.IsNullOrEmpty(item.Item.Url)) payload["url"] = item.Item.Url!;
            if (!string.IsNullOrEmpty(item.Item.Html)) payload["html"] = item.Item.Html!;
            if (!string.IsNullOrEmpty(item.Item.Color)) payload["color"] = item.Item.Color!;
            if (item.Item.RelativePathList is { Count: > 0 }) payload["relativePathList"] = item.Item.RelativePathList;
            if (!string.IsNullOrEmpty(item.Item.BasePath)) payload["basePath"] = item.Item.BasePath!;
            if (item.Item.Count > 0) payload["count"] = item.Item.Count;
            if (item.Item.FileInfoTreeMap is { Count: > 0 }) payload["fileInfoTreeMap"] = item.Item.FileInfoTreeMap;
            if (!string.IsNullOrEmpty(item.Item.Identifiers)) payload["identifiers"] = item.Item.Identifiers!;
            if (item.Item.ExtraInfo.Count > 0) payload["extraInfo"] = item.Item.ExtraInfo;

            var request = new HttpRequestMessage(HttpMethod.Post, $"http://{host}:{port}/sync/paste")
            {
                Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json")
            };

            // The token this peer handed out when we paired with it; its
            // server rejects pushes that do not carry it.
            var token = KnownPeers.TokenFor(host, port);
            if (!string.IsNullOrEmpty(token))
            {
                request.Headers.Add("X-MC-Token", token);
            }

            // Identifies the device that produced the paste, so the receiver
            // can fan the item out to everyone except that origin.
            request.Headers.Add("X-MC-Origin", originId ?? DeviceIdentity.AppInstanceId);

            var response = await Http.SendAsync(request);
            Log.Info($"push to {host}:{port} -> HTTP {(int)response.StatusCode}");
            if ((int)response.StatusCode == 403)
            {
                // The peer's storage was reset or the app was reinstalled, so
                // the token it issued us is gone and it no longer recognizes
                // it. Ask it for the token again — it hands the same one back
                // when it still trusts us — and retry once.
                var refreshed = await RefreshToken(host, port);
                if (!string.IsNullOrEmpty(refreshed))
                {
                    request.Headers.Remove("X-MC-Token");
                    request.Headers.Add("X-MC-Token", refreshed);
                    var retry = await Http.SendAsync(request);
                    Log.Info($"push retry to {host}:{port} -> HTTP {(int)retry.StatusCode}");
                    return new PushOutcome(retry.IsSuccessStatusCode, (int)retry.StatusCode);
                }
            }
            return new PushOutcome(response.IsSuccessStatusCode, (int)response.StatusCode);
        }
        catch (Exception ex)
        {
            Log.Warn($"push failed: {ex.Message}");
            return new PushOutcome(false, 0);
        }
    }

    /// Asks the peer for the token it issued us, and stores it.
    ///
    /// The peer answers only when it still trusts this device, so this is the
    /// recovery path for a peer that lost its copy of the token: no pairing
    /// code is needed.
    public static async Task<string?> RefreshToken(string host, int port)
    {
        try
        {
            using var request = new HttpRequestMessage(
                HttpMethod.Post, $"http://{host}:{port}/sync/token")
            {
                Content = new StringContent(
                    JsonSerializer.Serialize(new { appInstanceId = DeviceIdentity.AppInstanceId }),
                    Encoding.UTF8, "application/json")
            };
            request.Headers.Add("X-MC-Origin", DeviceIdentity.AppInstanceId);
            request.Headers.Add("appInstanceId", DeviceIdentity.AppInstanceId);

            var response = await Http.SendAsync(request);
            if (!response.IsSuccessStatusCode) return null;
            var text = await response.Content.ReadAsStringAsync();
            using var doc = JsonDocument.Parse(text);
            var token = doc.RootElement.TryGetProperty("token", out var t)
                ? t.GetString() ?? ""
                : "";
            if (string.IsNullOrEmpty(token)) return null;
            KnownPeers.SavePeerToken(host, port, token, KnownPeers.AppInstanceIdAt(host));
            Log.Info($"refreshed the token for {host}:{port}");
            return token;
        }
        catch (Exception ex)
        {
            Log.Warn($"token refresh for {host}:{port} failed: {ex.Message}");
            return null;
        }
    }

    /// POST /pull/file. Fetches file bytes referenced by a remote item (e.g.
    /// an image) from a peer's sync server. Returns null on any failure.
    public static async Task<(string fileName, byte[] bytes)?> PullFileAsync(
        string host, int port, string relativePath, string basePath)
    {
        try
        {
            var body = JsonSerializer.Serialize(new { relativePath, basePath });
            var request = new HttpRequestMessage(HttpMethod.Post, $"http://{host}:{port}/pull/file")
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json")
            };

            var token = KnownPeers.TokenFor(host, port);
            if (!string.IsNullOrEmpty(token))
            {
                request.Headers.Add("X-MC-Token", token);
            }
            request.Headers.Add("X-MC-Origin", DeviceIdentity.AppInstanceId);

            var response = await Http.SendAsync(request);
            if (!response.IsSuccessStatusCode)
            {
                Log.Warn($"pull file from {host}:{port} -> HTTP {(int)response.StatusCode}");
                return null;
            }

            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            var b64 = doc.RootElement.TryGetProperty("base64", out var b) ? b.GetString() : null;
            if (string.IsNullOrEmpty(b64)) return null;
            var name = doc.RootElement.TryGetProperty("fileName", out var n)
                ? n.GetString()
                : Path.GetFileName(relativePath);
            return (string.IsNullOrEmpty(name) ? Path.GetFileName(relativePath) : name, Convert.FromBase64String(b64));
        }
        catch (Exception ex)
        {
            Log.Warn($"pull file failed: {ex.Message}");
            return null;
        }
    }
}
