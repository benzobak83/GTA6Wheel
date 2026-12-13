using System.Diagnostics;

namespace GTA6Wheel;

// PAD2 uses the final four bytes for two signed SDL axes. No camera I/O
// or locking on the wheel thread. The capture timestamp is Windows QPC.
internal sealed class LookInput
{
    internal const uint Magic = 0x32444150;
    private sealed record Sample(long Stamp, uint Axes);
    private volatile Sample? latest;
    private long psSince;
    private int recenter;
    internal bool TakeRecenter() => Interlocked.Exchange(ref recenter, 0) != 0;

    internal bool Accept(string? line)
    {
        if (line?.Split(' ') is [var stamp, var x, var y] &&
            long.TryParse(stamp, out var time) && time > 0 &&
            short.TryParse(x, out var horizontal) && short.TryParse(y, out var vertical))
        {
            latest = new(time, (ushort)horizontal | ((uint)(ushort)vertical << 16));
            return true;
        }
        latest = null;
        return false;
    }

    internal uint Read(long now, uint keys)
    {
        if ((keys & (1u << 5)) == 0) psSince = 0;
        else
        {
            if (keys >> 17 != 0) psSince = -1;
            if (psSince == 0) psSince = now;
            if (psSince > 0 && now - psSince >= Stopwatch.Frequency * 3 / 4)
            {
                Interlocked.Exchange(ref recenter, 1);
                psSince = -1;
            }
            return 0;
        }
        var sample = latest;
        return sample != null && sample.Stamp <= now && now - sample.Stamp <= Stopwatch.Frequency / 6
            ? sample.Axes : 0;
    }
}
