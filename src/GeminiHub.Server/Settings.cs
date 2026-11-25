using System.Text.Json;
using GeminiHub.Core;

namespace GeminiHub.Server;

public sealed class SettingsStore : ISettingsStore
{
    private readonly object _lk = new();
    public string Dir { get; }
    public string FilePath => Path.Combine(Dir, "settings.json");
    public HubSettings Current { get; private set; } = new();

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public SettingsStore(string? dir = null)
    {
        Dir = dir
              ?? Environment.GetEnvironmentVariable("GEMINIHUB_CONFIG")
              ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "GeminiHubAscom");
        Load();
    }

    public void Load()
    {
        lock (_lk)
        {
            try
            {
                Directory.CreateDirectory(Dir);
                if (File.Exists(FilePath))
                    Current = JsonSerializer.Deserialize<HubSettings>(File.ReadAllText(FilePath)) ?? new HubSettings();
            }
            catch { Current = new HubSettings(); }
            if (Current.DewModes.Length != 2) Current.DewModes = new[] { 0, 0 };
            Save();   // persists generated unique IDs on first run
        }
    }

    public void Save()
    {
        lock (_lk)
        {
            try
            {
                Directory.CreateDirectory(Dir);
                var tmp = FilePath + ".tmp";
                File.WriteAllText(tmp, JsonSerializer.Serialize(Current, Json));
                File.Move(tmp, FilePath, overwrite: true);
            }
            catch { /* read-only config dir: keep running with in-memory settings */ }
        }
    }
}
