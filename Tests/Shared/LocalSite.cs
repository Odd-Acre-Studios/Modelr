using System.Net;
using System.Net.Sockets;

namespace Modelr.TestSupport;

/// <summary>A web server on a free port, for a test to be the other end. Tests run side by side, so a port found free can be gone a moment later.</summary>
internal static class LocalSite
{
    /// <param name="pick">Chooses a port to try. Tests of this give it one that is taken.</param>
    public static (HttpListener Listener, int Port) Start(Func<int>? pick = null)
    {
        while (true)
        {
            int port = (pick ?? FreePort)();
            var listener = new HttpListener { Prefixes = { $"http://127.0.0.1:{port}/" } };
            try
            {
                listener.Start();
                return (listener, port);
            }
            catch (HttpListenerException)
            {
                // Taken since: another will do.
            }
        }
    }

    public static int FreePort()
    {
        using var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        return ((IPEndPoint)probe.LocalEndpoint).Port;
    }
}
