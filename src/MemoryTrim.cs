using System;
using System.Threading;
using System.Threading.Tasks;

namespace TarkovOverlay
{
    // Reading the price and map files leaves hundreds of MB of garbage that an idle app would keep, taking RAM from the game
    internal static class MemoryTrim
    {
        private static int _scheduled;

        public static void Schedule()
        {
            if (Interlocked.Exchange(ref _scheduled, 1) == 1) return;
            Task.Run(async delegate
            {
                await Task.Delay(4000);
                Interlocked.Exchange(ref _scheduled, 0);
                GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, true, true);
            });
        }
    }
}
