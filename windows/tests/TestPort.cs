using System.Net;
using System.Net.Sockets;

// Shared helper: pick a free port a test's SyncServer can actually bind.
//
// Two constraints, both learned the hard way on this machine:
//
//  1. The tests used to rely on the default 13129. When the real app is
//     running it holds that port, HttpListener arbitration silently routed the
//     test's HTTP requests to the *running app* instead of the test server, and
//     ImageTests failed with "pull/file resolves images basePath" — a false
//     regression.
//  2. A plain TcpListener on port 0 is not enough: it happily returns a port
//     inside a Windows excluded range (Hyper-V / WinNAT reserve large blocks),
//     and HttpListener then fails with "access denied" because http.sys refuses
//     those. So probe with HttpListener itself and only hand back a port that
//     really started.
internal static class TestPort
{
    public static int Free()
    {
        for (var attempt = 0; attempt < 30; attempt++)
        {
            var candidate = Ephemeral();
            if (Bindable(candidate)) return candidate;
        }

        // Excluded ranges can be large; a short scan just above the band the
        // app itself uses is a reliable second attempt.
        for (var port = 13136; port <= 13160; port++)
        {
            if (Bindable(port)) return port;
        }

        throw new InvalidOperationException("no HttpListener-bindable port found");
    }

    private static int Ephemeral()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    private static bool Bindable(int port)
    {
        var listener = new HttpListener();
        try
        {
            listener.Prefixes.Add($"http://127.0.0.1:{port}/");
            listener.Start();
            return true;
        }
        catch
        {
            return false;
        }
        finally
        {
            try { listener.Close(); } catch { /* ignore */ }
        }
    }
}