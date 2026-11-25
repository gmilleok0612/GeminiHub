using System.Collections.Concurrent;

namespace GeminiHub.Core;

/// <summary>Shared hardware layer used by every ASCOM device and by the web UI.</summary>
public sealed class HubService : IDisposable
{
    private readonly ISettingsStore _store;
    private readonly IHubLog _log;
    private readonly Func<string, bool, bool, ITransport>? _opener;
    private readonly object _lk = new();
    private HubConnection? _conn;
    private int _clients;
    private bool _linkedBefore;
    private readonly ConcurrentDictionary<int, bool> _commandedChannels = new();
    private readonly int[] _commandedManual = { -1, -1 };
    private readonly bool?[] _commandedEnable = { null, null };
    private readonly long[] _modeCmdTick = new long[2];
    private readonly long[] _sensorLostTick = new long[2];
    private readonly long[] _sensorOkTick = new long[2];
    private readonly bool[] _fallback = new bool[2];
    private Timer? _supervisor;
    private readonly CsvLogger _csv;

    public HubService(ISettingsStore store, IHubLog? log = null, Func<string, bool, bool, ITransport>? opener = null)
    {
        _store = store; _log = log ?? NullHubLog.Instance; _opener = opener;
        _csv = new CsvLogger(store, _log);
        _supervisor = new Timer(_ => SuperviseDew(), null, 1000, 1000);
    }

    /// <summary>Shown when no port is configured; each front end sets its own wording.</summary>
    public string NoPortMessage { get; set; } = L.T("No COM port configured. Open the driver's Setup dialog and choose the hub's port.", "未配置 COM 端口。请打开驱动的设置窗口并选择集线器的端口。");

    public HubSettings Settings => _store.Current;
    public bool LinkUp => _conn?.LinkUp ?? false;
    public string? LastError => _conn?.LastError;
    public int Firmware => _conn?.Firmware ?? 0;
    public bool DewFallbackActive(int heater) => _fallback[heater - 1];
    public HubStatus? Status => LinkUp ? _conn!.Latest : null;
    public bool Running => _conn != null;

    // ------------------------------------------------------------ lifetime

    public void StartIfHolding()
    {
        if (Settings.HoldPortOpen && !string.IsNullOrWhiteSpace(Settings.Port)) EnsureConnection();
    }

    public void Acquire()
    {
        lock (_lk) _clients++;
        EnsureConnection();
    }

    public void Release()
    {
        lock (_lk)
        {
            if (_clients > 0) _clients--;
            if (_clients == 0 && !Settings.HoldPortOpen) StopConnection();
        }
    }

    public async Task<bool> WaitForLinkAsync(TimeSpan t) =>
        _conn != null && await _conn.WaitForLinkAsync(t);

    private void EnsureConnection()
    {
        lock (_lk)
        {
            if (_conn != null) return;
            if (string.IsNullOrWhiteSpace(Settings.Port))
                throw new HubException(NoPortMessage);
            var o = new HubOptions { Port = Settings.Port, Dtr = Settings.Dtr, Rts = Settings.Rts };
            _conn = new HubConnection(o, _log, _opener);
            _conn.LinkChanged += up => { if (up) Task.Run(OnLinkUp); };
            _conn.StatusReceived += _csv.OnStatus;
            _conn.Start();
        }
    }

    private void StopConnection()
    {
        HubConnection? c;
        lock (_lk) { c = _conn; _conn = null; _linkedBefore = false; }
        c?.Stop();
        _csv.EndSession();
    }

    /// <summary>Apply new settings (e.g. port change): drop the link so it reopens with the new options.</summary>
    public void Restart()
    {
        StopConnection();
        if (_clients > 0 || Settings.HoldPortOpen) { try { EnsureConnection(); } catch { } }
    }

    public void Dispose()
    {
        _supervisor?.Dispose();
        StopConnection();
    }

    // ------------------------------------------------------------ link-up

    private async Task OnLinkUp()
    {
        try
        {
            bool reconnect = _linkedBefore;
            _linkedBefore = true;
            for (int h = 1; h <= 2; h++)
            {
                await SendModeAsync(h);
                // Re-apply the last Manual percent chosen (Setup window or a client) when the hub comes up in Manual.
                if (GetDewMode(h) == DewMode.Manual && Settings.DewManual[h - 1] >= 0)
                    _conn!.Send(HubProtocol.SetDewManual(h, Settings.DewManual[h - 1]));
            }
            if (reconnect && Settings.RestoreOnReconnect)
            {
                _log.Info("Link restored: re-applying commanded outputs");
                foreach (var kv in _commandedChannels)
                    await _conn!.SendConfirmedAsync(HubProtocol.Channel(kv.Key, kv.Value), s => ChannelOn(s, kv.Key) == kv.Value);
                for (int h = 1; h <= 2; h++)
                {
                    var mode = (DewMode)Settings.DewModes[h - 1];
                    if (mode == DewMode.Manual && _commandedManual[h - 1] >= 0)
                        _conn!.Send(HubProtocol.SetDewManual(h, _commandedManual[h - 1]));
                    else if (mode != DewMode.Manual && _commandedEnable[h - 1] is bool en)
                        _conn!.Send(HubProtocol.SetDewEnable(h, en));
                }
            }
        }
        catch (Exception ex) { _log.Warn($"Post-connect setup failed: {ex.Message}"); }
    }

    // ------------------------------------------------------------ outputs

    public static bool ChannelOn(HubStatus s, int ch) => ch == 1 || (ch <= 5 ? s.Dc[ch - 2] : s.Usb[ch - 6]);

    public void SetChannel(int ch, bool on)
    {
        var c = Conn();
        var st = c.SendConfirmedAsync(HubProtocol.Channel(ch, on), s => ChannelOn(s, ch) == on).GetAwaiter().GetResult();
        if (st == null) throw new HubException(L.T($"Hub did not confirm output {ch} = {(on ? "on" : "off")}", $"集线器未确认输出 {ch} = {(on ? "开" : "关")}"));
        _commandedChannels[ch] = on;
    }

    public DewMode GetDewMode(int heater) => (DewMode)Settings.DewModes[heater - 1];

    public void SetDewMode(int heater, DewMode m)
    {
        Settings.DewModes[heater - 1] = (int)m;
        _fallback[heater - 1] = false;
        _store.Save();
        SendModeAsync(heater).GetAwaiter().GetResult();
        // Entering Manual: put back the power the user last chose, so the heater (and the readouts) don't sit at the
        // hub's own leftover value. Never fatal: the mode change itself already went through.
        if (m == DewMode.Manual && Settings.DewManual[heater - 1] >= 0 && LinkUp)
        {
            try { SetDewValue(heater, Settings.DewManual[heater - 1]); }
            catch (Exception ex) { _log.Warn($"Heater {heater}: could not restore Manual {Settings.DewManual[heater - 1]}%: {ex.Message}"); }
        }
    }

    /// <summary>
    /// Plain on/off use of a dew port (hub "Switch" mode). Puts the port in Switch mode if it is not already, then
    /// enables/disables it and waits for the hub to report the new state.
    /// </summary>
    public void SetDewSwitch(int heater, bool on)
    {
        var c = Conn();
        if (GetDewMode(heater) != DewMode.Switch)
        {
            Settings.DewModes[heater - 1] = (int)DewMode.Switch;
            _fallback[heater - 1] = false;
            _store.Save();
            SendModeAsync(heater).GetAwaiter().GetResult();
            Thread.Sleep(300);   // let the hub take the mode before the enable command
        }
        var st = c.SendConfirmedAsync(HubProtocol.SetDewEnable(heater, on), s => (s.DewAutoValue[heater - 1] > 0) == on).GetAwaiter().GetResult();
        if (st == null) throw new HubException(L.T($"Hub did not confirm port DEW{heater + 5} = {(on ? "on" : "off")}", $"集线器未确认 DEW{heater + 5} = {(on ? "开" : "关")}"));
        _commandedEnable[heater - 1] = on;
    }

    /// <summary>True when the port is in Switch mode and the hub reports it on.</summary>
    public bool DewSwitchOn(int heater, HubStatus s) => GetDewMode(heater) == DewMode.Switch && s.DewAutoValue[heater - 1] > 0;

    private async Task SendModeAsync(int heater)
    {
        var c = _conn ?? throw new IOException("no link");
        var m = (DewMode)Settings.DewModes[heater - 1];
        Interlocked.Exchange(ref _modeCmdTick[heater - 1], Clock.Ms);
        string cmd = HubProtocol.SetDewMode(heater, m);
        if (m == DewMode.Auto)
        {
            var st = await c.SendConfirmedAsync(cmd, s => s.DewModeFlag[heater - 1] == 0);
            if (st == null) _log.Warn($"Heater {heater}: hub did not report Auto mode after {cmd}");
        }
        else c.Send(cmd);   // flag values for Manual/Switch are not documented; send and trust
    }

    public double GetDewValue(int heater, HubStatus s) =>
        GetDewMode(heater) == DewMode.Manual ? s.DewManualPercent[heater - 1] : (s.DewAutoValue[heater - 1] > 0 ? 100 : 0);

    public void SetDewValue(int heater, double value)
    {
        var c = Conn();
        if (GetDewMode(heater) == DewMode.Manual)
        {
            int pct = (int)Math.Round(Num.Clamp(value, 0, 100));
            var st = c.SendConfirmedAsync(HubProtocol.SetDewManual(heater, pct),
                s => Math.Abs(s.DewManualPercent[heater - 1] - pct) < 1.0).GetAwaiter().GetResult();
            if (st == null) throw new HubException(L.T($"Hub did not confirm heater {heater} = {pct}%", $"集线器未确认加热带 {heater} = {pct}%"));
            _commandedManual[heater - 1] = pct;
            Settings.DewManual[heater - 1] = pct; _store.Save();
        }
        else
        {
            bool on = value > 0;
            c.Send(HubProtocol.SetDewEnable(heater, on));
            _commandedEnable[heater - 1] = on;
        }
    }

    private HubConnection Conn() =>
        (LinkUp ? _conn : null) ?? throw new HubNotConnectedException(L.T("Hub link is down (reconnecting)", "集线器连接已断开（正在重连）"));

    // ------------------------------------------------------------ dew supervisor

    private void SuperviseDew()
    {
        try
        {
            var c = _conn; var s = Status;
            if (c == null || s == null) return;
            long now = Clock.Ms;
            for (int h = 1; h <= 2; h++)
            {
                int i = h - 1;
                if (GetDewMode(h) != DewMode.Auto) { _fallback[i] = false; continue; }
                bool ok = s.AhtPresent && s.DsPresent;
                if (ok) { _sensorLostTick[i] = 0; if (_sensorOkTick[i] == 0) _sensorOkTick[i] = now; }
                else { _sensorOkTick[i] = 0; if (_sensorLostTick[i] == 0) _sensorLostTick[i] = now; }

                if (!_fallback[i])
                {
                    if (!ok && Settings.DewSensorFallback && now - _sensorLostTick[i] > Settings.DewFallbackDelaySec * 1000L)
                    {
                        _log.Warn($"Heater {h}: AHT20/DS18B20 missing for {Settings.DewFallbackDelaySec}s, falling back to Manual");
                        _fallback[i] = true;
                        c.Send(HubProtocol.SetDewMode(h, DewMode.Manual));
                        if (Settings.DewFallbackPercent >= 0) c.Send(HubProtocol.SetDewManual(h, Settings.DewFallbackPercent));
                    }
                    else if (ok && s.DewModeFlag[i] != 0 && now - Interlocked.Read(ref _modeCmdTick[i]) > 4000)
                    {
                        // Same repair the stock driver does: hub should be in Auto but reports otherwise.
                        _log.Info($"Heater {h}: hub not in Auto, re-sending");
                        Interlocked.Exchange(ref _modeCmdTick[i], now);
                        c.Send(HubProtocol.SetDewMode(h, DewMode.Auto));
                    }
                }
                else if (ok && now - _sensorOkTick[i] > 5000)
                {
                    _log.Info($"Heater {h}: sensors back, returning to Auto");
                    _fallback[i] = false;
                    Interlocked.Exchange(ref _modeCmdTick[i], now);
                    c.Send(HubProtocol.SetDewMode(h, DewMode.Auto));
                }
            }
        }
        catch (Exception ex) { _log.Debug($"Dew supervisor: {ex.Message}"); }
    }
}
