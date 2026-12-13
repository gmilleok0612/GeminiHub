using System.Windows.Forms;
using GeminiHub.Core;

namespace ASCOM.GeminiHubAdv3
{
    /// <summary>
    /// Gemini Hub Control: the live dashboard AND the ASCOM driver (Switch + ObservingConditions) in one program.
    /// Started by the user it shows the window; started by COM for NINA it stays in the tray. Either way there is one
    /// process, so the app and any number of ASCOM clients share the hub's COM port.
    /// </summary>
    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            string a = args.Length > 0 ? args[0].TrimStart('-', '/').ToLowerInvariant() : "";
            if (a == "regserver" || a == "unregserver") return RegisterCommand(a == "regserver", args.Any(x => x.Equals("/q", StringComparison.OrdinalIgnoreCase)));

            bool embedded = a == "embedding" || a == "automation";
            string name = @"Local\GeminiHubControl" + Edition.DataFolder;
            using (var mutex = new Mutex(true, name + ".SingleInstance", out bool first))
            using (var showEvt = new EventWaitHandle(false, EventResetMode.AutoReset, name + ".Show"))
            {
                if (!first)
                {
                    if (!embedded) { try { showEvt.Set(); } catch { } }   // already running: bring its window up
                    return 0;
                }
                DriverHost.Standalone = true;      // one window, owned by this process
                DriverHost.Embedded = embedded;
                TransportFactory.SimulatorUrl = () => SimulatedHub.Shared.Url;
                SimulatedHub.Shared.SpeedSource = () => DriverHost.Hub.Bench.Speed;
                SimulatedHub.Shared.SensorSource = () =>
                {
                    var st = DriverHost.Settings;
                    var b = DriverHost.Hub.Bench;
                    return (st.BenchHumiditySensor, st.BenchLensSensor, b.LensC, b.DewPointC);
                };
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
                Application.ThreadException += (s, e) => { try { DriverHost.Log.Warn("UI error: " + e.Exception); } catch { } };

                // Without the ASCOM Platform the app still works as a plain dashboard; only the COM server is unavailable.
                try { if (!ComServer.Start()) DriverHost.Log.Warn("COM server not started: " + ComServer.StartError); }
                catch (Exception ex) { try { DriverHost.Log.Warn("COM server not started: " + ex.Message); } catch { } }

                var form = new StatusForm(standalone: true);
                _ = form.Handle;                    // so other threads can marshal to the UI thread
                StatusWindow.ClientConnectedHook = () => Post(form, () => form.ShowForClient());
                StatusWindow.LastClientDisconnectedHook = () => Post(form, () => form.HideAfterClients());
                var wait = ThreadPool.RegisterWaitForSingleObject(showEvt, (st, to) => Post(form, () => form.ShowFromUser()), null, -1, false);
                var idle = ComServer.StartIdleWatch(() => Post(form, () => form.CloseForIdle()));
                try
                {
                    if (embedded)
                    {
                        form.StartHidden();
                        form.FormClosed += (s, e) => Application.ExitThread();
                        Application.Run(new ApplicationContext());
                    }
                    else Application.Run(form);
                }
                finally
                {
                    idle.Dispose(); wait.Unregister(null);
                    try { ComServer.Stop(); } catch { }
                    DriverHost.Shutdown();
                }
            }
            return 0;
        }

        private static void Post(Form f, Action a)
        {
            try { if (f.IsHandleCreated && !f.IsDisposed) f.BeginInvoke(a); } catch { }
        }

        private static int RegisterCommand(bool register, bool quiet)
        {
            try
            {
                if (register) ComServer.Register(); else ComServer.Unregister();
                return 0;
            }
            catch (Exception ex)
            {
                if (!quiet) MessageBox.Show(ex.Message, "Gemini Hub Control", MessageBoxButtons.OK, MessageBoxIcon.Error);
                try { File.AppendAllText(Path.Combine(Path.GetTempPath(), "GeminiHubControl-register.log"), DateTime.Now + " " + ex + Environment.NewLine); } catch { }
                return 1;
            }
        }
    }
}
