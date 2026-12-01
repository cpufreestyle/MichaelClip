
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
            Log.Warn($"syncInfo fetch {host}:{port} failed: {ex.Message}");
            return null;
        }
    }

    /// POST /sync/paste. Returns true when the peer answered 200.
    public static async Task<bool> PushPasteAsync(PasteData item, string host, int port,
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
            return response.IsSuccessStatusCode;
        }
        catch (Exception ex)
        {
            Log.Warn($"push failed: {ex.Message}");
            return false;
        }
    }
}
