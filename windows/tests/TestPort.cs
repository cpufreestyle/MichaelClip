using System.Net;
using System.Net.Sockets;

// Shared helper: pick a free loopback port for a test's SyncServer.
//
// The tests used to rely on the default 13129. When the real app is running it
// holds that port, HttpListener arbitration silently routed the test's HTTP
// requests to the *running app* instead of the test server, and ImageTests
// failed with "pull/file resolves images basePath" — a false regression.
// Pinning a free port makes the tests independent of whether the app is open.
internal static class TestPort
{
    public static int Free()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }
}