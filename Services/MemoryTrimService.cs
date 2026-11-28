using System;
using System.Diagnostics;
using System.Threading;

namespace CryoTweaks.Services
{
    /// <summary>
    /// Coalescing working-set trimmer executed off the UI thread after large scans or hides.
    /// </summary>
    public sealed class MemoryTrimService : IDisposable
    {
        public static MemoryTrimService Instance { get; } = new();

        private readonly object _lock = new();
        private Timer? _timer;
        private bool _pendingAggressiveGc;
        private bool _disposed;

        private MemoryTrimService() { }

        public void RequestTrim(int delayMs = 350, bool aggressiveGc = false)
        {
            if (_disposed) return;

            lock (_lock)
            {
                if (_disposed) return;
                _pendingAggressiveGc |= aggressiveGc;
                int clamped = Math.Clamp(delayMs, 50, 30000);
                _timer ??= new Timer(_ => ExecuteTrim(), null, Timeout.Infinite, Timeout.Infinite);
                _timer.Change(clamped, Timeout.Infinite);
            }
        }

        private void ExecuteTrim()
        {
            bool runGc;
            lock (_lock)
            {
                if (_disposed) return;
                runGc = _pendingAggressiveGc;
                _pendingAggressiveGc = false;
            }

            try
            {
                if (runGc)
                {
                    GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, true, true);
                    GC.WaitForPendingFinalizers();
                    GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, true, true);
                }
                else
                {
                    GC.Collect(1, GCCollectionMode.Optimized, false);
                }

                using var proc = Process.GetCurrentProcess();
                NativeMethods.EmptyWorkingSet(proc.Handle);
            }
            catch
            {
                // Best-effort memory trim.
            }
        }

        public void Dispose()
        {
            lock (_lock)
            {
                if (_disposed) return;
                _disposed = true;
                _timer?.Dispose();
                _timer = null;
            }
        }
    }
}
