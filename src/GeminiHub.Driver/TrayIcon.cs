using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using GeminiHub.Core;

namespace ASCOM.GeminiHubAdv3
{
    /// <summary>Notification-area icon: brings the live window back without reconnecting anything.</summary>
    internal static class TrayIcon
    {
        /// <summary>A small starburst (same idea as the app icon), drawn at run time so the driver DLL needs no resource.</summary>
        public static Icon MakeIcon()
        {
            // The real product icon, embedded in the assembly (same file the app uses), at the size the tray wants.
            try
            {
                using (var st = typeof(TrayIcon).Assembly.GetManifestResourceStream("GeminiHub.ico"))
                    if (st != null) return new Icon(st, SystemInformation.SmallIconSize);
            }
            catch { }
            return Drawn();
        }

        private static Icon Drawn()
        {
            using (var bmp = new Bitmap(32, 32))
            {
                using (var g = Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    using (var b = new SolidBrush(Color.FromArgb(0x16, 0x1A, 0x20))) g.FillEllipse(b, 1, 1, 30, 30);
                    using (var pen = new Pen(Color.FromArgb(0xF0, 0xB4, 0x4A), 2.4f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                        for (int i = 0; i < 8; i++)
                        {
                            double a = i * Math.PI / 4;
                            g.DrawLine(pen, 16 + (float)Math.Cos(a) * 5, 16 + (float)Math.Sin(a) * 5, 16 + (float)Math.Cos(a) * 12, 16 + (float)Math.Sin(a) * 12);
                        }
                    using (var b = new SolidBrush(Color.FromArgb(0x2D, 0xC8, 0xB8))) g.FillEllipse(b, 11, 11, 10, 10);
                }
                return Icon.FromHandle(bmp.GetHicon());
            }
        }

        public static NotifyIcon Create(Icon icon, Action show, Action settings, Action? exit, Action refresh)
        {
            var ni = new NotifyIcon { Icon = icon, Text = L.T("Gemini Hub Adv 3", "Gemini Hub Adv 3"), Visible = false };
            var m = new ContextMenuStrip();
            var showI = new ToolStripMenuItem(L.T("Show status window", "显示状态窗口"));
            showI.Font = new Font(showI.Font, FontStyle.Bold);
            showI.Click += (s, e) => show();
            var setI = new ToolStripMenuItem(L.T("Settings...", "设置..."));
            setI.Click += (s, e) => settings();
            var fI = new ToolStripMenuItem(L.T("Temperatures in °F", "温度显示为 °F"));
            fI.Click += (s, e) => { DriverHost.Settings.Fahrenheit = !DriverHost.Settings.Fahrenheit; DriverHost.Store.Save(); refresh(); };
            m.Opening += (s, e) => fI.Checked = DriverHost.Settings.Fahrenheit;
            m.Items.AddRange(new ToolStripItem[] { showI, setI, fI });
            if (exit != null)
            {
                var x = new ToolStripMenuItem(L.T("Exit", "退出"));
                x.Click += (s, e) => exit();
                m.Items.Add(new ToolStripSeparator()); m.Items.Add(x);
            }
            ni.ContextMenuStrip = m;
            ni.DoubleClick += (s, e) => show();
            return ni;
        }
    }
}
