using System.Diagnostics;

#if !NET5_0_OR_GREATER
namespace System.Runtime.CompilerServices { internal static class IsExternalInit { } }
#endif

namespace GeminiHub.Core
{
    /// <summary>Monotonic milliseconds (Environment.TickCount64 does not exist on .NET Framework).</summary>
    internal static class Clock
    {
        private static readonly Stopwatch Sw = Stopwatch.StartNew();
        public static long Ms => Sw.ElapsedMilliseconds;
    }

    internal static class Num
    {
        public static int Clamp(int v, int lo, int hi) => v < lo ? lo : v > hi ? hi : v;
        public static double Clamp(double v, double lo, double hi) => v < lo ? lo : v > hi ? hi : v;
    }
}
