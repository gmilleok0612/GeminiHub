using System.Collections;
using System.Reflection;
using System.Runtime.InteropServices;
using GeminiHub.Core;

namespace ASCOM.GeminiHubAdv3
{
    /// <summary>Shared behaviour of both COM objects: connect/disconnect, error translation, Setup, registration.</summary>
    [ComVisible(false)]
    public abstract class HubComBase
    {
        private bool _connected;
        private readonly object _lk = new object();

        protected abstract string DeviceTypeName { get; }

        protected HubComBase() { ComLifetime.ObjectCreated(); }

        // A client that releases the object without Connected = false must not keep the COM port open.
        ~HubComBase()
        {
            try { if (_connected) { _connected = false; DriverHost.Disconnect(); } } catch { }
            ComLifetime.ObjectReleased();
        }

        public string DriverVersion => "3.0.30";
        public string DriverInfo => L.T("Gemini Power & Data Hubs Advanced 3 native ASCOM driver " + DriverVersion +
                                    " (shares the COM port with the Gemini Hub Control app)",
                                    "Gemini Power & Data Hubs Advanced 3 原生 ASCOM 驱动 " + DriverVersion + "（连接时打开 COM 端口，断开时关闭）");
        public ArrayList SupportedActions => new ArrayList();

        public string Action(string actionName, string actionParameters) => throw new ActionNotImplementedException(actionName);
        public void CommandBlind(string command, bool raw = false) => throw new MethodNotImplementedException("CommandBlind");
        public bool CommandBool(string command, bool raw = false) => throw new MethodNotImplementedException("CommandBool");
        public string CommandString(string command, bool raw = false) => throw new MethodNotImplementedException("CommandString");

        public bool Connected
        {
            get { lock (_lk) return _connected && DriverHost.Hub.LinkUp; }
            set
            {
                lock (_lk)
                {
                    if (value == _connected) return;
                    if (value)
                    {
                        Guard(() => { DriverHost.Connect(); return 0; });
                        _connected = true;
                    }
                    else
                    {
                        _connected = false;
                        Guard(() => { DriverHost.Disconnect(); return 0; });
                    }
                }
            }
        }

        public void SetupDialog()
        {
            // Own STA thread: the caller (NINA, Chooser, a script host) may be on any apartment and must not be blocked by our message loop issues.
            Exception? err = null;
            var t = new Thread(() =>
            {
                try { SetupForm.ShowSetup(); }
                catch (Exception ex) { err = ex; }
            });
            t.SetApartmentState(ApartmentState.STA);
            t.Start(); t.Join();
            if (err != null) throw new DriverException(L.T("Setup window failed: ", "设置窗口出错：") + err.Message, err);
        }

        public void Dispose()
        {
            try { if (_connected) Connected = false; } catch { }
        }

        // ---------------------------------------------------------------- helpers

        /// <summary>Latest status, or NotConnectedException when this client is not connected / the link is down.</summary>
        protected HubStatus Require()
        {
            if (!_connected) throw new NotConnectedException(DeviceTypeName + L.T(" is not connected", " 未连接"));
            return DriverHost.Hub.Status ?? throw new NotConnectedException(L.T("The hub link is down (reconnecting)", "集线器连接已断开（正在重连）"));
        }

        /// <summary>Translate the core's neutral exceptions to ASCOM ones; everything else is a DriverException.</summary>
        protected static T Guard<T>(Func<T> f)
        {
            try { return f(); }
            catch (HubNotConnectedException ex) { throw new NotConnectedException(ex.Message, ex); }
            catch (HubException ex) { throw new DriverException(ex.Message, ex); }
            catch (ASCOM.DriverException) { throw; }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is TimeoutException || ex is InvalidOperationException)
            { throw new DriverException(ex.Message, ex); }
        }

        protected static void Guard(Action a) => Guard<int>(() => { a(); return 0; });

        // ---------------------------------------------------------------- ASCOM Profile registration

        /// <summary>Called from each class's [ComRegisterFunction]; late-bound so no ASCOM.Utilities reference is needed.</summary>
        protected static void RegisterProfile(string deviceType, string progId, string description)
        {
            var t = Type.GetTypeFromProgID("ASCOM.Utilities.Profile");
            if (t == null) throw new InvalidOperationException(L.T("ASCOM Platform is not installed (ASCOM.Utilities.Profile not found).", "未安装 ASCOM 平台（找不到 ASCOM.Utilities.Profile）。"));
            object p = Activator.CreateInstance(t)!;
            try
            {
                t.InvokeMember("DeviceType", BindingFlags.SetProperty, null, p, new object[] { deviceType });
                t.InvokeMember("Register", BindingFlags.InvokeMethod, null, p, new object[] { progId, description });
            }
            finally { ReleaseProfile(p); }
        }

        // ASCOM.Utilities.Profile is a managed class exposed to COM, so Activator may hand back a plain .NET object.
        private static void ReleaseProfile(object p)
        {
            try { (p as IDisposable)?.Dispose(); } catch { }
            try { if (Marshal.IsComObject(p)) Marshal.ReleaseComObject(p); } catch { }
        }

        protected static void UnregisterProfile(string deviceType, string progId)
        {
            var t = Type.GetTypeFromProgID("ASCOM.Utilities.Profile");
            if (t == null) return;
            object p = Activator.CreateInstance(t)!;
            try
            {
                t.InvokeMember("DeviceType", BindingFlags.SetProperty, null, p, new object[] { deviceType });
                t.InvokeMember("Unregister", BindingFlags.InvokeMethod, null, p, new object[] { progId });
            }
            finally { ReleaseProfile(p); }
        }
    }
}
