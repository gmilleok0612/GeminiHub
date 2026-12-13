using System.Drawing;
using System.Windows.Forms;

namespace GeminiHub.TestTool;

/// <summary>Small live plot of the last hour: lens, ambient and dew point (left scale) and heater output (bottom band).</summary>
public sealed class TrendPanel : Control
{
    private readonly List<(DateTime t, double lens, double amb, double dew, double pct)> _d = new();
    private readonly object _lk = new();
    public double WindowMin { get; set; } = 60;

    public TrendPanel() { DoubleBuffered = true; BackColor = Color.White; MinimumSize = new Size(300, 140); }

    public void Add(double lens, double amb, double dew, double pct)
    {
        lock (_lk)
        {
            _d.Add((DateTime.Now, lens, amb, dew, pct));
            var cut = DateTime.Now.AddMinutes(-WindowMin);
            while (_d.Count > 0 && _d[0].t < cut) _d.RemoveAt(0);
        }
        if (IsHandleCreated) BeginInvoke((Action)Invalidate);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; g.Clear(BackColor);
        (DateTime t, double lens, double amb, double dew, double pct)[] d;
        lock (_lk) d = _d.ToArray();
        var r = new Rectangle(42, 8, Width - 52, Height - 44);
        using (var pen = new Pen(Color.Silver)) g.DrawRectangle(pen, r);
        if (d.Length < 2) { g.DrawString("waiting for data", Font, Brushes.Gray, r.X + 8, r.Y + 8); return; }
        double lo = double.MaxValue, hi = double.MinValue;
        foreach (var p in d) foreach (var v in new[] { p.lens, p.amb, p.dew }) if (!double.IsNaN(v)) { lo = Math.Min(lo, v); hi = Math.Max(hi, v); }
        if (lo > hi) { lo = 0; hi = 1; }
        if (hi - lo < 2) { lo -= 1; hi += 1; }
        double pad = (hi - lo) * 0.08; lo -= pad; hi += pad;
        var t0 = DateTime.Now.AddMinutes(-WindowMin); double span = WindowMin * 60;
        float X(DateTime t) => r.X + (float)((t - t0).TotalSeconds / span * r.Width);
        float Y(double v) => r.Bottom - (float)((v - lo) / (hi - lo) * r.Height);
        // heater output as a light band along the bottom
        using (var br = new SolidBrush(Color.FromArgb(70, 230, 120, 20)))
            for (int i = 1; i < d.Length; i++)
            {
                float x1 = X(d[i - 1].t), x2 = X(d[i].t); float h = (float)(d[i].pct / 100.0 * r.Height * 0.35);
                if (x2 > x1) g.FillRectangle(br, x1, r.Bottom - h, x2 - x1, h);
            }
        void Line(Func<(DateTime t, double lens, double amb, double dew, double pct), double> f, Color c)
        {
            using var pen = new Pen(c, 1.6f); PointF? last = null;
            foreach (var p in d)
            {
                double v = f(p); if (double.IsNaN(v)) { last = null; continue; }
                var pt = new PointF(X(p.t), Y(v)); if (last.HasValue) g.DrawLine(pen, last.Value, pt); last = pt;
            }
        }
        Line(p => p.amb, Color.SteelBlue); Line(p => p.dew, Color.SeaGreen); Line(p => p.lens, Color.Firebrick);
        g.DrawString($"{hi:0.0}", Font, Brushes.DimGray, 2, r.Y - 2);
        g.DrawString($"{lo:0.0}", Font, Brushes.DimGray, 2, r.Bottom - 14);
        float lx = r.X;
        foreach (var (name, c) in new[] { ("lens", Color.Firebrick), ("ambient", Color.SteelBlue), ("dew point", Color.SeaGreen), ("heater % (band)", Color.DarkOrange) })
        {
            using var b = new SolidBrush(c); g.FillRectangle(b, lx, Height - 22, 10, 10);
            g.DrawString(name, Font, Brushes.Black, lx + 14, Height - 25); lx += 14 + g.MeasureString(name, Font).Width + 12;
        }
        g.DrawString($"last {WindowMin:0} min", Font, Brushes.DimGray, r.Right - 70, Height - 25);
    }
}
