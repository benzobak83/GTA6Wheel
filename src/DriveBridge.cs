using System.Diagnostics;
using System.IO.MemoryMappedFiles;
using System.Security.Cryptography;
using System.Text.Json;
using SharpGen.Runtime;

namespace GTA6Wheel;

internal sealed class DriveBridge : IDisposable
{
    internal sealed class LateSampleException() : IOException(T("Skipped a sample older than 100 ms.", "Пропущен замер старше 100 мс."));
    internal const string Name = @"Local\GTA6Wheel.S2.v1";
    internal const int Size = 88;
    private readonly Func<uint>? buttons;
    private readonly LookInput? look;
    private uint held, presses;
    internal const int DiagnosticMagic = 0x31573253, DrivingMagic = 0x31443253;
    private readonly MemoryMappedFile mapping;
    private readonly MemoryMappedViewAccessor view;
    private readonly Calibration calibration;
    private readonly bool drive;
    private long sequence, last;
    private long session = BitConverter.ToInt64(Guid.NewGuid().ToByteArray());

    public DriveBridge(Calibration calibration, string name = Name, bool drive = false, Func<uint>? buttons = null,
        LookInput? look = null)
    {
        this.calibration = calibration;
        this.drive = drive;
        this.buttons = drive ? buttons : null;
        this.look = this.buttons is null ? null : look;
        try
        {
            // CreateNew is the single-publisher lock for this Windows session.
            mapping = MemoryMappedFile.CreateNew(name, Size);
        }
        catch (IOException ex)
        {
            throw new IOException(T("The bridge is already running. Close the --bridge, --drive, or --ffb window.", "Уже запущен передатчик. Закройте окно --bridge, --drive или --ffb."), ex);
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
            view.Write(60, BitConverter.ToUInt32(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(profile))));
            if (this.buttons != null) view.Write(64, WheelButtons.Magic);
        }
        catch
        {
            mapping.Dispose();
            throw;
        }
    }

    internal Reading Publish(Func<int[]> read)
    {
        try
        {
            long start = Stopwatch.GetTimestamp();
            var value = calibration.Map(read());
            uint keys = buttons?.Invoke() ?? 0;
            // Retain a press shorter than one game frame, without repeating a held key.
            presses ^= keys & ~held;
            held = keys;
            long now = Stopwatch.GetTimestamp();
            if (now - start > Stopwatch.Frequency / 10)
            {
                last = 0;
                throw new LateSampleException();
            }
            if (start - last > Stopwatch.Frequency / 10) session++;
            last = start;

            // Aligned 64-bit stores on Windows x64. Reader skips a torn or busy packet.
            view.Write(0, ++sequence);
            Thread.MemoryBarrier();
            view.Write(16, session);
            view.Write(24, start);
            // S1 and the console use left < 0. The direct vehicle command
            // needs the opposite sign. Never swap the saved calibration stops.
            view.Write(40, (float)(drive ? -value.Steering : value.Steering));
            view.Write(44, (float)value.Gas);
            view.Write(48, (float)value.Brake);
            view.Write(68, held);
            view.Write(72, presses);
            if (look != null) view.Write(80, look.Read(now, keys));
            Thread.MemoryBarrier();
            view.Write(0, ++sequence);
            return value;
        }
        catch
        {
            view.Write(0, 0L);
            last = 0;
            throw;
        }
    }

    public void Run(Func<int[]> read, ForceFeedback? feedback = null)
    {
        Console.WriteLine(drive
            ? T("Test drive for offline story mode only. Release both pedals, WASD, the left stick, and the triggers. Controls activate at any wheel position. The display shows physical steering (left negative, right positive). The sign is reversed for the game.", "Пробный заезд. Только одиночный сюжет офлайн. Отпустите обе педали, WASD, левый стик и триггеры. Управление включится при любом положении руля. В окне показан физический руль (влево минус, вправо плюс). Для игры знак поворота изменён.")
            : T("Diagnostics. Vehicle controls are disabled.", "Диагностика. Управление автомобилем отключено."));
        if (buttons != null)
        {
            Console.WriteLine(T("GTA6Wheel 0.10.0 · Throttle → R2, brake → L2. Share → F7. While driving, D-pad controls the camera and PS + D-pad controls the phone.", "GTA6Wheel 0.10.0 · Газ → R2, тормоз → L2. Share → F7. За рулём крестовина — камера, PS + крестовина — телефон."));
            Console.WriteLine(T("On foot · Throttle moves forward, brake moves backward, and the wheel sets direction. Release the pedals after exiting the vehicle.", "Пешком · газ — вперёд, тормоз — назад, руль — направление. После выхода из машины отпустите педали."));
        }
        uint profile = view.ReadUInt32(60);
        string mode = feedback?.Status ?? T("Sending axis data without FFB.", "Передача осей без FFB.");
        Console.WriteLine(IsRussian
            ? $"Профиль v1 {profile:X8}, {calibration.Profile.Degrees}°. {mode} Выход — Ctrl+C."
            : $"Profile v1 {profile:X8}, {calibration.Profile.Degrees}°. {mode} Press Ctrl+C to exit.");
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
        uint profile = view.ReadUInt32(60);
        var thread = Thread.CurrentThread;
        var originalPriority = thread.Priority;
        try
        {
            thread.Priority = ThreadPriority.AboveNormal;
            long start = Stopwatch.GetTimestamp(), previous = start, worst = 0;
            int samples = 0, dropped = 0;
            while (!stop.WaitOne(0))
            {
                Reading? value = null;
                try
                {
                    value = Publish(read);
                    feedback?.Poll(value.Value, last, session, profile);
                    samples++;
                }
                catch (LateSampleException)
                {
                    // The mapping is invalid until a new session publishes a fresh sample.
                    feedback?.Reset(T("FFB ON · Waiting for a fresh sample.", "FFB ВКЛ · ожидание свежего замера."));
                    dropped++;
                }
                catch (SharpGenException ex) when (feedback != null)
                {
                    // A foreground app can take the background exclusive lease.
                    // Release it and retry once in ordinary input mode.
                    feedback.Dispose();
                    feedback = null;
                    feedbackError = (IsRussian ? $"FFB отключён. Повтор обычного чтения. {ex.Message}" : $"FFB disabled. Retrying input polling. {ex.Message}");
                    report(feedbackError);
                }
                long now = Stopwatch.GetTimestamp();
                worst = Math.Max(worst, now - previous);
                previous = now;
                double elapsed = (now - start) / (double)Stopwatch.Frequency;
                if (elapsed >= 1)
                {
                    string axes = value is not Reading v ? T("Waiting for a fresh sample", "Ожидание свежего замера") : terminal
                        ? (IsRussian ? $"Руль {v.Steering:F3}  Газ {v.Gas:F3}  Тормоз {v.Brake:F3}" : $"Steering {v.Steering:F3}  Throttle {v.Gas:F3}  Brake {v.Brake:F3}")
                        : (IsRussian ? $"Руль {v.Steering * 100:+0;-0;0}%   Газ {v.Gas:P0}   Тормоз {v.Brake:P0}" : $"Steering {v.Steering * 100:+0;-0;0}%   Throttle {v.Gas:P0}   Brake {v.Brake:P0}");
                    if (terminal)
                        report((IsRussian ? $"{samples / elapsed:F1} Гц, макс. интервал {1000.0 * worst / Stopwatch.Frequency:F1} мс, пропусков {dropped}. {axes} {feedback?.Status}" : $"{samples / elapsed:F1} Hz, max interval {1000.0 * worst / Stopwatch.Frequency:F1} ms, dropped {dropped}. {axes} {feedback?.Status}"));
                    else
                        report($"{axes}   ·   {samples / elapsed:F0} {T("Hz", "Гц")}\n" +
                            (feedback?.Status ?? feedbackError ?? T("Driving without force feedback.", "Управление без усилия.")));
                    start = now;
                    worst = samples = dropped = 0;
                    if (terminal && (Console.IsInputRedirected || Console.IsOutputRedirected)) break;
                }
                if (stop.WaitOne(4)) break;
            }
        }
        finally
        {
            feedback?.Reset(T("FFB is off.", "FFB выключен."));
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
