using System.Diagnostics;

namespace GTA6Wheel;

// POS1 follows the original 80-byte PAD1 packet. A valid centred pose has
// a magic word and zero angles. Missing data has no magic word at all.
internal sealed class LookInput
{
    internal const uint Magic = 0x31534f50;
    private sealed record Sample(long Stamp, uint Axes);
    private volatile Sample? latest;
    private long psSince;
    private int recenter;
    internal bool TakeRecenter() => Interlocked.Exchange(ref recenter, 0) != 0;

    internal bool Accept(string? line)
    {
        if (line?.Split(' ') is ["pose", var stamp, var x, var y] &&
            long.TryParse(stamp, out var time) && time > 0 &&
            short.TryParse(x, out var horizontal) && horizontal is >= -11000 and <= 11000 &&
            short.TryParse(y, out var vertical) && vertical is >= -4500 and <= 4500)
        {
            Publish(time, horizontal, vertical);
            return true;
        }
        latest = null;
        return false;
    }

    internal void Publish(long time, short horizontal, short vertical) =>
        latest = new(time, (ushort)horizontal | ((uint)(ushort)vertical << 16));

    internal (long Stamp, double Yaw, double Pitch) LatestAngles
    {
        get
        {
            var sample = latest;
            return sample == null ? default :
                (sample.Stamp, (short)sample.Axes / 100.0, -(short)(sample.Axes >> 16) / 100.0);
        }
    }

    internal static bool Fresh(long stamp, long now) =>
        stamp > 0 && stamp <= now && now - stamp <= Stopwatch.Frequency / 6;

    internal ulong Read(long now, uint keys)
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
        return sample != null && Fresh(sample.Stamp, now)
            ? Magic | ((ulong)sample.Axes << 32) : 0;
    }
}
