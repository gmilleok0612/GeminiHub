using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace GeminiHub.Core;

/// <summary>A DewSmart equipment profile as a small text file the user can keep, copy to another PC or back up.</summary>
public static class DewProfileFile
{
    public const string Extension = ".dewprofile";
    public static void Write(string path, DewProfile p)
    {
        var ic = CultureInfo.InvariantCulture; var sb = new StringBuilder();
        sb.AppendLine("# GeminiHub DewSmart equipment profile");
        sb.AppendLine("Name=" + p.Name.Replace("\r", " ").Replace("\n", " "));
        sb.AppendLine("Target=" + p.Target.ToString("0.0#", ic));
        sb.AppendLine("Ref=" + p.Ref);
        sb.AppendLine("MaxPct=" + p.MaxPct);
        sb.AppendLine("CeilAboveAmbC=" + p.CeilAboveAmbC.ToString("0.0#", ic));
        sb.AppendLine("CeilAbsC=" + p.CeilAbsC.ToString("0.0#", ic));
        sb.AppendLine("Baseline=" + p.Baseline.ToString("0.0", ic));
        sb.AppendLine("Frozen=" + (p.Frozen ? 1 : 0));
        File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
    }

    /// <summary>Reads a profile file; null if it is not one.</summary>
    public static DewProfile? Read(string path)
    {
        try
        {
            var kv = new System.Collections.Generic.Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var raw in File.ReadAllLines(path))
            {
                var l = raw.Trim(); if (l.Length == 0 || l[0] == '#') continue;
                int i = l.IndexOf('='); if (i > 0) kv[l.Substring(0, i).Trim()] = l.Substring(i + 1).Trim();
            }
            if (!kv.TryGetValue("Name", out var name) || name.Length == 0) name = Path.GetFileNameWithoutExtension(path);
            double D(string k, double d) => kv.TryGetValue(k, out var v) && double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) && !double.IsNaN(n) && !double.IsInfinity(n) ? n : d;
            if (!kv.ContainsKey("Target") && !kv.ContainsKey("Baseline")) return null;
            return new DewProfile
            {
                Name = name.Replace("|", " ").Trim(), Target = Math.Max(0, Math.Min(15, D("Target", 2.5))), Ref = D("Ref", 0) >= 1 ? 1 : 0,
                MaxPct = (int)Math.Max(0, Math.Min(100, D("MaxPct", 80))), CeilAboveAmbC = Math.Max(0, Math.Min(40, D("CeilAboveAmbC", 5.5))),
                CeilAbsC = Math.Max(0, Math.Min(80, D("CeilAbsC", 0))), Baseline = Math.Max(0, Math.Min(100, D("Baseline", 0))), Frozen = D("Frozen", 0) >= 1
            };
        }
        catch { return null; }
    }
}
