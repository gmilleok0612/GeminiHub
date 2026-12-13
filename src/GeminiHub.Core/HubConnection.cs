using System.Text;

namespace GeminiHub.Core;

public sealed class HubOptions
{
    public string Port { get; set; } = "COM1";
    public bool Dtr { get; set; } = true;   // stock driver asserts both lines
    public bool Rts { get; set; } = true;
    /// <summary>The hub is Arduino-style: opening the port resets it, so wait before talking.</summary>
    public int BootDelayMs { get; set; } = 2000;
    public int StatusIdleMs { get; set; } = 2000;
    public int LinkTimeoutMs { get; set; } = 10000;
    public int ConfirmMs { get; set; } = 2500;
    /// <summary>Firmware 310+ only: if the hub hears nothing for this long it puts both heaters back in Auto. 0 = off.</summary>
    public int DeadManSec { get; set; } = 120;
    public string LineEnding { get; set; } = "\n";
}

/// <summary>
/// Owns the serial link: reconnects automatically, parses frames on a reader thread, caches the latest
/// status, and offers writes that wait for the hub to report the new state.
/// </summary>
public sealed class HubConnection : IDisposable
{
    private readonly HubOptions _o;
    private readonly IHubLog _log;
    private readonly Func<string, bool, bool, ITransport> _open;
    private readonly object _writeLock = new();
    private readonly object _waitLock = new();
    private readonly List<(Func<HubStatus, bool> Pred, TaskCompletionSource<HubStatus> Tcs)> _waiters = new();
    private CancellationTokenSource? _cts;
    private Task? _supervisor;
    private volatile ITransport? _t;
    private volatile HubStatus? _latest;
    private long _lastRx, _lastStatus, _lastPoll, _lastKeep;
    private TaskCompletionSource<string>? _identWait, _verWait;
    private volatile bool _linkUp;
    private string? _lastError;

    public HubConnection(HubOptions o, IHubLog log, Func<string, bool, bool, ITransport>? opener = null)
    {
        _o = o; _log = log; _open = opener ?? TransportFactory.Open;
    }

    public HubStatus? Latest => _latest;
    /// <summary>Milliseconds since the last status frame arrived.</summary>
    public long StatusAgeMs => Clock.Ms - Interlocked.Read(ref _lastStatus);
    public bool LinkUp => _linkUp;
    public string? LastError => _lastError;
    public string? Ident { get; private set; }
    public int Firmware { get; private set; }
    public string PortName => _o.Port;
    public event Action<bool>? LinkChanged;
    public event Action<HubStatus>? StatusReceived;
    /// <summary>Raw frames, for the probe tool and diagnostics.</summary>
    public event Action<string>? FrameReceived;

    public void Start()
    {
        if (_supervisor != null) return;
        _cts = new CancellationTokenSource();
        _supervisor = Task.Run(() => SuperviseAsync(_cts.Token));
    }

    public void Stop()
    {
        var cts = _cts; var sup = _supervisor;
        _cts = null; _supervisor = null;
        if (cts == null) return;
        if (Firmware >= HubProtocol.SafeguardFirmware && _o.DeadManSec >= 30)
            try { Send(HubProtocol.ArmDeadMan(0)); Thread.Sleep(50); } catch { } // clean exit: disarm so other software is not surprised
        cts.Cancel();
        try { sup?.Wait(3000); } catch { }
        CloseTransport();
        SetLink(false);
        cts.Dispose();
    }

    public void Dispose() => Stop();

    public async Task<bool> WaitForLinkAsync(TimeSpan timeout, CancellationToken ct = default)
    {
        var end = DateTime.UtcNow + timeout;
        while (!_linkUp && DateTime.UtcNow < end)
        {
            ct.ThrowIfCancellationRequested();
            await Task.Delay(50, ct);
        }
        return _linkUp;
    }

    // ---------------------------------------------------------------- sending

    public void Send(string cmd)
    {
        var t = _t ?? throw new IOException(L.T("Hub link is down", "集线器连接已断开"));
        var bytes = Encoding.ASCII.GetBytes(cmd + _o.LineEnding);
        lock (_writeLock) t.Write(bytes);
        _log.Debug($"TX {cmd}");
    }

    /// <summary>
    /// Sends <paramref name="cmd"/> and waits for a status frame satisfying <paramref name="confirm"/>.
    /// Resends once if the hub does not confirm. Returns the confirming status, or null if never confirmed.
    /// </summary>
    public async Task<HubStatus?> SendConfirmedAsync(string cmd, Func<HubStatus, bool> confirm, CancellationToken ct = default)
    {
        for (int attempt = 0; attempt < 2; attempt++)
        {
            var tcs = new TaskCompletionSource<HubStatus>(TaskCreationOptions.RunContinuationsAsynchronously);
            lock (_waitLock) _waiters.Add((confirm, tcs));
            try
            {
                Send(cmd);
                await Task.Delay(120, ct);
                Send(HubProtocol.CmdStatus);
                var done = await Task.WhenAny(tcs.Task, Task.Delay(_o.ConfirmMs, ct));
                if (done == tcs.Task) return tcs.Task.Result;
                _log.Warn($"Hub did not confirm '{cmd}' (attempt {attempt + 1})");
            }
            finally
            {
                lock (_waitLock) _waiters.RemoveAll(w => w.Tcs == tcs);
            }
        }
        return null;
    }

    // ---------------------------------------------------------------- supervisor

    private async Task SuperviseAsync(CancellationToken ct)
    {
        int backoff = 1000;
        while (!ct.IsCancellationRequested)
        {
            var failure = new TaskCompletionSource<Exception>(TaskCreationOptions.RunContinuationsAsynchronously);
            try
            {
                await ConnectOnceAsync(ct, failure);
                _lastError = null;
                backoff = 1000;
                await RunAsync(ct, failure.Task);
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex)
            {
                _lastError = ex.Message;
                _log.Warn($"Hub link error: {ex.Message}");
            }
            finally
            {
                CloseTransport();
                SetLink(false);
            }
            try { await Task.Delay(backoff, ct); } catch (OperationCanceledException) { break; }
            backoff = Math.Min(backoff * 2, 10000);
        }
    }

    private async Task ConnectOnceAsync(CancellationToken ct, TaskCompletionSource<Exception> failure)
    {
        _log.Info($"Opening {_o.Port}");
        _latest = null;
        _t = _open(_o.Port, _o.Dtr, _o.Rts);
        _log.Info("Port opened");
        Touch(ref _lastRx);
        var transport = _t;
        new Thread(() => ReaderLoop(transport!, failure)) { IsBackground = true, Name = "GeminiHub.Reader" }.Start();

        await Task.Delay(_o.BootDelayMs, ct);

        _identWait = new(TaskCreationOptions.RunContinuationsAsynchronously);
        string? ident = null;
        for (int i = 0; i < 3 && ident == null; i++)
        {
            Send(HubProtocol.CmdIdentify);
            var d = await Task.WhenAny(_identWait.Task, Task.Delay(2000, ct), failure.Task);
            if (d == failure.Task) throw await failure.Task;
            if (d == _identWait.Task) ident = _identWait.Task.Result;
        }
        if (ident == null) throw new TimeoutException(L.T("No identify reply from hub (wrong port, driver, or baud?)", "集线器没有应答识别命令（端口、驱动或波特率不对？）"));
        if (ident != HubProtocol.IdentReply)
            throw new InvalidOperationException($"Unexpected device identity '{ident}'");
        Ident = ident;

        _verWait = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Send(HubProtocol.CmdVersion);
        var vd = await Task.WhenAny(_verWait.Task, Task.Delay(2000, ct), failure.Task);
        if (vd == failure.Task) throw await failure.Task;
        if (vd != _verWait.Task) throw new TimeoutException(L.T("No firmware version reply", "集线器没有返回固件版本"));
        Firmware = int.TryParse(_verWait.Task.Result, out var fw) ? fw : 0;
        if (Firmware < HubProtocol.MinFirmware)
            _log.Warn($"Firmware {Firmware} is older than {HubProtocol.MinFirmware}; behaviour is untested");

        for (int i = 0; i < 3 && _latest == null; i++)
        {
            Send(HubProtocol.CmdStatus);
            await Task.Delay(1000, ct);
            if (failure.Task.IsCompleted) throw await failure.Task;
        }
        if (_latest == null) throw new TimeoutException(L.T("No usable status frame from hub", "集线器没有返回可用的状态数据") + (_lastError != null ? " (" + _lastError + ")" : ""));
        if (Firmware >= HubProtocol.SafeguardFirmware && _o.DeadManSec >= 30)
        {
            Send(HubProtocol.ArmDeadMan(_o.DeadManSec));
            Touch(ref _lastKeep);
            _log.Info($"Dead-man timer armed: {_o.DeadManSec} s");
        }
        SetLink(true);
        _log.Info($"Hub connected: fw {Firmware}");
    }

    private async Task RunAsync(CancellationToken ct, Task<Exception> failure)
    {
        while (!ct.IsCancellationRequested)
        {
            await Task.Delay(250, ct);
            if (failure.IsCompleted) throw await failure;
            long now = Clock.Ms;
            if (now - Interlocked.Read(ref _lastRx) > _o.LinkTimeoutMs)
                throw new TimeoutException(L.T($"No data from hub for {_o.LinkTimeoutMs} ms", $"集线器已 {_o.LinkTimeoutMs} 毫秒没有数据"));
            if (now - Interlocked.Read(ref _lastStatus) > _o.StatusIdleMs &&
                now - Interlocked.Read(ref _lastPoll) > _o.StatusIdleMs)
            {
                Touch(ref _lastPoll);
                Send(HubProtocol.CmdStatus);
            }
            if (Firmware >= HubProtocol.SafeguardFirmware && _o.DeadManSec >= 30 &&
                now - Interlocked.Read(ref _lastKeep) > _o.DeadManSec * 1000L / 4)
            {
                Touch(ref _lastKeep);
                Send(HubProtocol.CmdKeepAlive);
            }
        }
    }

    // ---------------------------------------------------------------- reader

    private void ReaderLoop(ITransport t, TaskCompletionSource<Exception> failure)
    {
        var buf = new byte[512];
        var sb = new StringBuilder();
        try
        {
            while (ReferenceEquals(_t, t))
            {
                int n = t.Read(buf);
                if (n == 0) continue;
                Touch(ref _lastRx);
                for (int i = 0; i < n; i++)
                {
                    char c = (char)buf[i];
                    if (c == '#')
                    {
                        var f = HubProtocol.NormalizeFrame(sb.ToString());
                        sb.Clear();
                        if (f != null) HandleFrame(f);
                    }
                    else if (sb.Length < 1024) sb.Append(c);
                    else sb.Clear();
                }
            }
        }
        catch (Exception ex) when (ReferenceEquals(_t, t))
        {
            failure.TrySetResult(ex);
        }
        catch { /* transport replaced/closed on purpose */ }
    }

    private void HandleFrame(string f)
    {
        _log.Debug($"RX {f}");
        FrameReceived?.Invoke(f);
        switch (f[1])
        {
            case 'H': _identWait?.TrySetResult(f); break;
            case 'V': _verWait?.TrySetResult(f.Substring(2).Trim()); break;
            case 'G':
                if (!HubProtocol.TryParseStatus(f, out var st)) { _lastError = "unreadable status line from the hub: " + f; _log.Warn($"Unparseable status frame: {f}"); break; }
                _latest = st;
                Touch(ref _lastStatus);
                StatusReceived?.Invoke(st);
                List<TaskCompletionSource<HubStatus>> hit = new();
                lock (_waitLock)
                    foreach (var w in _waiters) if (w.Pred(st)) hit.Add(w.Tcs);
                foreach (var tcs in hit) tcs.TrySetResult(st);
                break;
            default: _log.Debug($"Ignoring frame {f}"); break;
        }
    }

    private void SetLink(bool up)
    {
        if (_linkUp == up) return;
        _linkUp = up;
        try { LinkChanged?.Invoke(up); } catch { }
    }

    private void CloseTransport()
    {
        var t = _t; _t = null;
        if (t == null) return;
        try { t.Dispose(); } catch { }
        _log.Info("Port closed");
    }

    private static void Touch(ref long field) => Interlocked.Exchange(ref field, Clock.Ms);
}
