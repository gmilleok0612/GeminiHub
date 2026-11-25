namespace GeminiHub.Core;

/// <summary>Text for the user-facing messages. The Chinese edition is the same source built with the ZH symbol; everything else is English.</summary>
public static class L
{
#if ZH
    public static bool Zh = true;
#else
    public static bool Zh;
#endif
    public static string T(string en, string zh) => Zh ? zh : en;
}
