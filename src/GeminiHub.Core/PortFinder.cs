using System.Text;

namespace GeminiHub.Core;

/// <summary>Finds the hub by sending the identify command to each candidate port (like the vendor "AutoSearch").</summary>
public static class PortFinder
{
    /// <summary>Returns the first port that answers as a Gemini hub, or null.</summary>
    public static string? Find(IEnumerable<string> ports, bool dtr, bool rts, Action<string>? progress = null,
        CancellationToken ct = default, int bootMs = 2500)
    {
        foreach (var port in ports)
        {
            if (ct.IsCancellationRequested) return null;
            progress?.Invoke(port);
            try
            {
                using var t = TransportFactory.Open(port, dtr, rts);
                Drain(t, bootMs, ct, null);
                t.Write(Encoding.ASCII.GetBytes(HubProtocol.CmdIdentify + "\n"));
                var seen = new StringBuilder();
                Drain(t, 2500, ct, seen);
                if (seen.ToString().Contains(HubProtocol.IdentReply)) return port;
            }
            catch { /* port busy / not a serial device: try the next */ }
        }
        return null;
    }

    private static void Drain(ITransport t, int ms, CancellationToken ct, StringBuilder? sink)
    {
        var end = Clock.Ms + ms; var buf = new byte[256];
        while (Clock.Ms < end && !ct.IsCancellationRequested)
        {
            int n = t.Read(buf);
            if (n > 0 && sink != null)
            {
                sink.Append(Encoding.ASCII.GetString(buf, 0, n));
                if (sink.ToString().Contains(HubProtocol.IdentReply)) return;
            }
        }
    }
}
