using System.Buffers.Binary;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using static GTA6Wheel.UiLanguage;

namespace GTA6Wheel;

internal sealed record OpenTrackSettings(int Port = 4242, bool InvertX = false,
    bool InvertY = false, bool HorizontalOnly = false);

internal sealed class OpenTrackPose(OpenTrackSettings settings)
{
    internal LookInput Input { get; } = new();
    private double centerYaw, centerPitch;

    // OpenTrack proto-udp sends X, Y, Z, yaw, pitch, roll as six native doubles.
    // On Windows positive pitch is up in OpenTrack, down in POS1.
    internal bool Accept(ReadOnlySpan<byte> packet, long stamp)
    {
        if (packet.Length != 48) return false;
        Span<double> axes = stackalloc double[6];
        for (int i = 0; i < axes.Length; ++i)
        {
            axes[i] = BinaryPrimitives.ReadDoubleLittleEndian(packet[(8 * i)..]);
            if (!double.IsFinite(axes[i])) return false;
        }
        double yaw = axes[3], pitch = axes[4];
        if (Input.TakeRecenter())
        {
            centerYaw = yaw;
            centerPitch = pitch;
        }

        static short Angle(double value, bool invert, int limit) =>
            (short)Math.Round(Math.Clamp(invert ? -value : value, -limit, limit) * 100);
        Input.Publish(stamp, Angle(yaw - centerYaw, settings.InvertX, 110),
            settings.HorizontalOnly ? (short)0 : Angle(centerPitch - pitch, settings.InvertY, 45));
        return true;
    }
}

internal sealed class OpenTrackReceiver : IDisposable
{
    private readonly UdpClient client = new(AddressFamily.InterNetwork);
    private readonly Task worker;
    private readonly OpenTrackPose pose;
    private volatile bool stopping;
    private volatile string? error;
    private long invalid;
    private int packets;
    private long start = Stopwatch.GetTimestamp();
    private int rate;
    internal LookInput Input => pose.Input;
    internal IPEndPoint Endpoint { get; }

    internal OpenTrackReceiver(OpenTrackSettings settings)
    {
        pose = new(settings);
        try
        {
            client.ExclusiveAddressUse = true;
            client.Client.Bind(new IPEndPoint(IPAddress.Loopback, settings.Port));
            Endpoint = (IPEndPoint)client.Client.LocalEndPoint!;
        }
        catch (SocketException ex)
        {
            client.Dispose();
            throw new IOException(LocalizeFormat($"OpenTrack не может открыть порт {settings.Port}. Выберите свободный порт в обеих программах."), ex);
        }
        worker = Task.Run(Receive);
    }

    private async Task Receive()
    {
        try
        {
            while (!stopping)
            {
                var packet = await client.ReceiveAsync().ConfigureAwait(false);
                long now = Stopwatch.GetTimestamp();
                if (pose.Accept(packet.Buffer, now))
                    Interlocked.Increment(ref packets);
                else Interlocked.Exchange(ref invalid, now);
            }
        }
        catch (ObjectDisposedException) when (stopping) { }
        catch (SocketException ex) { if (!stopping) error = ex.Message; }
    }

    // Only the UI polls statistics. The wheel thread reads Input directly.
    internal string Status(out bool live)
    {
        var angles = Input.LatestAngles;
        long now = Stopwatch.GetTimestamp();
        live = LookInput.Fresh(angles.Stamp, now);
        double seconds = Stopwatch.GetElapsedTime(start, now).TotalSeconds;
        if (seconds >= 1 || !live)
        {
            int count = Interlocked.Exchange(ref packets, 0);
            rate = live ? (int)Math.Round(count / seconds) : 0;
            start = now;
        }
        if (error != null) return "OpenTrack · " + error;
        if (!live)
            return LookInput.Fresh(Interlocked.Read(ref invalid), now)
                ? Localize("Неверные данные. Выберите в OpenTrack выход UDP over network.")
                : LocalizeFormat($"Ожидание OpenTrack на {Endpoint}…");
        string hz = rate == 0 ? "" : $" · {rate} Hz";
        return $"OpenTrack{hz} · Yaw {angles.Yaw:F1}° · Pitch {angles.Pitch:F1}°";
    }

    public void Dispose()
    {
        stopping = true;
        client.Dispose();
        worker.GetAwaiter().GetResult();
    }
}
