using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;
using GeminiHub.Core;

namespace ASCOM.GeminiHubAdv3
{
    /// <summary>
    /// Makes Gemini Hub Control an out-of-process COM server for the two ASCOM drivers (Switch, ObservingConditions).
    /// NINA, SGP, scripts and the app itself then all talk to ONE process that owns the COM port.
    /// </summary>
    internal static class ComServer
    {
        private const int CLSCTX_LOCAL_SERVER = 4;
        private const int REGCLS_MULTIPLEUSE = 1;
        private const int REGCLS_SUSPENDED = 4;

        [DllImport("ole32.dll")] private static extern int CoRegisterClassObject(ref Guid rclsid, [MarshalAs(UnmanagedType.Interface)] object pUnk, int dwClsContext, int flags, out int lpdwRegister);
        [DllImport("ole32.dll")] private static extern int CoRevokeClassObject(int dwRegister);
        [DllImport("ole32.dll")] private static extern int CoResumeClassObjects();

        private static readonly List<int> Cookies = new List<int>();
        private static Thread? _thread;
        private static readonly ManualResetEventSlim Registered = new ManualResetEventSlim(false);
        private static readonly ManualResetEventSlim StopEvt = new ManualResetEventSlim(false);
        public static string? StartError;

        private sealed class Entry
        {
            public Type Type = null!; public string Guid = ""; public string ProgId = ""; public string Desc = ""; public string DeviceType = "";
            public Action Reg = null!; public Action Unreg = null!;
        }

        private static Entry[] GetEntries() => new[]
        {
            new Entry { Type = typeof(Switch), Guid = Edition.SwitchGuid, ProgId = Edition.SwitchProgId, DeviceType = "Switch",
                Desc = "Gemini Power & Data Hubs Advanced 3 (Switch)",
                Reg = () => Switch.RegisterFunction(typeof(Switch)), Unreg = () => Switch.UnregisterFunction(typeof(Switch)) },
            new Entry { Type = typeof(ObservingConditions), Guid = Edition.ConditionsGuid, ProgId = Edition.ConditionsProgId, DeviceType = "ObservingConditions",
                Desc = "Gemini Power & Data Hubs Advanced 3 (Conditions)",
                Reg = () => ObservingConditions.RegisterFunction(typeof(ObservingConditions)), Unreg = () => ObservingConditions.UnregisterFunction(typeof(ObservingConditions)) },
        };

        // ---------------------------------------------------------------- class factory

        [ComImport, Guid("00000001-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IClassFactory
        {
            [PreserveSig] int CreateInstance(IntPtr pUnkOuter, ref Guid riid, out IntPtr ppvObject);
            [PreserveSig] int LockServer([MarshalAs(UnmanagedType.Bool)] bool fLock);
        }

        [ClassInterface(ClassInterfaceType.None)]
        private sealed class Factory : IClassFactory
        {
            private readonly Type _t;
            public Factory(Type t) { _t = t; }
            public int CreateInstance(IntPtr pUnkOuter, ref Guid riid, out IntPtr ppvObject)
            {
                ppvObject = IntPtr.Zero;
                if (pUnkOuter != IntPtr.Zero) return unchecked((int)0x80040110);   // CLASS_E_NOAGGREGATION
                IntPtr unk = IntPtr.Zero;
                try
                {
                    object o = Activator.CreateInstance(_t)!;
                    unk = Marshal.GetIUnknownForObject(o);
                    return Marshal.QueryInterface(unk, ref riid, out ppvObject);
                }
                catch (Exception ex)
                {
                    try { DriverHost.Log.Warn("COM create " + _t.Name + ": " + ex.Message); } catch { }
                    return unchecked((int)0x80004005);   // E_FAIL
                }
                finally { if (unk != IntPtr.Zero) Marshal.Release(unk); }
            }
            public int LockServer(bool fLock) { ComLifetime.Lock(fLock); return 0; }
        }

        // ---------------------------------------------------------------- start / stop

        /// <summary>Register the class factories on a dedicated MTA thread: ASCOM's Connect may take 25 s and must never block the UI thread.</summary>
        public static bool Start()
        {
            _thread = new Thread(() =>
            {
                try
                {
                    foreach (var e in GetEntries())
                    {
                        Guid g = new Guid(e.Guid);
                        int hr = CoRegisterClassObject(ref g, new Factory(e.Type), CLSCTX_LOCAL_SERVER, REGCLS_MULTIPLEUSE | REGCLS_SUSPENDED, out int cookie);
                        if (hr != 0) throw new COMException("CoRegisterClassObject " + e.DeviceType, hr);
                        Cookies.Add(cookie);
                    }
                    int r = CoResumeClassObjects();
                    if (r != 0) throw new COMException("CoResumeClassObjects", r);
                }
                catch (Exception ex) { StartError = ex.Message; }
                finally { Registered.Set(); }
                StopEvt.Wait();                                  // keep the apartment alive for the lifetime of the process
                foreach (var c in Cookies) { try { CoRevokeClassObject(c); } catch { } }
            });
            _thread.Name = "GeminiHub COM server";
            _thread.IsBackground = true;
            _thread.SetApartmentState(ApartmentState.MTA);
            _thread.Start();
            Registered.Wait(10000);
            return StartError == null;
        }

        public static void Stop() { StopEvt.Set(); }

        /// <summary>COM-started and idle: every ASCOM client has let go. Periodically collects released objects so the count is true.</summary>
        public static System.Threading.Timer StartIdleWatch(Action onIdle)
        {
            int ticks = 0, idleTicks = 0;
            return new System.Threading.Timer(_ =>
            {
                try
                {
                    if (++ticks % 2 == 0) { GC.Collect(); GC.WaitForPendingFinalizers(); }
                    if (DriverHost.Embedded && !ComLifetime.Active) { if (++idleTicks >= 3) onIdle(); } else idleTicks = 0;
                }
                catch { }
            }, null, 5000, 5000);
        }

        // ---------------------------------------------------------------- registration (/regserver, /unregserver)

        public static string ExePath => Application.ExecutablePath;

        public static void Register()
        {
            string exe = "\"" + ExePath + "\"";
            foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
            {
                using var hk = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
                foreach (var e in GetEntries())
                {
                    string clsid = "{" + e.Guid.ToUpperInvariant() + "}";
                    try { hk.DeleteSubKeyTree(@"SOFTWARE\Classes\CLSID\" + clsid, false); } catch { }   // drop the old in-proc registration
                    using (var k = hk.CreateSubKey(@"SOFTWARE\Classes\CLSID\" + clsid))
                    {
                        k!.SetValue("", e.Desc);
                        using (var ls = k.CreateSubKey("LocalServer32")) ls!.SetValue("", exe);
                        using (var pi = k.CreateSubKey("ProgID")) pi!.SetValue("", e.ProgId);
                    }
                    using (var p = hk.CreateSubKey(@"SOFTWARE\Classes\" + e.ProgId))
                    {
                        p!.SetValue("", e.Desc);
                        using (var c = p.CreateSubKey("CLSID")) c!.SetValue("", clsid);
                    }
                }
            }
            foreach (var e in GetEntries()) e.Reg();   // ASCOM Profile (what the Chooser lists)
        }

        public static void Unregister()
        {
            foreach (var e in GetEntries()) { try { e.Unreg(); } catch { } }
            foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
            {
                using var hk = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
                foreach (var e in GetEntries())
                {
                    try { hk.DeleteSubKeyTree(@"SOFTWARE\Classes\CLSID\{" + e.Guid.ToUpperInvariant() + "}", false); } catch { }
                    try { hk.DeleteSubKeyTree(@"SOFTWARE\Classes\" + e.ProgId, false); } catch { }
                }
            }
        }
    }
}
