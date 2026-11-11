using System.Text;
using System.Text.Json;
using MichaelClip.Models;

namespace MichaelClip.Sync;

// MARK: - mDNS TXT record chunking, mirrors SyncTXTRecord in the Swift port
// The SyncInfo JSON is Base64-encoded and split across TXT records because
// a single mDNS TXT value is limited to 255 bytes.

public static class SyncTxtRecord
{
    public const string ChunkCountKey = "chunkCount";
    private const int ChunkSize = 200;

    public static Dictionary<string, string> Build(SyncInfo info)
    {
        var json = JsonSerializer.Serialize(info);
        var b64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(json));

        var chunks = new List<string>();
        for (var start = 0; start < b64.Length; start += ChunkSize)
        {
            chunks.Add(b64.Substring(start, Math.Min(ChunkSize, b64.Length - start)));
        }

        var record = new Dictionary<string, string> { [ChunkCountKey] = chunks.Count.ToString() };
        for (var i = 0; i < chunks.Count; i++)
        {
            record["chunk" + i] = chunks[i];
        }
        return record;
    }

    public static SyncInfo Parse(Dictionary<string, string> record)
    {
        if (!record.TryGetValue(ChunkCountKey, out var countStr) || !int.TryParse(countStr, out var count))
        {
            throw new SyncProtocolException(SyncError.MalformedTxt);
        }

        var sb = new StringBuilder();
        for (var i = 0; i < count; i++)
        {
            if (!record.TryGetValue("chunk" + i, out var chunk))
            {
                throw new SyncProtocolException(SyncError.MalformedTxt);
            }
            sb.Append(chunk);
        }

        byte[] data;
        try
        {
            data = Convert.FromBase64String(sb.ToString());
        }
        catch (FormatException)
        {
            throw new SyncProtocolException(SyncError.MalformedTxt);
        }

        return JsonSerializer.Deserialize<SyncInfo>(data)
            ?? throw new SyncProtocolException(SyncError.MalformedTxt);
    }
}

public sealed class SyncProtocolException(SyncError error) : Exception
{
    public SyncError Error { get; } = error;

    public override string Message => Error switch
    {
        SyncError.MalformedTxt => "Malformed mDNS TXT record",
        SyncError.NotAdvertising => "Service is not advertising",
        SyncError.ConnectionFailed => "Connection failed",
        _ => base.Message
    };
}
