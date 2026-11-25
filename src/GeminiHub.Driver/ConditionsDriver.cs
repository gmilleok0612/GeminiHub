using System.Runtime.InteropServices;
using ASCOM.DeviceInterface;
using GeminiHub.Core;

namespace ASCOM.GeminiHubAdv3
{
    [Guid(Edition.ConditionsGuid)]
    [ProgId(ObservingConditions.ProgIdValue)]
    [ClassInterface(ClassInterfaceType.None)]
    [ComVisible(true)]
    public class ObservingConditions : HubComBase, IObservingConditions
    {
        public const string ProgIdValue = Edition.ConditionsProgId;
        protected override string DeviceTypeName => "ObservingConditions";

        public ObservingConditions() { DriverHost.Log.Info("ObservingConditions object created"); }

        public string Name => L.T("Gemini Power & Data Hubs Advanced 3 (Conditions)", "Gemini Power & Data Hubs Advanced 3（环境）");
        public string Description => L.T("Ambient temperature, humidity and dew point from the hub's AHT20 sensor", "来自集线器 AHT20 传感器的环境温度、湿度和露点");
        public short InterfaceVersion => 1;

        private double Sensor(Func<HubStatus, double> f, string what)
        {
            var s = Require();
            if (!s.AhtPresent) throw new ValueNotSetException(what + L.T(": AHT20 sensor not attached", "：未连接 AHT20 传感器"));
            var v = f(s);
            if (double.IsNaN(v)) throw new ValueNotSetException(what + L.T(": no valid reading", "：无有效读数"));
            return v;
        }

        public double Temperature => Sensor(s => s.AmbientTempC, "Temperature");
        public double Humidity => Sensor(s => s.HumidityPct, "Humidity");
        public double DewPoint => Sensor(s => s.DewPointC, "DewPoint");

        // The hub reports instantaneous values; averaging is not offered.
        public double AveragePeriod
        {
            get => 0;
            set { if (value != 0) throw new InvalidValueException("AveragePeriod", value.ToString("R"), L.T("0 only (instantaneous)", "仅限 0（瞬时值）")); }
        }

        public double CloudCover => throw new PropertyNotImplementedException("CloudCover", false);
        public double Pressure => throw new PropertyNotImplementedException("Pressure", false);
        public double RainRate => throw new PropertyNotImplementedException("RainRate", false);
        public double SkyBrightness => throw new PropertyNotImplementedException("SkyBrightness", false);
        public double SkyQuality => throw new PropertyNotImplementedException("SkyQuality", false);
        public double SkyTemperature => throw new PropertyNotImplementedException("SkyTemperature", false);
        public double StarFWHM => throw new PropertyNotImplementedException("StarFWHM", false);
        public double WindDirection => throw new PropertyNotImplementedException("WindDirection", false);
        public double WindGust => throw new PropertyNotImplementedException("WindGust", false);
        public double WindSpeed => throw new PropertyNotImplementedException("WindSpeed", false);

        private static string Norm(string n) => (n ?? "").Trim().ToLowerInvariant();

        public double TimeSinceLastUpdate(string propertyName)
        {
            switch (Norm(propertyName))
            {
                case "": case "temperature": case "humidity": case "dewpoint":
                    var s = Require();
                    return Math.Max(0, (DateTime.UtcNow - s.ReceivedUtc).TotalSeconds);
                case "cloudcover": case "pressure": case "rainrate": case "skybrightness": case "skyquality":
                case "skytemperature": case "starfwhm": case "winddirection": case "windgust": case "windspeed":
                    throw new MethodNotImplementedException("TimeSinceLastUpdate(" + propertyName + ")");
                default:
                    throw new InvalidValueException("TimeSinceLastUpdate", propertyName, L.T("a valid ObservingConditions property name", "有效的 ObservingConditions 属性名"));
            }
        }

        public string SensorDescription(string propertyName)
        {
            switch (Norm(propertyName))
            {
                case "temperature": return L.T("Hub AHT20 ambient air temperature, degrees C", "集线器 AHT20 环境气温，摄氏度");
                case "humidity": return L.T("Hub AHT20 relative humidity, percent", "集线器 AHT20 相对湿度，百分比");
                case "dewpoint": return L.T("Dew point calculated by the hub from AHT20 readings, degrees C", "由集线器根据 AHT20 读数计算的露点，摄氏度");
                case "cloudcover": case "pressure": case "rainrate": case "skybrightness": case "skyquality":
                case "skytemperature": case "starfwhm": case "winddirection": case "windgust": case "windspeed":
                    throw new MethodNotImplementedException("SensorDescription(" + propertyName + ")");
                default:
                    throw new InvalidValueException("SensorDescription", propertyName, L.T("a valid ObservingConditions property name", "有效的 ObservingConditions 属性名"));
            }
        }

        public void Refresh() { Require(); }

        [ComRegisterFunction]
        public static void RegisterFunction(Type t)
        {
            if (t != typeof(ObservingConditions)) return;
            RegisterProfile("ObservingConditions", ProgIdValue, Edition.Chinese ? "Gemini Power & Data Hubs Advanced 3 环境（中文原生驱动）" : "Gemini Power & Data Hubs Advanced 3 Conditions (native driver)");
        }

        [ComUnregisterFunction]
        public static void UnregisterFunction(Type t)
        {
            if (t != typeof(ObservingConditions)) return;
            UnregisterProfile("ObservingConditions", ProgIdValue);
        }
    }
}
