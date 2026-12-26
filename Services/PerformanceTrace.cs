using System;
using System.Diagnostics;
using System.Threading;

namespace AstraBrew_Launcher.Services;

internal readonly struct PerformanceTrace(string operation, CancellationToken cancellation = default) : IDisposable
{
    private readonly long _start = Stopwatch.GetTimestamp();
    public void Dispose()
    {
        string stage = cancellation.IsCancellationRequested ? operation + ".cancelled" : operation;
        RuntimeLog.Info(FormattableString.Invariant($"perf {stage} ms={Stopwatch.GetElapsedTime(_start).TotalMilliseconds:F1}"));
    }

    public static void Boot(string stage)
    {
        try
        {
            using var process = Process.GetCurrentProcess();
            double ms = (DateTime.UtcNow - process.StartTime.ToUniversalTime()).TotalMilliseconds;
            RuntimeLog.Info($"perf boot.{stage} processMs={ms:F0} ws={process.WorkingSet64} private={process.PrivateMemorySize64} handles={process.HandleCount}");
        }
        catch (Exception ex) { RuntimeLog.Warn($"perf unavailable {ex.GetType().Name}"); }
    }
}
