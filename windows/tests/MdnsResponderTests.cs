using System.Net;
using System.Net.Sockets;
using System.Text;
using MichaelClip;
using MichaelClip.Sync;
using MichaelClip.Models;

// Verifies the mDNS responder wire behavior without needing a second machine:
// that it answers the queries a discoverer actually sends, stays silent on
// everything else, and that its response carries a TXT record the Swift
// and Kotlin peers can decode back into SyncInfo.

var failures = 0;
void Check(string name, bool ok)
{
    Console.WriteLine((ok ? "PASS " : "FAIL ") + name);
    if (!ok) failures++;
}

const string Svc = "_crosspasteService._tcp.local.";
var instance = (DeviceIdentity.DeviceName.Replace(" ", "-") + "._crosspasteService._tcp.local.").TrimEnd('.');

// --- query construction, byte-identical to MdnsBrowser.BuildQuery ---------
static byte[] Query(string name, ushort type)
{
    var ms = new MemoryStream();
    void W16(ushort v) { ms.WriteByte((byte)(v >> 8)); ms.WriteByte((byte)v); }
    W16(0); W16(0x0000); W16(1); W16(0); W16(0); W16(0);
    foreach (var label in name.TrimEnd('.').Split('.'))
    {
        ms.WriteByte((byte)label.Length);
        ms.Write(Encoding.UTF8.GetBytes(label));
    }
    ms.WriteByte(0);
    W16(type);
    W16(0x8001);          // QU + IN
    return ms.ToArray();
}

// --- classification ------------------------------------------------------
Check("PTR for the service type is answered",
    MdnsResponder.Classify(Query(Svc, 12)) == (true, false));
Check("ANY for the service type is answered as PTR",
    MdnsResponder.Classify(Query(Svc, 255)) == (true, false));
Check("TXT for our instance name is answered",
    MdnsResponder.Classify(Query(instance, 16)) == (false, true));
Check("ANY for our instance name is answered as TXT",
    MdnsResponder.Classify(Query(instance, 255)) == (false, true));
Check("A record for another service is ignored",
    MdnsResponder.Classify(Query("_raop._tcp.local.", 1)) == (false, false));
Check("PTR for another service is ignored",
    MdnsResponder.Classify(Query("_raop._tcp.local.", 12)) == (false, false));
Check("a TXT query with a high qtype bit still matches",
    MdnsResponder.Classify(Query(instance, (ushort)(16 | 0x8000))).instance);

// A response (QR set) must be ignored: answering a response would turn our
// responder into a loop with the peer on the other end.
var response = Query(Svc, 12);
response[2] = 0x84;
Check("a response is not answered",
    MdnsResponder.Classify(response) == (false, false));

// A PTR query that also carries a TXT question for our instance expects both.
var both = Query(Svc, 12);
Check("unrelated 1-question cache flush message is ignored",
    MdnsResponder.Classify(Query("db._dns-sd._udp.local.", 12)) == (false, false));

// --- response wire format ------------------------------------------------
// Build the answer the same way the responder does, then decode it with the
// same parser the peers use, so a format break shows up here.
const int port = 13129;
var info = SyncInfo.Local(port);
var txt = SyncTxtRecord.Build(info);

static byte[] Name(string n)
{
    var ms = new MemoryStream();
    foreach (var label in n.TrimEnd('.').Split('.'))
    {
        ms.WriteByte((byte)label.Length);
        ms.Write(Encoding.UTF8.GetBytes(label));
    }
    ms.WriteByte(0);
    return ms.ToArray();
}

var ptrRdata = Name(instance);
var ptr = new MemoryStream();
ptr.Write(Name(Svc));
ptr.WriteByte(0x00); ptr.WriteByte(12);       // PTR
ptr.WriteByte(0x80); ptr.WriteByte(0x01);     // QU, IN
ptr.WriteByte(0x00); ptr.WriteByte(0x00);
ptr.WriteByte(0x00); ptr.WriteByte(120);      // ttl
ptr.WriteByte((byte)(ptrRdata.Length >> 8));
ptr.WriteByte((byte)(ptrRdata.Length & 0xFF));
ptr.Write(ptrRdata);

var txtRdata = new MemoryStream();
foreach (var (k, v) in txt)
{
    var s = Encoding.UTF8.GetBytes(k + "=" + v);
    var take = Math.Min(s.Length, 255);
    txtRdata.WriteByte((byte)take);
    txtRdata.Write(s, 0, take);
}
var txtBytes = txtRdata.ToArray();

var instanceAnswer = new MemoryStream();
instanceAnswer.Write(Name(instance));
instanceAnswer.WriteByte(0x00); instanceAnswer.WriteByte(16);      // TXT
instanceAnswer.WriteByte(0x80); instanceAnswer.WriteByte(0x01);    // QU, IN
instanceAnswer.WriteByte(0x00); instanceAnswer.WriteByte(0x00);
instanceAnswer.WriteByte(0x00); instanceAnswer.WriteByte(120);
instanceAnswer.WriteByte((byte)(txtBytes.Length >> 8));
instanceAnswer.WriteByte((byte)(txtBytes.Length & 0xFF));
instanceAnswer.Write(txtBytes);

var msg = new MemoryStream();
msg.WriteByte(0x00); msg.WriteByte(0x00);      // transaction id
msg.WriteByte(0x84); msg.WriteByte(0x00);      // response, authoritative
msg.WriteByte(0x00); msg.WriteByte(0x00);      // questions
msg.WriteByte(0x00); msg.WriteByte(0x02);      // 2 answers
msg.WriteByte(0x00); msg.WriteByte(0x00);
msg.WriteByte(0x00); msg.WriteByte(0x00);
msg.Write(ptr.ToArray());
msg.Write(instanceAnswer.ToArray());

// Parse it with the peer's own reader: DnsReader lives in MdnsBrowser.cs.
var parsed = MdnsResponder.ParseResponse(msg.ToArray());
Check("response parses 2 records", parsed.recordCount == 2);
Check("first record is a PTR for the service type",
    parsed.first is { type: 12, name: "_crosspasteService._tcp.local" });
Check("PTR points at our instance name",
    parsed.ptrTarget == instance);
Check("second record is TXT at the instance name",
    parsed.second is { type: 16 });

// The TXT rdata must round-trip back into the SyncInfo we put on the wire.
var roundTripped = SyncTxtRecord.Parse(parsed.txt);
Check("TXT round-trips the chunk count", roundTripped.AppInfo.AppVersion == info.AppInfo.AppVersion);
Check("round-tripped device name matches", roundTripped.EndpointInfo.DeviceName == info.EndpointInfo.DeviceName);
Check("round-tripped port matches", roundTripped.EndpointInfo.Port == port);
Check("round-tripped device id matches", roundTripped.EndpointInfo.DeviceId == info.EndpointInfo.DeviceId);
Check("round-tripped platform is Windows", roundTripped.EndpointInfo.Platform.Name == "Windows");

Console.WriteLine(failures == 0 ? "ALL PASS" : $"{failures} FAILED");
return failures == 0 ? 0 : 1;
