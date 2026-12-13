using System.IO.Ports;
using System.Net.Sockets;

namespace GeminiHub.Core;

/// <summary>Byte pipe to the hub. Read returns 0 on timeout and throws IOException when the link is gone.</summary>
public interface ITransport : IDisposable
{
    void Write(byte[] data);
    int Read(byte[] buffer);
}

public static class TransportFactory
{
    /// <summary>"COM5" (or /dev/ttyUSB0) opens a serial port; "tcp://host:port" opens a TCP socket (simulator, ser2net).</summary>
    /// <summary>The name that stands for the built-in hub simulator wherever a COM port is chosen.</summary>
    public const string SimulatorPort = "Simulator";

    /// <summary>Set by the program that carries the simulator (the app); returns the simulator's tcp:// address.</summary>
    public static Func<string>? SimulatorUrl;

    public static bool IsSimulator(string? port) => string.Equals(port?.Trim(), SimulatorPort, StringComparison.OrdinalIgnoreCase);

    public static ITransport Open(string port, bool dtr, bool rts)
    {
        if (IsSimulator(port))
            port = SimulatorUrl?.Invoke() ?? throw new IOException("The built-in simulator is not available in this build.");
        if (port.StartsWith("tcp://", StringComparison.OrdinalIgnoreCase))
        {
            var u = new Uri(port);
            return new TcpTransport(u.Host, u.Port);
        }
        return new SerialTransport(port, dtr, rts);
    }
}

public sealed class SerialTransport : ITransport
{
    private readonly SerialPort _p;

    public SerialTransport(string name, bool dtr, bool rts)
    {
        _p = new SerialPort(name, HubProtocol.BaudRate, Parity.None, 8, StopBits.One)
        {
            DtrEnable = dtr, RtsEnable = rts,
            ReadTimeout = 300, WriteTimeout = 1000,
        };
        try { _p.Open(); }
        catch { try { _p.Dispose(); } catch { } throw; }   // never leave a half-opened handle behind
    }

    public void Write(byte[] data) => _p.Write(data, 0, data.Length);

    public int Read(byte[] buffer)
    {
        try { return _p.Read(buffer, 0, buffer.Length); }
        catch (TimeoutException) { return 0; }
    }

    private int _disposed;

    /// <summary>Release the COM port. SerialPort.Close can block while a read is pending, so it runs on a worker with a time limit.</summary>
    public void Dispose()
    {
        if (System.Threading.Interlocked.Exchange(ref _disposed, 1) != 0) return;
        var t = new System.Threading.Thread(() =>
        {
            try { _p.DtrEnable = false; _p.RtsEnable = false; } catch { }
            try { _p.Close(); } catch { }
            try { _p.Dispose(); } catch { }
        }) { IsBackground = true, Name = "SerialClose" };
        t.Start();
        t.Join(2500);
    }
}

public sealed class TcpTransport : ITransport
{
    private readonly TcpClient _c;
    private readonly NetworkStream _s;

    public TcpTransport(string host, int port)
    {
        _c = new TcpClient { NoDelay = true };
        _c.Connect(host, port);
        _s = _c.GetStream();
        _s.ReadTimeout = 300;
        _s.WriteTimeout = 1000;
    }

    public void Write(byte[] data) => _s.Write(data, 0, data.Length);

    public int Read(byte[] buffer)
    {
        try
        {
            int n = _s.Read(buffer, 0, buffer.Length);
            if (n == 0) throw new IOException("Connection closed by peer");
            return n;
        }
        catch (IOException e) when (e.InnerException is SocketException { SocketErrorCode: SocketError.TimedOut or SocketError.WouldBlock })
        {
            return 0;
        }
    }

    public void Dispose() { try { _c.Close(); } catch { } }
}
