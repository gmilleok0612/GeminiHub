using System.Windows.Forms;

namespace GeminiHub.TestTool;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        bool first;
        using (var mutex = new Mutex(true, @"Local\GeminiHubTestLogger.SingleInstance", out first))
        {
            if (!first)
            {
                MessageBox.Show("Gemini Hub Test Logger is already running.", "Gemini Hub Test Logger", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm());
        }
    }
}
