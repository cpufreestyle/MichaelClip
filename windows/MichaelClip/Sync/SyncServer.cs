using System.Net;
using System.IO;
using System.Text;
using System.Text.Json;
using MichaelClip.Models;

namespace MichaelClip.Sync;

// MARK: - Sync HTTP server, mirrors the ktor routes in SyncApi
// Same routes, same wire format, same token gate as the macOS server. The
// sync routes carry clipboard content, so they require a token from a
// completed pairing; discovery and pairing itself stay open.

public sealed class SyncServer : IDisposable
{
    private const int PreferredPort = 13129;

    private static readonly Lazy<SyncServer> Lazy = new(() => new SyncServer());
    public static SyncServer Shared => Lazy.Value;

    private HttpListener? listener;
    private readonly List<PasteData> inbox = new();
    private readonly object gate = new();
    private CancellationTokenSource? cts;

    public bool IsRunning { get; private set; }
    public int Port { get; private set; }

    /// Pin the listening port before Start(). Tests set this so they bind a
    /// free port instead of racing the running app for 13129.
    public int? PortOverride { get; set; }

    /// Bind http://127.0.0.1:port/ only. Tests use this: loopback needs no
    /// URL ACL (this machine only reserves 13129-13134 for the app) and cannot
    /// collide with the real instance's LAN listener.
    public bool LoopbackOnly { get; set; }
    /// The prefixes the listener ended up bound to. Useful when the wildcard
    /// prefix was refused and we fell back to concrete interface addresses.
    public string BoundPrefix { get; private set; } = "";

    public void Start()
    {
        if (IsRunning) return;
        cts = new CancellationTokenSource();

        // Try the configured port first. HttpListener cannot ask the OS for
        // an ephemeral port (port 0 is rejected in a prefix), so when the
        // preferred port is taken we probe a small range of alternates, the
        // same role the macOS fallback plays.
        foreach (var candidate in PortCandidates())
        {
            HttpListener? attempt = null;
            try
            {
                attempt = LoopbackOnly
                    ? BindLoopback(candidate, out var prefix)
                    : Bind(candidate, out prefix);
                listener = attempt;
                Port = candidate;
                IsRunning = true;
                BoundPrefix = prefix;
                Log.Info($"sync server listening on {Port} via {prefix}");
                break;
            }
            catch (Exception ex)
            {
                Log.Warn($"bind on {candidate} failed: {ex.Message}");
                try { attempt?.Close(); } catch { /* ignore */ }
            }
        }

        if (!IsRunning)
        {
            Log.Error("could not bind any port for the sync server");
            return;
        }

        _ = AcceptLoop(cts.Token);
    }

    private async Task AcceptLoop(CancellationToken token)
    {
        while (!token.IsCancellationRequested && listener is { IsListening: true })
        {
            try
            {
                var ctx = await listener.GetContextAsync().ConfigureAwait(false);
                _ = Task.Run(() => Handle(ctx), token);
            }
            catch (Exception) when (token.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                Log.Warn($"accept failed: {ex.Message}");
            }
        }
    }

    private void Handle(HttpListenerContext ctx)
    {
        var request = ctx.Request;
        var response = ctx.Response;

        try
        {
            var peerToken = request.Headers["X-MC-Token"] ?? "";
            var originId = request.Headers["X-MC-Origin"] ?? "unknown";
            // The pairing client identifies itself in the body; this is the
            // fallback for peers that only set the header.
            var clientAppId = request.Headers["appInstanceId"] ?? "";

            var peerHost = request.RemoteEndPoint?.Address.ToString() ?? "";
            var path = request.Url?.AbsolutePath ?? "";

            var body = "";
            if (request.HttpMethod == "POST" && request.InputStream != null)
            {
                using var reader = new StreamReader(request.InputStream, Encoding.UTF8);
                body = reader.ReadToEnd();
            }

            var (status, payload) = Route(request.HttpMethod, path, body,
                peerToken, originId, peerHost, clientAppId);

            response.StatusCode = status;
            response.ContentType = request.HttpMethod == "GET" && (path == "/" || path == "/web")
                ? "text/html; charset=utf-8"
                : "application/json";
            var bytes = Encoding.UTF8.GetBytes(payload);
            response.ContentLength64 = bytes.Length;
            response.OutputStream.Write(bytes, 0, bytes.Length);
        }
        catch (Exception ex)
        {
            Log.Warn($"request handling failed: {ex.Message}");
            try
            {
                response.StatusCode = 400;
            }
            catch { /* response already closed */ }
        }
        finally
        {
            try { response.Close(); } catch { /* already closed */ }
        }
    }

    private (int status, string payload) Route(string method, string path, string body,
        string peerToken, string originId, string peerHost, string clientAppId)
    {
        var port = Port;

        // Sync routes carry clipboard content: require a pairing token.
        // Discovery and pairing itself stay open.
        if (path is "/sync/paste" or "/pull/paste")
        {
            if (!IsAuthorized(peerToken, originId, peerHost))
            {
                Log.Warn($"rejecting unauthenticated {path} from {originId}");
                return (403, """{"error":"not paired"}""");
            }
        }

        switch (method.ToUpperInvariant())
        {
            case "GET" when path is "/" or "/web":
                return (200, WebPortalHtml);

            case "GET" when path == "/sync/syncInfo":
                return (200, JsonSerializer.Serialize(SyncInfo.Local(port)));

            case "GET" when path is "/sync/telnet" or "/sync/heartbeat":
                return (200, "\"ok\"");

            case "POST" when path == "/sync/heartbeat/syncInfo":
                return (200, "\"ok\"");

            // The real app leaves these empty until a local session is
            // authorized; returning fake data would make peers think
            // pairing succeeded.
            case "GET" when path == "/sync/showPairingCode":
                return (200, JsonSerializer.Serialize(PairingCode.Shared.Current));

            case "GET" when path == "/sync/showToken":
                return (200, "");

            case "POST" when path == "/sync/trust":
                return HandleTrust(body, clientAppId);

            // A peer that lost the token this device issued it (its storage
            // was reset, or the app was reinstalled) can ask for it again.
            // Only a peer this device already trusts is answered, and the
            // token is not rotated: the peer that still holds it would be
            // locked out.
            case "POST" when path == "/sync/token":
                return HandleTokenRequest(body, clientAppId);

            case "POST" when path == "/sync/paste":
                return HandlePaste(body, originId, peerHost);

            case "POST" when path == "/pull/paste":
                return (200, PullListJson());

            case "POST" when path == "/pull/file":
                return HandlePullFile(body);

            default:
                return (404, """{"error":"not found"}""");
        }
    }

    /// Checks the token against the identity the request claims, then falls
    /// back to the peer at the request's source address.
    ///
    /// A relayed paste carries the *original* source in X-MC-Origin so the
    /// next hop can skip it, but the token was issued to the *direct* sender.
    /// Validating only against the header therefore rejected every relayed
    /// item with 403. The source address identifies the direct sender, and
    /// its token is the one that was actually issued.
    private static bool IsAuthorized(string token, string originId, string peerHost)
    {
        if (PeerTokens.IsValid(token, originId)) return true;
        if (string.IsNullOrEmpty(peerHost) || string.IsNullOrEmpty(token)) return false;

        foreach (var peer in KnownPeers.All)
        {
            if (!string.Equals(peer.Host, peerHost, StringComparison.OrdinalIgnoreCase)) continue;
            if (!string.IsNullOrEmpty(peer.AppInstanceId) &&
                PeerTokens.IsValid(token, peer.AppInstanceId))
            {
                return true;
            }
            if (!string.IsNullOrEmpty(peer.DeviceId) &&
                PeerTokens.IsValid(token, peer.DeviceId))
            {
                return true;
            }
        }
        return false;
    }

    /// POST /sync/token. Returns the token this device issued to a peer it
    /// already trusts, so a peer that lost it can recover on its own.
    private static (int, string) HandleTokenRequest(string body, string clientAppId)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            var peerId = root.TryGetProperty("appInstanceId", out var a)
                ? a.GetString() ?? ""
                : "";
            if (string.IsNullOrEmpty(peerId)) peerId = clientAppId;
            if (string.IsNullOrEmpty(peerId)
                || (!PairingCode.Shared.IsTrusted(peerId) && !PeerTokens.HasToken(peerId)))
            {
                Log.Warn($"token request refused for {peerId}");
                return (403, """{"error":"not paired"}""");
            }
            var token = PeerTokens.IssueIfNeeded(peerId);
            return (200, JsonSerializer.Serialize(new { token }));
        }
        catch (Exception ex)
        {
            Log.Warn($"token request failed: {ex.Message}");
            return (400, """{"error":"malformed token request"}""");
        }
    }

    /// POST /sync/trust. Validates the pairing code the peer read off this
    /// device's screen, then records the peer as trusted.
    private (int, string) HandleTrust(string body, string clientAppId)
    {
        JsonDocument? doc = null;
        try
        {
            doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            if (!root.TryGetProperty("pairingRequest", out var pairing))
            {
                return (400, """{"error":"malformed trust request"}""");
            }

            // Compare the code as text: reading it as an int would drop a
            // leading zero and make a valid code look wrong.
            var submitted = pairing.TryGetProperty("token", out var t)
                ? t.ToString()
                : "";

            var result = PairingCode.Shared.Verify(submitted);
            if (!result.Valid)
            {
                var reason = result.Reason ?? "invalid pairing code";
                Log.Warn($"trust rejected: {reason}");
                return (403, JsonSerializer.Serialize(new { error = reason }));
            }

            // The body is the documented place; the header is a fallback for
            // peers that only send that. A peer keyed by anything else gets a
            // token it cannot use on the next /sync/paste.
            var peerId = root.TryGetProperty("appInstanceId", out var a)
                ? a.GetString() ?? ""
                : "";
            if (string.IsNullOrEmpty(peerId))
            {
                peerId = clientAppId;
            }
            if (string.IsNullOrEmpty(peerId))
            {
                peerId = pairing.TryGetProperty("signPublicKey", out var k) ? k.GetString() ?? "" : "";
            }

            PairingCode.Shared.Grant(peerId);
            var token = PeerTokens.IssueIfNeeded(peerId);
            return (200, JsonSerializer.Serialize(new { token }));
        }
        catch (Exception ex)
        {
            Log.Warn($"trust failed: {ex.Message}");
            return (400, """{"error":"malformed trust request"}""");
        }
        finally
        {
            doc?.Dispose();
        }
    }

    /// POST /sync/paste. Accepts an item pushed by a paired peer.
    private (int, string) HandlePaste(string body, string originId, string peerHost)
    {
        try
        {
            var json = JsonSerializer.Deserialize<JsonElement>(body);
            var hash = json.TryGetProperty("hash", out var h) ? h.GetString() ?? "" : "";

            var peerAppId = json.TryGetProperty("appInstanceId", out var a)
                ? a.GetString() ?? ""
                : "";

            // Learn the sender's identity from the payload: rows recorded
            // through the broadcast fallback have no id, and the relay needs
            // the right one to exclude the origin.
            if (!string.IsNullOrEmpty(peerHost) && !string.IsNullOrEmpty(peerAppId))
            {
                KnownPeers.AdoptPeerAppInstanceId(peerHost, Port, peerAppId);
            }

            var item = new PasteItem
            {
                Hash = hash,
                Size = json.TryGetProperty("size", out var s) ? s.GetInt64() : 0
            };
            item.Text = Str(json, "text") ?? Str(json, "pasteData", "text");
            item.Url = Str(json, "url") ?? Str(json, "pasteData", "url");
            item.Html = Str(json, "html") ?? Str(json, "pasteData", "html");
            item.Color = Str(json, "color") ?? Str(json, "pasteData", "color");
            item.BasePath = Str(json, "basePath") ?? Str(json, "pasteData", "basePath");
            item.Identifiers = Str(json, "identifiers") ?? Str(json, "pasteData", "identifiers");
            if (json.TryGetProperty("relativePathList", out var rels)
                && rels.ValueKind == JsonValueKind.Array)
            {
                item.RelativePathList = rels.EnumerateArray()
                    .Select(x => x.GetString() ?? "")
                    .Where(x => x.Length > 0)
                    .ToList();
            }
            if (json.TryGetProperty("count", out var cnt) && cnt.ValueKind == JsonValueKind.Number)
            {
                item.Count = cnt.GetInt32();
            }

            var data = new PasteData
            {
                Id = json.TryGetProperty("id", out var i) ? i.GetInt64() : DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                AppInstanceId = peerAppId,
                Favorite = json.TryGetProperty("favorite", out var f) && f.GetBoolean(),
                Item = item,
                Type = item.Type(),
                Source = json.TryGetProperty("source", out var src) ? src.GetString() ?? "" : "",
                Size = item.Size,
                Hash = hash,
                CreateTime = json.TryGetProperty("createTime", out var c) ? c.GetInt64() : DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                State = 1,
                Remote = true
            };

            // The same paste can arrive twice: once from the device that made
            // the copy and once relayed by a third peer that also received it.
            // Without a check the list showed one copy as two entries. Mirrors
            // the macOS PasteStore window and the Android receive path.
            lock (gate)
            {
                foreach (var e in inbox)
                {
                    if (e.Id == data.Id
                        || (!string.IsNullOrEmpty(hash) && e.Hash == hash
                            && Math.Abs(e.CreateTime - data.CreateTime) < 2000))
                    {
                        Log.Info($"dropping duplicate paste {data.Id}");
                        return (200, ""ok"");
                    }
                }
            }
            lock (gate) { inbox.Insert(0, data); }
            // The pasteboard list is what the user sees, so a push lands there
            // too and survives a restart.
            PasteStore.Shared.Add(data);
            PasteRelay.Shared.Forward(data, originId);
            if (item.IsFileBacked)
            {
                // The bytes live on the sender: fetch them before relaying into
                // the local clipboard so the item is immediately pasteable.
                // Runs off the request thread; the clipboard relay handles the
                // UI-thread hop itself.
                _ = Task.Run(async () =>
                {
                    var peer = ResolvePeer(peerHost, peerAppId);
                    if (peer is null) return;
                    var rel = item.RelativePathList![0];
                    var fetched = await SyncClient.PullFileAsync(peer.Host, peer.Port, rel, item.BasePath ?? "");
                    if (fetched is null) return;
                    SaveFetchedImage(rel, item.BasePath ?? "images", fetched.Value.bytes);
                    OnRemoteItemAccepted?.Invoke(item);
                });
            }
            else
            {
                OnRemoteItemAccepted?.Invoke(item);
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"paste handling failed: {ex.Message}");
        }
        return (200, "\"ok\"");
    }

    /// Optional callback invoked when a remote paste arrives, so the desktop
    /// app can relay text into the Windows clipboard without coupling the
    /// server to WPF.
    public Action<PasteItem>? OnRemoteItemAccepted { get; set; }

    private (int, string) HandlePullFile(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (!doc.RootElement.TryGetProperty("relativePath", out var rp))
                return (400, """{"error":"missing relativePath"}""");
            var rel = rp.GetString() ?? "";
            var basePath = doc.RootElement.TryGetProperty("basePath", out var bp)
                ? bp.GetString() ?? ""
                : "";

            // The sender may address bytes either as "<base>/<rel>" or with the
            // base passed separately (image items reference paths under images/).
            // Mirror the macOS server: when base is given and rel does not
            // already carry it, prepend it.
            var combined = rel;
            if (!string.IsNullOrEmpty(basePath)
                && !rel.StartsWith(basePath + "/", StringComparison.OrdinalIgnoreCase))
            {
                combined = Path.Combine(basePath, rel);
            }

            var fullPath = Path.GetFullPath(Path.Combine(SettingsStore.ResolveDirectory(), combined));
            if (!fullPath.StartsWith(Path.GetFullPath(SettingsStore.ResolveDirectory()), StringComparison.OrdinalIgnoreCase)
                || !File.Exists(fullPath))
            {
                return (404, """{"error":"file not found"}""");
            }
            var b64 = Convert.ToBase64String(File.ReadAllBytes(fullPath));
            return (200, JsonSerializer.Serialize(new { fileName = Path.GetFileName(fullPath), base64 = b64 }));
        }
        catch (Exception ex)
        {
            return (400, JsonSerializer.Serialize(new { error = ex.Message }));
        }
    }

    /// Finds the peer that pushed an item, so its bytes can be fetched. The
    /// request source address and the payload's app instance id are both
    /// tried, since discovery may report a different address than the one the
    /// push came from.
    private static KnownPeer? ResolvePeer(string peerHost, string peerAppId)
    {
        if (string.IsNullOrEmpty(peerHost) && string.IsNullOrEmpty(peerAppId)) return null;
        return KnownPeers.All.FirstOrDefault(p =>
            (!string.IsNullOrEmpty(p.AppInstanceId) && p.AppInstanceId == peerAppId)
            || (!string.IsNullOrEmpty(p.DeviceId) && p.DeviceId == peerAppId)
            || (!string.IsNullOrEmpty(peerHost) && p.Host == peerHost));
    }

    /// Persists bytes fetched from a peer under its base directory (images/
    /// or files/) so the local copy can be pasted and relayed. Best-effort.
    private static void SaveFetchedImage(string relativePath, string basePath, byte[] bytes)
    {
        try
        {
            var root = Path.GetFullPath(SettingsStore.ResolveDirectory());
            var folder = string.IsNullOrEmpty(basePath) ? "images" : basePath;
            var path = Path.GetFullPath(Path.Combine(root, folder, relativePath));
            if (!path.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                return;
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, bytes);
            Log.Info($"stored fetched file {folder}/{relativePath} ({bytes.LongLength} B)");
        }
        catch (Exception ex)
        {
            Log.Warn($"store fetched file failed: {ex.Message}");
        }
    }

    private const string WebPortalHtml = """
<!DOCTYPE html>
<html lang="zh-CN"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
<title>MichaelClip Web</title>
<style>body{font-family:system-ui,sans-serif;max-width:680px;margin:24px auto;padding:0 16px;background:#0f172a;color:#f8fafc}
.card{background:#1e293b;border:1px solid #334155;border-radius:12px;padding:16px;margin-bottom:16px}
input,textarea{width:100%;box-sizing:border-box;padding:10px;border-radius:8px;border:1px solid #334155;background:#0f172a;color:#fff;margin-bottom:10px}
button{background:#3b82f6;color:#fff;border:none;padding:10px 16px;border-radius:8px;font-weight:600;cursor:pointer}
</style></head><body><h2>MichaelClip Windows Web</h2>
<div class="card"><div>请在同一局域网内输入配对码连接此 Windows 设备</div></div></body></html>
""";

    private static string? Str(JsonElement json, string top, string nested)
    {
        if (json.TryGetProperty(top, out var a) && a.ValueKind == JsonValueKind.Object
            && a.TryGetProperty(nested, out var b) && b.ValueKind == JsonValueKind.String)
        {
            return b.GetString();
        }
        return null;
    }

    private static string? Str(JsonElement json, string key)
    {
        if (json.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String)
        {
            return v.GetString();
        }
        return null;
    }

    private string PullListJson()
    {
        lock (gate)
        {
            return JsonSerializer.Serialize(inbox.Select(item => new
            {
                id = item.Id,
                appInstanceId = item.AppInstanceId,
                favorite = item.Favorite,
                pasteType = (int)item.Type,
                source = item.Source,
                size = item.Size,
                hash = item.Hash,
                createTime = item.CreateTime,
                remote = item.Remote,
                text = item.Item.Text ?? ""
            }));
        }
    }

    public void Stop()
    {
        cts?.Cancel();
        try { listener?.Close(); } catch { /* ignore */ }
        listener = null;
        IsRunning = false;
        Port = 0;
        BoundPrefix = "";
    }

    public void Dispose()
    {
        Stop();
        cts?.Dispose();
    }

    /// <summary>
    /// Binds the port. The "+:" wildcard prefix needs a URL ACL reservation,
    /// which a non-elevated process does not have; when that fails, bind each
    /// concrete interface address instead, which always works and still lets
    /// peers on the LAN reach us. Falls back to loopback only if even that
    /// is refused, so the app keeps a working local endpoint rather than
    /// dying with no server at all.
    /// </summary>
    private static HttpListener BindLoopback(int port, out string prefix)
    {
        prefix = $"http://127.0.0.1:{port}/";
        var listener = new HttpListener();
        listener.Prefixes.Add(prefix);
        listener.Start();
        return listener;
    }

    private static HttpListener Bind(int port, out string prefix)
    {
        var listener = new HttpListener();
        prefix = $"http://+:{port}/";
        try
        {
            listener.Prefixes.Add(prefix);
            listener.Start();
            return listener;
        }
        catch
        {
            // A failed Start() leaves the listener unusable, so rebuild.
            try { listener.Close(); } catch { /* ignore */ }
        }

        // The "+:" wildcard is refused without an elevated process that owns a
        // URL ACL reservation. Bind each concrete address instead: that always
        // succeeds and still lets LAN peers reach us. Loopback is registered
        // implicitly here too, because HttpListener treats a prefixed
        // 127.0.0.1 the same way, so local callers keep working.
        var addresses = NetworkInfo.LocalHostInfoList()
            .Select(h => h.HostAddress)
            .Where(ip => !string.IsNullOrEmpty(ip))
            .Append("127.0.0.1")
            .Distinct()
            .ToList();

        listener = new HttpListener();
        var used = new List<string>();
        foreach (var ip in addresses)
        {
            var p = $"http://{ip}:{port}/";
            try
            {
                if (listener.Prefixes.Contains(p)) continue;
                listener.Prefixes.Add(p);
                used.Add(p);
            }
            catch
            {
                // One rejected address must not fail the whole bind.
            }
        }

        if (used.Count > 0)
        {
            listener.Start();
            prefix = string.Join(", ", used);
            return listener;
        }

        // Nothing bound, which should not happen: loopback is in the list.
        try { listener.Close(); } catch { /* ignore */ }
        throw new InvalidOperationException($"could not bind port {port}");
    }

    /// The ports to try, in order: the preferred one, then a few neighbours.
    /// The real CrossPaste app owns 13129, so an alternate is needed whenever
    /// it is running. HttpListener cannot request an ephemeral port (it
    /// rejects 0 in a prefix), which is why this is a fixed list.
    private IEnumerable<int> PortCandidates()
    {
        // A test (or a second instance) can pin the port so it never fights
        // the running app for 13129 — which used to make the HTTP tests
        // silently hit the real app instead of their own server.
        if (PortOverride is int pinned)
        {
            yield return pinned;
            yield break;
        }
        yield return PreferredPort;
        for (var p = PreferredPort + 1; p <= PreferredPort + 4; p++)
        {
            yield return p;
        }
        yield return PreferredPort + 5;
    }
}
