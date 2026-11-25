using System.Windows.Forms;
using GeminiHub.Core;

namespace ASCOM.GeminiHubAdv3
{
    /// <summary>Gemini Hub Control: the live dashboard as a normal Windows application (no ASCOM, no NINA needed).</summary>
    internal static class Program
    {
        [STAThread]
        private static void Main()
        {
            bool first;
            using (var mutex = new Mutex(true, @"Local\GeminiHubControl" + Edition.DataFolder + ".SingleInstance", out first))
            {
                if (!first)
                {
                    MessageBox.Show(L.T("Gemini Hub Control is already running.", "Gemini Hub Control 已在运行。"), "Gemini Hub Control",
                        MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                DriverHost.Standalone = true;
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
                Application.ThreadException += (s, e) =>
                {
                    try { DriverHost.Log.Warn("UI error: " + e.Exception); } catch { }
                };
                try { Application.Run(new StatusForm(standalone: true)); }
                finally { DriverHost.Shutdown(); }
            }
        }
    }
}
