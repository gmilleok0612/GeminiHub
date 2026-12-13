using System.Threading;

namespace ASCOM.GeminiHubAdv3
{
    /// <summary>Counts the live COM objects handed to ASCOM clients so the local server knows when it may exit.</summary>
    internal static class ComLifetime
    {
        private static int _objects;
        private static int _locks;
        public static void ObjectCreated() { Interlocked.Increment(ref _objects); }
        public static void ObjectReleased() { Interlocked.Decrement(ref _objects); }
        public static void Lock(bool on) { if (on) Interlocked.Increment(ref _locks); else Interlocked.Decrement(ref _locks); }
        public static int Objects => Volatile.Read(ref _objects);
        public static int Locks => Volatile.Read(ref _locks);
        /// <summary>True while some ASCOM client still holds an object (or has locked the server).</summary>
        public static bool Active => Objects > 0 || Locks > 0;
    }
}
