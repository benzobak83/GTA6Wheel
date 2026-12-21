using static GTA6Wheel.UiLanguage;
using System.Diagnostics;
using System.IO.MemoryMappedFiles;
using System.Security.Cryptography;
using System.Text.Json;
using SharpGen.Runtime;

namespace GTA6Wheel;

internal sealed class DriveBridge : IDisposable
{
    internal sealed class LateSampleException() : IOException(Localize("Пропущен замер старше 100 мс."));
    internal const string Name = @"Local\GTA6Wheel.S2.v1";
    internal const int Size = 104;
    private readonly Func<FovProfile>? fov;
    private readonly Func<uint>? buttons;
    private readonly LookInput? look;
    private uint held, presses;
    internal const int DiagnosticMagic = 0x31573253, DrivingMagic = 0x31443253;
    private readonly MemoryMappedFile mapping;
    private readonly MemoryMappedViewAccessor view;
    private readonly Calibration calibration;
    private readonly bool drive;
    private readonly int deadZone;
    private readonly uint profileId;
    // The launcher reads the physical angle without polling the device a second time.
    private volatile float steering = float.NaN;
    internal int? SteeringDegrees
    {
        get
        {
            float value = steering;
            return float.IsFinite(value) ? (int)Math.Round(value * calibration.Profile.Degrees / 2) : null;
        }
    }
    private long sequence, last, readEnd;
    private long session = BitConverter.ToInt64(Guid.NewGuid().ToByteArray());

    public DriveBridge(Calibration calibration, string name = Name, bool drive = false, Func<uint>? buttons = null,
        LookInput? look = null, Func<FovProfile>? fov = null, int deadZone = 2)
    {
        this.calibration = calibration;
        this.drive = drive;
        if (deadZone is < 0 or > RoadSettings.MaxDeadZone) throw new ArgumentOutOfRangeException(nameof(deadZone));
        this.deadZone = drive ? deadZone : 2;
        this.buttons = drive ? buttons : null;
        this.look = this.buttons is null ? null : look;
        this.fov = this.buttons is null ? null : fov;
        try
        {
            // CreateNew is the single-publisher lock for this Windows session.
            mapping = MemoryMappedFile.CreateNew(name, Size);
        }
        catch (IOException ex)
        {
            throw new IOException(Localize("Уже запущен передатчик. Закройте окно --bridge, --drive или --ffb."), ex);
        }
        try
        {
            view = mapping.CreateViewAccessor();
            var profile = calibration.Profile;
            view.Write(8, drive ? DrivingMagic : DiagnosticMagic);
            view.Write(12, profile.Version);
            view.Write(32, Stopwatch.Frequency);
            view.Write(52, profile.Degrees);
            view.Write(56, profile.Device.PedalInstanceId.HasValue ? 1 : 0);
            profileId = BitConverter.ToUInt32(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(profile)));
            view.Write(60, profileId);
            if (this.buttons != null) view.Write(64, WheelButtons.Magic);
        }
        catch
        {
            mapping.Dispose();
            throw;
        }
    }

    internal Reading Publish(Func<int[]> read, DriveTelemetry lastGame = default)
    {
        try
        {
            long start = Stopwatch.GetTimestamp();
            var axes = read();
            readEnd = Stopwatch.GetTimestamp();
            var value = calibration.Map(axes);
            uint keys = buttons?.Invoke() ?? 0;
            // Retain a press shorter than one game frame, without repeating a held key.
            presses ^= keys & ~held;
            held = keys;
            // Keep camera reads and profile loading outside the shared packet write.
            ulong pose = look?.Read(Stopwatch.GetTimestamp(), keys) ?? 0UL;
            var currentFov = fov?.Invoke();
            if (Stopwatch.GetTimestamp() - start > Stopwatch.Frequency / 10)
            {
                last = 0;
                throw new LateSampleException();
            }
            if (start - last > Stopwatch.Frequency / 10) session++;
            last = start;

            float axis = (float)value.Steering;
            if (deadZone != 2 && lastGame.ActiveDrive(start, Stopwatch.Frequency, session, profileId))
                axis = SteeringCurve.Encode(value.Steering, deadZone);

            // Aligned 64-bit stores on Windows x64. Reader skips a torn or busy packet.
            view.Write(0, ++sequence);
            Thread.MemoryBarrier();
            view.Write(16, session);
            view.Write(24, start);
            // S1 and the console use left < 0. The direct vehicle command
            // needs the opposite sign. Never swap the saved calibration stops.
            view.Write(40, drive ? -axis : axis);
            view.Write(44, (float)value.Gas);
            view.Write(48, (float)value.Brake);
            view.Write(68, held);
            view.Write(72, presses);
            view.Write(80, pose);
            if (currentFov is { Enabled: true, Valid: true } lens)
            {
                view.Write(88, FovProfile.Magic);
                view.Write(92, (byte)lens.Base);
                view.Write(93, (byte)lens.Peak);
                view.Write(94, (ushort)lens.StartKmh);
                view.Write(96, (ushort)lens.EndKmh);
                view.Write(98, (ushort)lens.SmoothMs);
            }
            else view.Write(88, 0u);
            Thread.MemoryBarrier();
            view.Write(0, ++sequence);
            steering = (float)value.Steering;
            return value;
        }
        catch
        {
            steering = float.NaN;
            view.Write(0, 0L);
            last = 0;
            throw;
        }
    }

    public void Run(Func<int[]> read, ForceFeedback? feedback = null)
    {
        Console.WriteLine(drive
            ? Localize("Пробный заезд. Только одиночный сюжет офлайн. После посадки и возврата в игру руль и нажатые педали действуют сразу. В окне показан физический руль (влево минус, вправо плюс). Для игры знак поворота изменён.")
            : Localize("Диагностика. Управление автомобилем отключено."));
        if (buttons != null)
        {
            Console.WriteLine(Localize("GTA6Wheel 0.14.0-preview · Газ → R2, тормоз → L2. Share → F7. За рулём крестовина — камера, PS + крестовина — телефон."));
            Console.WriteLine(Localize("Пешком · газ — вперёд, тормоз — назад, руль — направление. После выхода из машины отпустите педали."));
        }
        Console.WriteLine(LocalizeFormat($"Профиль v1 {profileId:X8}, {calibration.Profile.Degrees}°. {feedback?.Status ?? Localize("Передача осей без FFB.")} Выход — Ctrl+C."));
        using var stop = new ManualResetEventSlim();
        void Cancel(object? sender, ConsoleCancelEventArgs e) { e.Cancel = true; stop.Set(); }
        Console.CancelKeyPress += Cancel;
        try
        {
            Run(read, feedback, stop.WaitHandle, Console.WriteLine, terminal: true);
        }
        finally
        {
            Console.CancelKeyPress -= Cancel;
        }
    }

    public void Run(Func<int[]> read, ForceFeedback? feedback, WaitHandle stop, Action<string> report,
        bool terminal = false, string? feedbackError = null)
    {
        var thread = Thread.CurrentThread;
        var originalPriority = thread.Priority;
        try
        {
            thread.Priority = ThreadPriority.AboveNormal;
            using var pacer = new WheelPacer(stop);
            long start = Stopwatch.GetTimestamp(), previous = start, worst = 0;
            int samples = 0, dropped = 0;
            DriveTelemetry lastGame = default;
            while (!stop.WaitOne(0))
            {
                Reading? value = null;
                try
                {
                    value = Publish(read, lastGame);
                    // Reuse the FFB snapshot for the next S2 publication. Even
                    // at zero strength the steering curve works without a motor.
                    if (feedback != null || deadZone != 2)
                    {
                        lastGame = DriveTelemetry.Read(out var motion, out var damage, out var engine, out var traction);
                        feedback?.Poll(value.Value, last, session, profileId, readEnd, lastGame, motion, damage, engine, traction);
                    }
                    samples++;
                }
                catch (LateSampleException)
                {
                    // The mapping is invalid until a new session publishes a fresh sample.
                    feedback?.Reset(Localize("FFB ВКЛ · ожидание свежего замера."));
                    dropped++;
                }
                catch (SharpGenException ex) when (feedback != null)
                {
                    // A foreground app can take the background exclusive lease.
                    // Release it and retry once in ordinary input mode.
                    feedback.Dispose();
                    feedback = null;
                    feedbackError = LocalizeFormat($"FFB отключён. Повтор обычного чтения. {ex.Message}");
                    report(feedbackError);
                }
                long now = Stopwatch.GetTimestamp();
                worst = Math.Max(worst, now - previous);
                previous = now;
                double elapsed = (now - start) / (double)Stopwatch.Frequency;
                if (elapsed >= 1)
                {
                    string axes = value is not Reading v ? Localize("Ожидание свежего замера") : terminal
                        ? LocalizeFormat($"Руль {v.Steering:F3}  Газ {v.Gas:F3}  Тормоз {v.Brake:F3}")
                        : LocalizeFormat($"Руль {v.Steering * 100:+0;-0;0}%   Газ {v.Gas:P0}   Тормоз {v.Brake:P0}");
                    if (terminal)
                        report(LocalizeFormat($"{samples / elapsed:F1} Гц, макс. интервал {1000.0 * worst / Stopwatch.Frequency:F1} мс, пропусков {dropped}. {axes} {feedback?.Status}"));
                    else
                        report(LocalizeFormat($"{axes}   ·   {samples / elapsed:F0} Гц\n{feedback?.Status ?? feedbackError ?? Localize("Управление без усилия.")}"));
                    start = now;
                    worst = samples = dropped = 0;
                    if (terminal && (Console.IsInputRedirected || Console.IsOutputRedirected)) break;
                }
                if (pacer.Wait()) break;
            }
        }
        finally
        {
            feedback?.Reset(Localize("FFB выключен."));
            thread.Priority = originalPriority;
        }
    }

    public void Dispose()
    {
        view.Write(0, 0L);
        view.Dispose();
        mapping.Dispose();
    }
}
