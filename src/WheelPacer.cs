using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace GTA6Wheel;

// QPC drives the schedule. The waitable timer only wakes the wheel thread.
// No process-wide timer changes, busy waiting or burst of catch-up samples.
internal sealed class WheelPacer : IDisposable
{
    private readonly WaitHandle stop;
    private readonly long period = Math.Max(1, Stopwatch.Frequency / 250);
    private long deadline;
    private readonly TimerHandle? timer;
    private readonly WaitHandle[]? handles;
    private bool fallback;

    private sealed class TimerHandle : WaitHandle
    {
        internal TimerHandle(SafeWaitHandle handle) => SafeWaitHandle = handle;
    }

    internal WheelPacer(WaitHandle stop, bool highResolution = true)
    {
        this.stop = stop;
        if (highResolution)
        {
            const uint highResolutionTimer = 2, synchronizeAndModify = 0x100002;
            var handle = CreateWaitableTimerExW(0, 0, highResolutionTimer, synchronizeAndModify);
            if (!handle.IsInvalid)
            {
                timer = new TimerHandle(handle);
                handles = [stop, timer];
            }
            else handle.Dispose();
        }
        deadline = Stopwatch.GetTimestamp();
    }

    internal static long NextDeadline(long previous, long now, long period) =>
        previous + (Math.Max(0, now - previous) / period + 1) * period;

    internal bool Wait()
    {
        if (fallback || timer == null) return stop.WaitOne(4);
        long now = Stopwatch.GetTimestamp();
        deadline = NextDeadline(deadline, now, period);
        long due = -Math.Max(1, (deadline - now) * TimeSpan.TicksPerSecond / Stopwatch.Frequency);
        if (!SetWaitableTimer(timer.SafeWaitHandle, ref due, 0, 0, 0, false))
        {
            fallback = true;
            return stop.WaitOne(4);
        }
        return WaitHandle.WaitAny(handles!) == 0;
    }

    public void Dispose() => timer?.Dispose();

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern SafeWaitHandle CreateWaitableTimerExW(nint attributes, nint name, uint flags, uint access);
    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern bool SetWaitableTimer(SafeWaitHandle timer, ref long due, int period,
        nint completion, nint context, bool resume);
}
