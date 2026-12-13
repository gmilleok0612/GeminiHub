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
    // DewSmart
    private readonly DewPid[] _pid = { new DewPid(), new DewPid() };
    private readonly long[] _smartLastEval = new long[2];
    private readonly long[] _smartModeTick = new long[2];
    private readonly bool[] _smartHubManual = new bool[2];
    private readonly bool[] _smartLoaded = new bool[2];
    private readonly bool[] _smartCeilLatched = new bool[2];
    private readonly bool[] _smartBoostLogged = new bool[2];
    private readonly bool[] _smartMismatchLogged = new bool[2], _smartCannotHoldLogged = new bool[2];
    private readonly int[] _smartLastSent = { -1, -1 };
    private readonly string[] _smartState = { "", "" };
    private readonly bool[] _learnAsked = new bool[2];
    private readonly double[] _learnAskedVal = { double.NaN, double.NaN };
    private readonly double[] _discardRef = { double.NaN, double.NaN };
    private readonly object _smartLk = new();
    public BenchSim Bench { get; }
    private bool _benchLogged;

    public HubService(ISettingsStore store, IHubLog? log = null, Func<string, bool, bool, ITransport>? opener = null)
    {
        _store = store; _log = log ?? NullHubLog.Instance; _opener = opener;
        Bench = new BenchSim(() => _store.Current);
        Bench.Changed += () => { ResetDewSmart(1); ResetDewSmart(2); };   // learning done against the simulation must not carry over to the next night or to the real sky
        _csv = new CsvLogger(store, _log)
        {
            ExtraHeader = "Pid1Mode,Pid1TargetC,Pid1SuggestPct,Pid1BaselinePct,Pid1IntegralPct,Pid1State,Pid2Mode,Pid2TargetC,Pid2SuggestPct,Pid2BaselinePct,Pid2IntegralPct,Pid2State",
            ExtraValues = SmartCsvValues
        };
        _supervisor = new Timer(_ => { SuperviseDew(); DewSmartTick(); }, null, 1000, 1000);
    }

    /// <summary>Shown when no port is configured; each front end sets its own wording.</summary>
    public string NoPortMessage { get; set; } = L.T("No COM port configured. Open the driver's Setup dialog and choose the hub's port.", "未配置 COM 端口。请打开驱动的设置窗口并选择集线器的端口。");

    public HubSettings Settings => _store.Current;
    public bool LinkUp => _conn?.LinkUp ?? false;
    public string? LastError => _conn?.LastError;
    public int Firmware => _conn?.Firmware ?? 0;
    public bool DewFallbackActive(int heater) => _fallback[heater - 1];
    public HubStatus? Status { get { if (!LinkUp) return null; var l = _conn!.Latest; return l == null ? null : Bench.Apply(l); } }
    /// <summary>True while the bench simulation replaces the sensor readings.</summary>
    public bool BenchActive => Settings.BenchSimEnabled;
    public bool Running => _conn != null;

    // ------------------------------------------------------------ lifetime

    public void StartIfHolding()
    {
        if (Settings.HoldPortOpen && !string.IsNullOrWhiteSpace(Settings.EffectivePort)) EnsureConnection();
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
            if (string.IsNullOrWhiteSpace(Settings.EffectivePort))
                throw new HubException(NoPortMessage);
            var o = new HubOptions { Port = Settings.EffectivePort, Dtr = Settings.Dtr, Rts = Settings.Rts };
            _conn = new HubConnection(o, _log, _opener);
            _conn.LinkChanged += up => { if (up) Task.Run(OnLinkUp); };
            _conn.StatusReceived += st => _csv.OnStatus(Bench.Apply(st));
            _conn.Start();
        }
    }

    private void StopConnection()
    {
        HubConnection? c;
        lock (_lk) { c = _conn; _conn = null; _linkedBefore = false; }
        if (c != null) ReturnActiveToAuto(c);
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
            lock (_smartLk) for (int k = 0; k < 2; k++) { _smartHubManual[k] = false; _smartLastSent[k] = -1; _smartLastEval[k] = 0; }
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

    /// <summary>True when this heater is in AUTO and the probes it depends on are missing. A firmware-Auto heater depends on the REAL hub probes (a bench simulation does not feed the hub); a DewSmart heater on the readings DewSmart uses (simulated on the bench). Manual and Switch heaters do not use the probes.</summary>
    public bool HeaterSensorsMissing(int heater)
    {
        if (!LinkUp || GetDewMode(heater) != DewMode.Auto) return false;
        var raw = _conn!.Latest; if (raw == null) return false;
        var s = DewSmartEngaged(heater) ? Status : raw;
        return s != null && !(s.AhtPresent && s.DsPresent);
    }

    public DewMode GetDewMode(int heater) => (DewMode)Settings.DewModes[heater - 1];

    public void SetDewMode(int heater, DewMode m)
    {
        CancelSmartByUser(heater);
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
        CancelSmartByUser(heater);
        var c = Conn();
        if (GetDewMode(heater) != DewMode.Switch)
        {
            Settings.DewModes[heater - 1] = (int)DewMode.Switch;
            _fallback[heater - 1] = false;
            _store.Save();
            SendModeAsync(heater).GetAwaiter().GetResult();
            Thread.Sleep(300);   // let the hub take the mode before the enable command
        }
        var st = c.SendConfirmedAsync(HubProtocol.SetDewEnable(heater, on), s => (s.DewEnabled[heater - 1] > 0) == on).GetAwaiter().GetResult();
        if (st == null) throw new HubException(L.T($"Hub did not confirm port DEW{heater + 5} = {(on ? "on" : "off")}", $"集线器未确认 DEW{heater + 5} = {(on ? "开" : "关")}"));
        _commandedEnable[heater - 1] = on;
    }

    /// <summary>True when the port is in Switch mode and the hub reports it on.</summary>
    public bool DewSwitchOn(int heater, HubStatus s) => GetDewMode(heater) == DewMode.Switch && s.DewEnabled[heater - 1] > 0;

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
        GetDewMode(heater) == DewMode.Manual ? s.DewOutputPct[heater - 1] : (s.DewEnabled[heater - 1] > 0 ? 100 : 0);

    public void SetDewValue(int heater, double value)
    {
        CancelSmartByUser(heater);
        var c = Conn();
        if (GetDewMode(heater) == DewMode.Manual)
        {
            int pct = (int)Math.Round(Num.Clamp(value, 0, 100));
            var st = c.SendConfirmedAsync(HubProtocol.SetDewManual(heater, pct),
                s => Math.Abs(s.DewOutputPct[heater - 1] - pct) < 1.0).GetAwaiter().GetResult();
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

    // ------------------------------------------------------------ DewSmart (software dew-margin controller)

    public sealed class DewSmartInfo
    {
        public DewSmartMode Mode; public string State = "";
        public double TargetC, MarginC = double.NaN, SuggestPct, BaselinePct, IntegralPct;
        public int MaxPct; public bool Mismatch, Cautious, HubManual, CannotHold; public int AutoResets;
    }

    public DewSmartInfo DewSmart(int heater)
    {
        int i = heater - 1;
        lock (_smartLk)
        {
            var p = _pid[i];
            return new DewSmartInfo
            {
                Mode = (DewSmartMode)Num.Clamp(Settings.DewSmartMode[i], 0, 2), State = _smartState[i],
                TargetC = Settings.DewSmartTarget[i], MaxPct = Settings.DewSmartMaxPct[i], MarginC = p.Margin,
                SuggestPct = p.Output, BaselinePct = p.Baseline, IntegralPct = p.Integral,
                Mismatch = p.Mismatch, Cautious = p.Cautious, HubManual = _smartHubManual[i], CannotHold = p.CannotHold, AutoResets = p.AutoResets
            };
        }
    }

    /// <summary>Short text for the live window while DewSmart has something to say (mismatch or lost data); empty otherwise.</summary>
    public string DewSmartNotice
    {
        get
        {
            lock (_smartLk)
                for (int i = 0; i < 2; i++)
                {
                    if (Settings.DewSmartMode[i] == 0) continue;
                    if (_smartCeilLatched[i])
                        return L.T($"DewSmart DEW{i + 6}: lens is over its temperature limit - heater off until it cools",
                                   $"DewSmart DEW{i + 6}：镜头温度超出上限 - 加热带关闭，待降温后恢复");
                    if (_pid[i].CannotHold)
                        return L.T($"DewSmart DEW{i + 6}: heater is at its power cap and cannot reach the target margin - strap too weak? Raise the cap or watch for dew",
                                   $"DewSmart DEW{i + 6}：加热带已达功率上限，无法达到目标温差 - 加热带功率不足？请提高上限或留意结露");
                    if (_pid[i].Mismatch)
                        return L.T($"DewSmart DEW{i + 6}: learned power no longer fits - relearning",
                                   $"DewSmart DEW{i + 6}：已学习的功率不再适用 - 正在重新学习");
                }
            return "";
        }
    }

    /// <summary>True while the heater's active equipment profile has learning frozen.</summary>
    public bool IsProfileFrozen(int i)
    {
        try { var n = Settings.DewProfileActive[i]; if (string.IsNullOrEmpty(n)) return false; foreach (var pr in Settings.DewProfiles) if (pr.Name == n) return pr.Frozen; } catch { }
        return false;
    }
    public string ActiveProfileName(int heater) { try { return Settings.DewProfileActive[heater - 1] ?? ""; } catch { return ""; } }
    /// <summary>Learned power waiting for confirmation (percent), or -1.</summary>
    public double PendingLearned(int heater) => Settings.DewSmartPending[heater - 1];
    public double SavedLearned(int heater) => Settings.DewSmartBaseline[heater - 1];
    /// <summary>What DewSmart is using right now (percent): the learned value of this session.</summary>
    public double LiveLearned(int heater) { lock (_smartLk) return _pid[heater - 1].Baseline; }
    /// <summary>A newly learned power is waiting and the user has not been asked about this value yet; asked once DewSmart is holding steady (or is not in control).</summary>
    public bool LearnPromptDue(int heater)
    {
        int i = heater - 1;
        lock (_smartLk)
            return Settings.DewSmartPending[i] >= 0 && !_learnAsked[i] && !IsProfileFrozen(i)
                && (_pid[i].Settled || Settings.DewSmartMode[i] != (int)DewSmartMode.Active);
    }
    public void MarkLearnAsked(int heater) { int i = heater - 1; lock (_smartLk) { _learnAsked[i] = true; _learnAskedVal[i] = Settings.DewSmartPending[i]; } }
    /// <summary>The user confirmed: the pending learned power becomes the saved one (and the active profile's).</summary>
    public void CommitLearned(int heater, double? shown = null)
    {
        int i = heater - 1;
        lock (_smartLk)
        {
            double p = shown ?? Settings.DewSmartPending[i]; if (p < 0) return;   // shown = the value the user was looking at (the controller keeps running while a dialog is open)
            Settings.DewSmartBaseline[i] = p; SyncProfileBaseline(i); Settings.DewSmartPending[i] = -1; _discardRef[i] = double.NaN; _learnAsked[i] = false; _learnAskedVal[i] = double.NaN;
        }
        try { _store.Save(); } catch { }
        _log.Info($"DewSmart heater {heater}: learned power {Settings.DewSmartBaseline[i]:0.0} % saved (confirmed)");
    }
    /// <summary>The user chose where to keep the pending learned power: an existing profile (profileName) or a new one (created from this heater's current settings).
    /// The heater's own saved value is left alone unless the target is its active profile.</summary>
    public void CommitLearnedToProfile(int heater, string profileName)
    {
        int i = heater - 1; profileName = (profileName ?? "").Trim();
        if (profileName.Length == 0 || profileName == Settings.DewProfileActive[i]) { CommitLearned(heater); return; }
        lock (_smartLk)
        {
            double p = Settings.DewSmartPending[i]; if (p < 0) return;
            var pr = Settings.DewProfiles.Find(x => x.Name == profileName);
            if (pr == null)
            {
                if (Settings.DewProfiles.Count >= 40) return;
                pr = new DewProfile { Name = profileName, Target = Settings.DewSmartTarget[i], Ref = Settings.DewSmartRef[i], MaxPct = Settings.DewSmartMaxPct[i],
                                      CeilAboveAmbC = Settings.DewSmartCeilAboveAmbC[i], CeilAbsC = Settings.DewSmartCeilAbsC[i] };
                Settings.DewProfiles.Add(pr);
            }
            pr.Baseline = p;
            Settings.DewSmartPending[i] = -1; _discardRef[i] = _pid[i].Baseline; _learnAsked[i] = false; _learnAskedVal[i] = double.NaN;   // the heater's own saved value stays; do not ask again for this value
        }
        try { _store.Save(); } catch { }
        _log.Info($"DewSmart heater {heater}: learned power saved to profile \"{profileName}\" (confirmed)");
    }
    /// <summary>Exit dialog "Save": the learned power becomes the saved one and the active profile is updated with this heater's current settings too.</summary>
    public void SaveLearnedAndProfile(int heater, double? shown = null)
    {
        int i = heater - 1;
        CommitLearned(heater, shown);
        lock (_smartLk)
        {
            var n = Settings.DewProfileActive[i]; if (string.IsNullOrEmpty(n)) { try { _store.Save(); } catch { } return; }
            var pr = Settings.DewProfiles.Find(x => x.Name == n);
            if (pr != null)
            {
                pr.Target = Settings.DewSmartTarget[i]; pr.Ref = Settings.DewSmartRef[i]; pr.MaxPct = Settings.DewSmartMaxPct[i];
                pr.CeilAboveAmbC = Settings.DewSmartCeilAboveAmbC[i]; pr.CeilAbsC = Settings.DewSmartCeilAbsC[i]; pr.Baseline = Settings.DewSmartBaseline[i];
            }
        }
        try { _store.Save(); } catch { }
    }
    /// <summary>Exit dialog "Save As": a new (or replaced) profile from this heater's current settings and learned power; it becomes the active profile.</summary>
    public bool SaveLearnedAsNewProfile(int heater, string name, double? shown = null)
    {
        int i = heater - 1; name = (name ?? "").Replace("|", " ").Trim(); if (name.Length == 0) return false;
        lock (_smartLk)
        {
            double p = shown ?? Settings.DewSmartPending[i]; if (p < 0) return false;
            var pr = Settings.DewProfiles.Find(x => x.Name == name);
            if (pr == null) { if (Settings.DewProfiles.Count >= 40) return false; pr = new DewProfile { Name = name }; Settings.DewProfiles.Add(pr); }
            pr.Target = Settings.DewSmartTarget[i]; pr.Ref = Settings.DewSmartRef[i]; pr.MaxPct = Settings.DewSmartMaxPct[i];
            pr.CeilAboveAmbC = Settings.DewSmartCeilAboveAmbC[i]; pr.CeilAbsC = Settings.DewSmartCeilAbsC[i]; pr.Baseline = p; pr.Frozen = false;
            Settings.DewSmartBaseline[i] = p; Settings.DewProfileActive[i] = name;
            Settings.DewSmartPending[i] = -1; _discardRef[i] = double.NaN; _learnAsked[i] = false; _learnAskedVal[i] = double.NaN;
        }
        try { _store.Save(); } catch { }
        _log.Info($"DewSmart heater {heater}: learned power saved to new profile \"{name}\" (confirmed at exit)");
        return true;
    }
    public DewProfile? GetProfile(string name) { lock (_smartLk) return Settings.DewProfiles.Find(x => x.Name == name); }
    public System.Collections.Generic.List<string> ProfileNames() { lock (_smartLk) return Settings.DewProfiles.ConvertAll(x => x.Name); }

    /// <summary>The user declined: the saved value stays. The same learned value is not offered again.</summary>
    public void DiscardLearned(int heater)
    {
        int i = heater - 1;
        lock (_smartLk) { _discardRef[i] = _pid[i].Baseline; Settings.DewSmartPending[i] = -1; _learnAsked[i] = false; _learnAskedVal[i] = double.NaN; }
        try { _store.Save(); } catch { }
        _log.Info($"DewSmart heater {heater}: learned power not saved (declined); saved value {Settings.DewSmartBaseline[i]:0.0} % kept");
    }

    /// <summary>Keep the active equipment profile's learned power equal to the live one.</summary>
    private void SyncProfileBaseline(int i)
    {
        try
        {
            var n = Settings.DewProfileActive[i]; if (string.IsNullOrEmpty(n)) return;
            foreach (var pr in Settings.DewProfiles) if (pr.Name == n) pr.Baseline = Settings.DewSmartBaseline[i];
        }
        catch { }
    }

    /// <summary>Start DewSmart from a saved learned power (equipment profile loaded). It still begins cautious, but needs far less time to settle.</summary>
    public void LoadDewBaseline(int heater, double baselinePct)
    {
        int i = heater - 1;
        lock (_smartLk)
        {
            _pid[i].Reset(0);
            _smartMismatchLogged[i] = false; _smartCannotHoldLogged[i] = false; _smartLastEval[i] = 0;
            Settings.DewSmartBaseline[i] = Num.Clamp(baselinePct, 0, 100); _smartLoaded[i] = false;
            Settings.DewSmartPending[i] = -1; _discardRef[i] = double.NaN; _learnAsked[i] = false; _learnAskedVal[i] = double.NaN;
        }
        try { _store.Save(); } catch { }
        _log.Info($"DewSmart heater {heater}: equipment profile loaded, learned power {baselinePct:0.0} %");
    }

    /// <summary>Forget what DewSmart learned for this heater (new scope or probe position). Starts cautious again.</summary>
    public void ResetDewSmart(int heater)
    {
        int i = heater - 1;
        lock (_smartLk)
        {
            _pid[i].Reset(0);
            _smartMismatchLogged[i] = false; _smartCannotHoldLogged[i] = false; _smartLastEval[i] = 0;
            Settings.DewSmartBaseline[i] = 0; _smartLoaded[i] = true; SyncProfileBaseline(i);
            Settings.DewSmartPending[i] = -1; _discardRef[i] = double.NaN; _learnAsked[i] = false; _learnAskedVal[i] = double.NaN;
        }
        try { _store.Save(); } catch { }
        _log.Info($"DewSmart heater {heater}: learning reset");
    }

    private string SmartCsvValues()
    {
        string F(double v, string f) => double.IsNaN(v) || double.IsInfinity(v) ? "" : v.ToString(f, System.Globalization.CultureInfo.InvariantCulture);
        var parts = new List<string>();
        lock (_smartLk)
            for (int i = 0; i < 2; i++)
            {
                var p = _pid[i]; int m = Num.Clamp(Settings.DewSmartMode[i], 0, 2);
                string st = (_smartState[i] ?? "").Replace(",", ";").Replace("\"", "'");
                parts.Add(m.ToString(System.Globalization.CultureInfo.InvariantCulture));
                parts.Add(F(Settings.DewSmartTarget[i], "0.0")); parts.Add(m == 0 ? "" : F(p.Output, "0.0"));
                parts.Add(m == 0 ? "" : F(p.Baseline, "0.0")); parts.Add(m == 0 ? "" : F(p.Integral, "0.0"));
                parts.Add("\"" + st + "\"");
            }
        return string.Join(",", parts);
    }

    /// <summary>True while DewSmart is Active on this heater (it owns the heater; the hub's own Auto is only the fallback).</summary>
    public bool DewSmartEngaged(int heater) => Settings.DewSmartMode[heater - 1] == (int)DewSmartMode.Active;

    /// <summary>Hand the heater to DewSmart (Active). The hub is put in Auto first so DewSmart takes over from a known state and has Auto to fall back to.</summary>
    public void EngageDewSmart(int heater)
    {
        int i = heater - 1;
        if (DewSmartEngaged(heater)) return;
        SetDewMode(heater, DewMode.Auto); SetDewValue(heater, 1);   // (SetDewMode cancels nothing here: DewSmart is not Active yet)
        lock (_smartLk) { Settings.DewSmartMode[i] = (int)DewSmartMode.Active; _smartHubManual[i] = false; _smartLastSent[i] = -1; }
        try { _store.Save(); } catch { }
        _log.Info($"DewSmart heater {heater}: engaged from the window");
    }

    /// <summary>Put the heater in AUTO the way the user chose for it (DewAutoEngine): the hub firmware's Auto, Auto with DewSmart only watching, or DewSmart in control.</summary>
    public void EngageAuto(int heater)
    {
        int i = heater - 1, eng = Num.Clamp(Settings.DewAutoEngine[i], 0, 2);
        if (eng == (int)DewSmartMode.Active) { EngageDewSmart(heater); return; }
        SetDewMode(heater, DewMode.Auto); SetDewValue(heater, 1);   // also ends an Active DewSmart; value 1 enables the Auto heater
        lock (_smartLk) { Settings.DewSmartMode[i] = eng; _smartHubManual[i] = false; _smartLastSent[i] = -1; }
        try { _store.Save(); } catch { }
        _log.Info($"Heater {heater}: AUTO = {(eng == 1 ? "hub firmware Auto, DewSmart monitoring" : "hub firmware Auto")}");
    }

    /// <summary>The AUTO choice was changed in settings: apply it now if the heater is in AUTO (a heater in Manual or Switch is left alone).</summary>
    public void ApplyAutoEngine(int heater) { if (GetDewMode(heater) == DewMode.Auto) EngageAuto(heater); }

    private void CancelSmartByUser(int heater)
    {
        int i = heater - 1;
        if (Settings.DewSmartMode[i] != (int)DewSmartMode.Active) return;
        lock (_smartLk) { Settings.DewSmartMode[i] = (int)DewSmartMode.Off; _smartHubManual[i] = false; _smartLastSent[i] = -1; _smartState[i] = "Off"; }
        try { _store.Save(); } catch { }
        _log.Info($"DewSmart heater {heater}: turned off because the heater was set by hand");
    }

    private void SmartToAuto(int heater, string why)
    {
        int i = heater - 1;
        try { _conn?.Send(HubProtocol.SetDewMode(heater, DewMode.Auto)); } catch { }
        Interlocked.Exchange(ref _modeCmdTick[i], Clock.Ms);
        _smartHubManual[i] = false; _smartLastSent[i] = -1; _smartLastEval[i] = 0;
        _log.Info($"DewSmart heater {heater}: back to hub Auto ({why})");
    }

    private void ReturnActiveToAuto(HubConnection c)
    {
        bool any = false;
        lock (_smartLk)
            for (int i = 0; i < 2; i++)
                if (_smartHubManual[i])
                {
                    try { c.Send(HubProtocol.SetDewMode(i + 1, DewMode.Auto)); any = true; _log.Info($"DewSmart heater {i + 1}: back to hub Auto (disconnecting)"); } catch { }
                    _smartHubManual[i] = false; _smartLastSent[i] = -1; _smartLastEval[i] = 0;
                }
        if (any) Thread.Sleep(200);   // let the commands leave the port before it closes
    }

    private static bool Finite(double v) => !double.IsNaN(v) && !double.IsInfinity(v);

    private void DewSmartTick()
    {
        if (Settings.BenchSimEnabled != _benchLogged)
        {
            _benchLogged = Settings.BenchSimEnabled;
            _log.Warn(_benchLogged ? $"SIMULATION ON: built-in simulated hub, speed x{Bench.Speed:0.#}"
                                   : "Simulation off");
            if (_benchLogged)
            {
                var b = Settings;
                _log.Info($"Simulation settings: air {b.BenchAmbientC:0.0} C falling {b.BenchFallCPerHour:0.0} C/h to floor {b.BenchFloorC:0.0} C, humidity {b.BenchHumidity:0} % rising {b.BenchHumidityRisePerHour:0.0} %/h, "
                        + $"lens below air {b.BenchLensBelowAirC:0.0} C, strap rise {b.BenchStrapRiseC:0.0} C, glass below probe {b.BenchGlassBelowProbeC:0.0} C, lag {b.BenchLagMinutes:0.#} min, dead time {b.BenchDeadTimeSec:0} s, driving heater {b.BenchHeater}, "
                        + $"sensors: humidity {(b.BenchHumiditySensor ? "yes" : "no")}, lens {(b.BenchLensSensor ? "yes" : "no")}");
            }
        }
        try { lock (_smartLk) { DewSmartOne(0); DewSmartOne(1); } }
        catch (Exception ex) { _log.Debug("DewSmart: " + ex.Message); }
    }

    const double AimBiasC = 0.0556;
    private void DewSmartOne(int i)
    {
        int h = i + 1;
        var mode = (DewSmartMode)Num.Clamp(Settings.DewSmartMode[i], 0, 2);
        var pid = _pid[i];
        if (mode == DewSmartMode.Off)
        {
            if (_smartHubManual[i]) SmartToAuto(h, "DewSmart off");
            _smartState[i] = L.T("Off", "关闭"); return;
        }
        var c = _conn; var s = Status;
        if (c == null || s == null || c.StatusAgeMs > Math.Max(10, Settings.DewSmartStaleSec) * 1000L)
        {
            pid.Hold(); _smartLastEval[i] = 0;
            _smartState[i] = L.T("No fresh hub data - hub Auto", "无最新集线器数据 - 回到集线器自动");
            if (mode == DewSmartMode.Active && _smartHubManual[i]) SmartToAuto(h, "no fresh hub data");
            return;
        }
        // settings -> controller
        pid.Kp = Settings.DewSmartKp; pid.TiSec = Settings.DewSmartTiSec; pid.TdSec = Settings.DewSmartTdSec;
        {
            double tg = Num.Clamp(Settings.DewSmartTarget[i], 0, 15), cl = Num.Clamp(Settings.DewSmartCeilAboveAmbC[i], 0, 40);
            if (Settings.DewSmartRef[i] == 1)     // measured above the air temperature
            {
                tg = Math.Max(tg, 0.1);
                pid.TargetC = 0; pid.AmbFloorC = cl > 0 ? Math.Min(tg, Math.Max(0.1, cl - 1.5)) : tg;   // stays under the ceiling
            }
            else { pid.TargetC = tg > 0 ? tg + AimBiasC : tg; pid.AmbFloorC = 0; }   // aim 0.1 F above the setting so the gauge reads SAFE
        }
        pid.MaxPct = Num.Clamp(Settings.DewSmartMaxPct[i], 0, 100);
        bool frozen = IsProfileFrozen(i);                                  // frozen profile: no learning, no automatic reset
        pid.LearnRate = frozen ? 0.0 : 0.10; pid.AutoReset = !frozen;
        pid.BoostBelowC = Num.Clamp(Settings.DewWarnMarginC, 0.1, 5.0);
        if (!_smartLoaded[i]) { pid.Baseline = Num.Clamp(Settings.DewSmartBaseline[i], 0, 100); pid.Reset(); _smartLoaded[i] = true; }

        bool ok = s.AhtPresent && s.DsPresent && Finite(s.LensTempC) && Finite(s.DewPointC);
        if (!ok)
        {
            pid.Hold(); _smartLastEval[i] = 0;
            _smartState[i] = L.T("Sensors missing - hub Auto", "传感器缺失 - 回到集线器自动");
            if (mode == DewSmartMode.Active && _smartHubManual[i]) SmartToAuto(h, "temperature sensors missing");
            return;
        }

        // lens ceiling: independent of the PID and checked every second. Over ambient + limit -> heater 0 % until it cools ~1 C.
        // Two limits, either one cuts the heater: lens above ambient + N, or lens above an absolute temperature.
        double ceil = Num.Clamp(Settings.DewSmartCeilAboveAmbC[i], 0, 40), over = s.LensTempC - s.AmbientTempC;
        double abs = Num.Clamp(Settings.DewSmartCeilAbsC[i], 0, 80), lens = s.LensTempC;
        bool tripOver = ceil > 0 && Finite(over) && over >= ceil, tripAbs = abs > 0 && lens >= abs;
        bool clearOver = !(ceil > 0 && Finite(over)) || over <= ceil - 1.0, clearAbs = !(abs > 0) || lens <= abs - 1.0;
        if (!_smartCeilLatched[i] && (tripOver || tripAbs))
        {
            _smartCeilLatched[i] = true;
            _log.Warn(tripAbs ? $"DewSmart heater {h}: lens is {lens:0.0} C (absolute limit {abs:0.0} C) - heater cut to 0 % until it cools"
                              : $"DewSmart heater {h}: lens is {over:0.0} C above the air (limit {ceil:0.0} C) - heater cut to 0 % until it cools");
        }
        else if (_smartCeilLatched[i] && clearOver && clearAbs) { _smartCeilLatched[i] = false; pid.Hold(); _smartLastEval[i] = 0; _log.Info($"DewSmart heater {h}: lens back under the limit - resuming"); }
        if (_smartCeilLatched[i])
        {
            pid.Hold(); _smartLastEval[i] = 0;
            _smartState[i] = L.T("Lens over its temperature limit - heater off", "镜头温度超限 - 加热带已关闭");
            if (mode == DewSmartMode.Active) ApplySmart(h, 0, s);
            return;
        }

        long now = Clock.Ms;
        long interval = Math.Max(5, Settings.DewSmartIntervalSec) * 1000L;
        double speed = Bench.Speed;                                        // bench simulation: simulated seconds per real second
        long realInterval = speed > 1 ? Math.Max(1000L, (long)(interval / speed)) : interval;

        // self-heal: we think the hub is in Manual but it reports otherwise (hub reset, or someone changed it)
        if (mode == DewSmartMode.Active && _smartHubManual[i] && s.DewModeFlag[i] != 1 && now - _smartModeTick[i] > 10000)
        {
            _smartModeTick[i] = now; _smartLastSent[i] = -1; _smartHubManual[i] = false;
        }

        if (_smartLastEval[i] != 0 && now - _smartLastEval[i] < realInterval) return;
        double dt = _smartLastEval[i] == 0 ? interval / 1000.0 : Num.Clamp((now - _smartLastEval[i]) / 1000.0 * speed, interval / 2000.0, interval * 2 / 1000.0);
        _smartLastEval[i] = now;

        double u = pid.Update(s.LensTempC - s.DewPointC, mode == DewSmartMode.Active, dt, s.AmbientTempC - s.DewPointC);
        _log.Debug($"DewSmart heater {h} eval: lens {s.LensTempC:0.00} air {s.AmbientTempC:0.00} rh {s.HumidityPct:0.0} dew {s.DewPointC:0.00} | margin {pid.Margin:0.00} C ({pid.Margin * 1.8:0.0} F) target {pid.EffectiveTarget:0.00} C | out {u:0.0}% P {pid.Pterm:0.0} I {pid.Integral:0.0} base {pid.Baseline:0.0} cap {pid.MaxPct:0}{(pid.Cautious ? " cautious" : "")}{(pid.CannotHold ? " CANNOT-HOLD" : "")}{(pid.Settled ? " settled" : "")}{(Bench.Active ? $" | bench x{Bench.Speed:0.#} sim {Bench.SimSec / 60:0.0} min used {Bench.UsedHeaterPct:0}% | glass {Bench.GlassC - Bench.DewPointC:0.00} C above dew, glass below dew {Bench.GlassBelowDewMin:0.0} min, probe below dew {Bench.ProbeBelowDewMin:0.0} min" : "")}");
        if (mode == DewSmartMode.Active)
        {
            ApplySmart(h, (int)Math.Round(u), s);
            if (pid.Boosting != _smartBoostLogged[i])
            {
                _smartBoostLogged[i] = pid.Boosting;
                _log.Warn(pid.Boosting ? $"DewSmart heater {h}: DEW RISK BOOST - margin {pid.Margin:0.0} C, heater to full power ({pid.Output:0} %)"
                                       : $"DewSmart heater {h}: boost ended - margin back to {pid.Margin:0.0} C, normal control resumes");
            }
            _smartState[i] = pid.Boosting ? L.T("Active - DEW RISK BOOST (full power)", "运行中 - 露点风险加热（全功率）")
                           : pid.CannotHold ? L.T("Active - at power cap, cannot reach target", "运行中 - 已达功率上限，无法达到目标")
                           : pid.Mismatch ? L.T("Active - MISMATCH (reset learning?)", "运行中 - 不匹配（重置学习？）")
                           : pid.AutoResets > 0 && pid.Cautious ? L.T("Active - learned power no longer fits - relearning", "运行中 - 已学习的功率不再适用 - 正在重新学习")
                           : pid.FloorActive ? L.T("Active - holding lens above air", "运行中 - 保持镜头高于气温")
                           : pid.Cautious ? L.T("Active (cautious start)", "运行中（谨慎启动）")
                           : pid.Settled ? L.T("Active - holding", "运行中 - 稳定") : L.T("Active", "运行中");
            // Learned power is only a PROPOSAL until the user confirms it (see LearnPromptDue / CommitLearned).
            if (Math.Abs(pid.Baseline - Settings.DewSmartBaseline[i]) >= 0.5
                && !(Math.Abs(pid.Baseline - _discardRef[i]) < 0.5))        // a value the user already declined is not offered again
            {
                double np = Math.Round(pid.Baseline, 1);
                if (Math.Abs(np - Settings.DewSmartPending[i]) >= 0.5 || Settings.DewSmartPending[i] < 0)
                {
                    Settings.DewSmartPending[i] = np;
                    if (Math.Abs(np - _learnAskedVal[i]) >= 0.5 || double.IsNaN(_learnAskedVal[i])) _learnAsked[i] = false;
                    try { _store.Save(); } catch { }
                }
            }
            if (pid.JustAutoReset)
            {
                _log.Warn($"DewSmart heater {h}: learned power no longer fits - relearning (cautious start); the saved value is kept until you confirm replacing it on exit");
            }
            if (pid.CannotHold && !_smartCannotHoldLogged[i]) { _smartCannotHoldLogged[i] = true; _log.Warn($"DewSmart heater {h}: heater at its {Settings.DewSmartMaxPct[i]}% cap for {pid.CannotHoldMinutes:0} min and the margin is still below target - strap too weak for the conditions?"); }
            else if (!pid.CannotHold) _smartCannotHoldLogged[i] = false;
            if (pid.Mismatch && !_smartMismatchLogged[i]) { _smartMismatchLogged[i] = true; _log.Warn($"DewSmart heater {h}: integral stuck at {pid.Integral:0.0}% - learned baseline no longer fits (setup changed?)"); }
            else if (!pid.Mismatch) _smartMismatchLogged[i] = false;
        }
        else _smartState[i] = L.T("Monitor only", "仅监视");
    }

    private void ApplySmart(int heater, int pct, HubStatus s)
    {
        int i = heater - 1;
        var c = _conn; if (c == null) return;
        try
        {
            if (!_smartHubManual[i])
            {
                c.Send(HubProtocol.SetDewMode(heater, DewMode.Manual));
                if (s.DewEnabled[i] <= 0) c.Send(HubProtocol.SetDewEnable(heater, true));
                _smartHubManual[i] = true; _smartLastSent[i] = -1; _smartModeTick[i] = Clock.Ms;
                _log.Info($"DewSmart heater {heater}: taking over in hub Manual mode");
            }
            if (pct != _smartLastSent[i])
            {
                c.Send(HubProtocol.SetDewManual(heater, pct));
                _smartLastSent[i] = pct;
                _log.Debug($"DewSmart heater {heater}: {pct}%");
            }
        }
        catch (Exception ex) { _log.Warn($"DewSmart heater {heater}: {ex.Message}"); _smartHubManual[i] = false; }
    }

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
                bool smartActive = Settings.DewSmartMode[i] == (int)DewSmartMode.Active;
                if (smartActive && _smartHubManual[i]) { _fallback[i] = false; continue; }   // DewSmart is driving the heater. When it has handed it back (sensors missing) the fallback below takes over
                if (GetDewMode(h) != DewMode.Auto) { _fallback[i] = false; continue; }
                bool ok = smartActive ? s.AhtPresent && s.DsPresent : c.Latest is HubStatus rawSt && rawSt.AhtPresent && rawSt.DsPresent;   // firmware Auto needs the real probes even while a bench simulation feeds the readings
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
                    else if (ok && !smartActive && s.DewModeFlag[i] != 0 && now - Interlocked.Read(ref _modeCmdTick[i]) > 4000)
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
