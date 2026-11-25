namespace ASCOM.GeminiHubAdv3
{
    /// <summary>What differs between the English and the Chinese (Simplified) edition: COM identity, data folder, language.
    /// The Chinese edition is built from the same sources with the ZH symbol (see GeminiHub.Driver.CN).</summary>
    internal static class Edition
    {
#if ZH
        public const bool Chinese = true;
        public const string SwitchGuid = "5A1C8E32-9B47-4D6F-A0E3-7C2D91B4F650";
        public const string ConditionsGuid = "C4F7A2D9-1E63-48B5-9D0A-3B8E6F5271AC";
        public const string SwitchProgId = "ASCOM.GeminiHubAdv3CN.Switch";
        public const string ConditionsProgId = "ASCOM.GeminiHubAdv3CN.ObservingConditions";
        public const string DataFolder = "GeminiHubAscomCN";
#else
        public const bool Chinese = false;
        public const string SwitchGuid = "8F6B2B0E-5C1D-4C9E-9A57-3E1B7A0D4C21";
        public const string ConditionsGuid = "3D0E9C7A-71B4-4F0B-8B7E-6A2C95D1F8E4";
        public const string SwitchProgId = "ASCOM.GeminiHubAdv3.Switch";
        public const string ConditionsProgId = "ASCOM.GeminiHubAdv3.ObservingConditions";
        public const string DataFolder = "GeminiHubAscom";
#endif
    }
}
