using System.Collections;
using System.Runtime.InteropServices;
using ASCOM.DeviceInterface;
using GeminiHub.Core;

namespace ASCOM.GeminiHubAdv3
{
    [Guid(Edition.SwitchGuid)]
    [ProgId(Switch.ProgIdValue)]
    [ClassInterface(ClassInterfaceType.None)]
    [ComVisible(true)]
    public class Switch : HubComBase, ISwitchV2
    {
        public const string ProgIdValue = Edition.SwitchProgId;
        protected override string DeviceTypeName => "Switch";

        private static Def[] Defs => SwitchTable.Defs;

        public Switch() { DriverHost.Log.Info("Switch object created"); }

        public string Name => L.T("Gemini Power & Data Hubs Advanced 3 (Switch)", "Gemini Power & Data Hubs Advanced 3（开关）");
        public string Description => L.T("Gemini Power & Data Hubs Advanced 3 - USB/DC outputs, dew heaters, power readings", "Gemini Power & Data Hubs Advanced 3 - USB/DC 输出、防露加热带、电源读数");
        public short InterfaceVersion => 2;
        public short MaxSwitch => (short)Defs.Length;

        private static Def D(short id) =>
            id >= 0 && id < Defs.Length ? Defs[id] : throw new InvalidValueException("id", id.ToString(), "0 to " + (Defs.Length - 1));

        // Temperature switches (ids 18, 19) follow the degC/degF choice in Setup / the status window.
        // Switch values are unit-free in ASCOM, so reporting degF here is allowed; ObservingConditions stays degC.
        private static bool Fh => DriverHost.Settings.Fahrenheit;
        private static bool IsTemp(Def d) => d.Kind == K.Lens || d.Kind == K.Margin;
        private static string Unit(Def d, string text) => IsTemp(d) && Fh ? text.Replace("(C)", "(F)").Replace("degrees C", "degrees F").Replace("摄氏度", "华氏度") : text;

        public string GetSwitchName(short id)
        {
            var d = D(id);
            return SwitchTable.Custom(DriverHost.Settings.Names, id) ?? Unit(d, SwitchTable.SwitchName(DriverHost.Settings.Names, id));
        }

        public void SetSwitchName(short id, string name)
        {
            D(id);
            if (string.IsNullOrWhiteSpace(name)) DriverHost.Settings.Names.Remove(id);
            else DriverHost.Settings.Names[id] = name.Trim();
            DriverHost.Store.Save();
        }

        private static double Conv(Def d, double c) => IsTemp(d) && Fh ? (d.Kind == K.Lens ? c * 1.8 + 32 : c * 1.8) : c;

        public string GetSwitchDescription(short id) { var d = D(id); return Unit(d, d.Desc); }
        public bool CanWrite(short id) => D(id).Write;
        public double MinSwitchValue(short id) { var d = D(id); return Conv(d, d.Min); }
        public double MaxSwitchValue(short id) { var d = D(id); return Conv(d, d.Max); }
        public double SwitchStep(short id) => D(id).Step;

        public double GetSwitchValue(short id)
        {
            var d = D(id);
            var s = Require();
            var hub = DriverHost.Hub;
            double v;
            switch (d.Kind)
            {
                case K.Usb: v = s.Usb[d.Ch - 6] ? 1 : 0; break;
                case K.Dc1: v = 1; break;
                case K.Dc: v = s.Dc[d.Ch - 2] ? 1 : 0; break;
                // The hub reports no real power in Auto (only an enabled flag), so both modes show the stored Manual percent.
                case K.Dew: v = s.DewManualPercent[d.Ch - 1]; break;
                case K.DewMode: v = hub.GetDewMode(d.Ch) == DewMode.Auto ? 1 : 0; break;
                case K.DewSwitch: v = hub.DewSwitchOn(d.Ch, s) ? 1 : 0; break;
                case K.Volts: v = s.Volts; break;
                case K.Amps: v = s.Amps; break;
                case K.Watts: v = s.Watts; break;
                case K.Lens: v = Conv(d, s.LensTempC); break;
                case K.Margin: v = Conv(d, s.LensTempC - s.DewPointC); break;
                default: v = 0; break;
            }
            if (double.IsNaN(v))
            {
                // A missing temperature probe must never stop the driver working: NINA reads every switch while connecting
                // and treats an error as a failed connection. Report the bottom of the range instead of throwing.
                if (IsTemp(d)) return Conv(d, d.Min);
                throw new ValueNotSetException(d.Name + L.T(": sensor not attached", "：传感器未连接"));
            }
            // Round to the switch's own step so floating-point noise (10.728000000000002) never reaches the client.
            if (d.Kind == K.Volts || d.Kind == K.Amps) return Math.Round(v, 2);
            if (d.Kind == K.Watts || d.Kind == K.Lens || d.Kind == K.Margin) return Math.Round(v, 1);
            return v;
        }

        public bool GetSwitch(short id)
        {
            var d = D(id);
            return GetSwitchValue(id) > d.Min + (d.Max - d.Min) / 2;
        }

        public void SetSwitch(short id, bool state)
        {
            var d = D(id);
            if (!d.Write) throw new MethodNotImplementedException("SetSwitch");
            SetSwitchValue(id, state ? d.Max : d.Min);
        }

        public void SetSwitchValue(short id, double value)
        {
            var d = D(id);
            if (!d.Write) throw new MethodNotImplementedException("SetSwitchValue");
            if (double.IsNaN(value) || value < d.Min || value > d.Max)
                throw new InvalidValueException("SetSwitchValue", value.ToString("R"), d.Min + " to " + d.Max);
            Require();
            var hub = DriverHost.Hub;
            Guard(() =>
            {
                switch (d.Kind)
                {
                    case K.Usb:
                    case K.Dc: hub.SetChannel(d.Ch, value >= 0.5); break;
                    case K.Dew:
                        if (hub.GetDewMode(d.Ch) == DewMode.Auto)
                            throw new InvalidOperationException(d.Name + L.T(": heater is in Auto. Turn DEW" + (d.Ch + 5) + " Auto OFF first, then set the power.", "：加热带处于自动模式。请先关闭 DEW" + (d.Ch + 5) + " 自动，再设置功率。"));
                        if (hub.GetDewMode(d.Ch) == DewMode.Switch) hub.SetDewMode(d.Ch, DewMode.Manual);   // a power setting means heater use again
                        hub.SetDewValue(d.Ch, value); break;
                    case K.DewSwitch: hub.SetDewSwitch(d.Ch, value >= 0.5); break;
                    case K.DewMode:
                        if (value < 0.5) { if (hub.GetDewMode(d.Ch) != DewMode.Switch) hub.SetDewMode(d.Ch, DewMode.Manual); }   // already not Auto: leave a Switch port alone
                        else
                        {
                            hub.SetDewMode(d.Ch, DewMode.Auto);
                            hub.SetDewValue(d.Ch, 1);   // make sure the Auto heater is enabled (Auto does nothing while disabled)
                        }
                        DriverHost.Store.Save(); break;
                }
            });
        }

        [ComRegisterFunction]
        public static void RegisterFunction(Type t)
        {
            if (t != typeof(Switch)) return;
            RegisterProfile("Switch", ProgIdValue, Edition.Chinese ? "Gemini Power & Data Hubs Advanced 3（中文原生驱动）" : "Gemini Power & Data Hubs Advanced 3 (native driver)");
        }

        [ComUnregisterFunction]
        public static void UnregisterFunction(Type t)
        {
            if (t != typeof(Switch)) return;
            UnregisterProfile("Switch", ProgIdValue);
        }
    }
}
