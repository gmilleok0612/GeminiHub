namespace GeminiHub.Core;

/// <summary>Minimal logging seam so the core has no package dependencies (it loads inside NINA).</summary>
public interface IHubLog
{
    void Debug(string message);
    void Info(string message);
    void Warn(string message);
}

public sealed class NullHubLog : IHubLog
{
    public static readonly NullHubLog Instance = new();
    public void Debug(string message) { }
    public void Info(string message) { }
    public void Warn(string message) { }
}

/// <summary>Appends to a text file; never throws.</summary>
public sealed class FileHubLog : IHubLog
{
    private readonly string _dir; private readonly string _prefix; private readonly object _lk = new();
    /// <summary>Also write Debug lines (every TX/RX frame). Can be changed at any time.</summary>
    public volatile bool IncludeDebug;
    private readonly string _file;
    /// <summary>One log file per program start (driver-yyyyMMdd-HHmmss.log), so every run is its own file. Logs older than 30 days are removed.</summary>
    public FileHubLog(string dir, string prefix = "driver", bool includeDebug = false)
    {
        _dir = dir; _prefix = prefix; IncludeDebug = includeDebug;
        _file = Path.Combine(dir, $"{prefix}-{DateTime.Now:yyyyMMdd-HHmmss}.log");
        try
        {
            if (Directory.Exists(dir))
                foreach (var f in Directory.GetFiles(dir, prefix + "-*.log"))
                    if (File.GetLastWriteTime(f) < DateTime.Now.AddDays(-30)) File.Delete(f);
        }
        catch { }
    }
    public void Debug(string m) { if (IncludeDebug) Write("DEBUG", m); }
    public void Info(string m) => Write("INFO ", m);
    public void Warn(string m) => Write("WARN ", m);
    private void Write(string level, string m)
    {
        try
        {
            lock (_lk)
            {
                Directory.CreateDirectory(_dir);
                File.AppendAllText(_file,
                    $"{DateTime.Now:HH:mm:ss.fff} {level} {m}{Environment.NewLine}");
            }
        }
        catch { }
    }
}
