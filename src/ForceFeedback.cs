using System.Diagnostics;
using System.Runtime.InteropServices;
using SharpGen.Runtime;

namespace GTA6Wheel;

internal readonly record struct ForceCommand(double Centering, double Damping, int Final, int Detail = 0);

internal struct ForceMixer
{
    private int main, detail, last;

    internal int Mix(ForceCommand command, int limit, double seconds, double slide)
    {
        double dt = Math.Clamp(seconds, 0, .020);
        int target = command.Final - command.Detail;
        // Faster follow is reserved for a measured slide, below 30% of full scale.
        int baseStep = (int)(2500 * dt);
        int extra = (int)(3500 * dt * Math.Clamp(slide, 0, 1));
        int bound = Math.Abs(main) + baseStep;
        bound += Math.Min(extra, Math.Max(0, 3000 - bound));
        main = main * target < 0 ? 0 : Math.Clamp(target, -bound, bound);

        // Independent, low-amplitude lane for short road effects. Never use its
        // faster slew for the main force, or carry it across a stop/reset.
        int maxDetail = Math.Min(800, (int)(limit * .08));
        int desired = Math.Clamp(command.Detail, -maxDetail, maxDetail);
        int change = (int)(22000 * Math.Min(.01, dt));
        detail = desired == 0 ? 0 : detail + Math.Clamp(desired - detail, -change, change);
        int output = Math.Clamp(main + detail, -limit, limit);
        if (last * output < 0) output = 0;
        last = output;
        return output;
    }
}

// Only the wheel thread acquires the device. F9 and driver failures stay latched
// until a new explicit request from the window.
internal sealed class FeedbackControls
{
    private int pending;
    internal volatile bool Requested;
    internal volatile bool Available;
    internal volatile RoadSettings Settings = new();

    internal void Request(bool enabled) => Interlocked.Exchange(ref pending, enabled ? 1 : -1);
    internal int TakeRequest() => Interlocked.Exchange(ref pending, 0);
}

internal sealed class ForceFeedback : IDisposable
{
    internal const int Ceiling = ForceDevice.Ceiling;
    private const int BaseLimit = 1000;
    private readonly Func<IForceDevice> open;
    private readonly long frequency;
    private readonly int limit;
    private readonly TextWriter log;
    private readonly RoadFeedback? road;
    private IForceDevice? device;
    private DriveTelemetry previous;
    private long wheelTime, lastRenewal, lastStart, validSince;
    private int lastCommand;
    private ForceMixer mixer;
    private double angle;
    private readonly bool terminal;
    private readonly FeedbackControls? controls;
    private string Off => terminal ? "FFB ВЫКЛ · 1 в терминале — включить." : "FFB выключен.";
    internal bool Requested => device != null;
    internal bool Enabled { get; private set; }
    internal string Status { get; private set; }

    internal ForceFeedback(Func<IForceDevice> open, int limit, TextWriter log, long frequency,
        bool useRoad = false, bool startEnabled = true, bool terminal = true, FeedbackControls? controls = null)
    {
        this.open = open;
        this.limit = Math.Clamp(limit, 0, Ceiling);
        this.log = log;
        this.frequency = frequency;
        this.terminal = terminal;
        this.controls = controls;
        Status = Off;
        if (useRoad) road = new RoadFeedback(frequency);
        if (startEnabled) SetRequested(true);
        if (controls != null) controls.Available = true;
    }

    internal void SetRequested(bool on)
    {
        if (on == Requested || limit == 0) return;
        if (!on)
        {
            Reset(Off);
            Release();
            return;
        }
        try
        {
            device = open();
            if (controls != null) controls.Requested = true;
            if (device is ForceDevice driver) Console.WriteLine(driver.DriverStatus());
            Status = "FFB ВКЛ · ожидание поездки.";
        }
        catch (Exception ex) when (ex is SharpGenException or IOException or InvalidOperationException)
        {
            Fail(ex);
        }
    }

    internal void TerminalKey(char key)
    {
        if (key is '0' or '1') SetRequested(key == '1');
        else if (road != null && road.Settings.Change(key)) Console.WriteLine(road.Settings);
    }

    internal static ForceCommand Calculate(double steering, double velocity, double kph, int limit)
    {
        // Resolve even the smallest offset outside neutral into distinct
        // DirectInput units at 10 and 60 km/h, without a force at neutral.
        double travel = Math.Abs(steering) <= .02 ? 0 : Math.Max(.0005, Math.Abs(steering) - .02);
        int cap = Math.Clamp(limit, 0, Ceiling);
        double gain = Math.Max(1, (double)cap / BaseLimit);
        double center = -Math.Sign(steering) * Math.Ceiling(travel * (600 + 40 * Math.Min(kph, 60)) * gain);
        double damping = -60 * velocity * gain;
        int command = (int)Math.Round(Math.Clamp(center + damping, -cap, cap));
        return new(center, damping, command);
    }

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint window, out uint pid);

    internal void Poll(Reading reading, long stamp, long session, uint profile)
    {
        ApplyControls();
        // Only the terminal consumes these keys. In-game digits remain game controls.
        if (terminal && Console.KeyAvailable) TerminalKey(Console.ReadKey(intercept: true).KeyChar);
        if (device == null) return;
        var data = DriveTelemetry.Read(out var motion, out var damage);
        uint foreground = GetWindowThreadProcessId(GetForegroundWindow(), out var pid) == 0 ? 0 : pid;
        bool disable = GetAsyncKeyState(0x78) < 0;
        Update(data, reading, stamp, session, profile, foreground, disable, motion: motion, damage: damage);
    }

    internal void ApplyControls()
    {
        if (controls == null) return;
        if (road != null) road.Settings = controls.Settings;
        int request = controls.TakeRequest();
        if (request != 0) SetRequested(request > 0);
    }

    internal void Update(DriveTelemetry data, Reading wheel, long stamp, long session, uint profile,
        uint foreground, bool f9, long? timestamp = null, VehicleMotion motion = default, VehicleDamage damage = default)
    {
        if (device == null) return;
        if (device.PumpMessages() || (f9 && Enabled))
        {
            SetRequested(false);
            return;
        }
        if (f9)
        {
            Reset("FFB ВКЛ · ожидание отпускания F9.");
            return;
        }
        long now = timestamp ?? Stopwatch.GetTimestamp();
        if (!data.Valid(now, frequency, session, profile, foreground))
        {
            Reset(data.Sequence == 0 ? "FFB ВКЛ · ожидание данных игры." :
                "FFB ВКЛ · ожидание активной поездки в окне игры.");
            return;
        }
        long dt = now - lastRenewal;
        if ((Enabled && (dt <= 0 || now - lastStart >= frequency / 10)) ||
            stamp <= 0 || stamp > now || now - stamp > frequency / 10 ||
            !(Math.Abs(wheel.Steering) <= 1 && wheel.Gas is >= 0 and <= 1 && wheel.Brake is >= 0 and <= 1) ||
            (wheelTime != 0 && (stamp <= wheelTime || stamp - wheelTime > frequency / 10 ||
                                !data.Continues(previous))))
        {
            Reset("FFB ВКЛ · ожидание свежих данных поездки.");
            return;
        }

        previous = data;
        wheelTime = stamp;

        bool starting = !Enabled;
        if (starting)
        {
            Status = "FFB ВКЛ · проверка связи с игрой.";
            // Require a continuous stream longer than one frame's expiry.
            if (validSince == 0) validSince = stamp;
            if (stamp - validSince < frequency * 150 / 1000) return;
        }

        // Always start at zero. Never differentiate through a gap or across an arm event.
        double kph = data.Mps * 3.6;
        double rate = starting ? 0 : (wheel.Steering - angle) * frequency / dt;
        ForceCommand force = starting ? default :
            road?.Sample(wheel.Steering, rate, data.Mps, data.Stamp, limit, motion, damage, now) ??
            Calculate(wheel.Steering, rate, kph, limit);
        if (!starting)
        {
            double slide = road == null ? 0 : road.Chassis.Slide * road.Settings.Slide / 100;
            force = force with { Final = mixer.Mix(force, limit, (double)dt / frequency, slide) };
        }
        try
        {
            if (starting) device.RegisterStopKey();
            // Keep the 100 ms hardware timeout. Update magnitude in place between
            // refreshes, restarting on gain transitions and every 40 ms.
            bool restart = starting || (force.Final == 0) != (lastCommand == 0) ||
                now - lastStart >= frequency / 25;
            int driverCommand = device.Renew(force.Final, restart);
            if (restart) lastStart = now;
            lastCommand = force.Final;
            lastRenewal = now;
            angle = wheel.Steering;
            Enabled = true;
            Status = road == null ? "FFB ВКЛ · Classic активен." :
                road.Chassis.Available ? "FFB ВКЛ · Road активен, движение кузова." :
                "FFB ВКЛ · Road активен, скорость и руль.";
            double age = (now - data.Stamp) * 1000.0 / frequency;
            string row = FormattableString.Invariant(
                $"{DateTime.UtcNow:O},{now},{frequency},{data.Game},{session:X},{data.Trip},{profile:X8},{data.Frame},{kph:F4},{angle:F6},{force.Centering:F3},{force.Damping:F3},{force.Final},{limit},{age:F3},{driverCommand}");
            if (road?.Chassis is { } c)
            {
                row += FormattableString.Invariant($",{(c.Available ? 1 : 0)},{c.Forward:F4},{c.Side:F4},{c.Yaw:F4},{c.LateralG:F4},{c.VerticalG:F4},{c.Contact:F3},{c.Slip:F4},{c.Target:F4},{c.Slide:F4},{motion.Fx},{motion.Fy},{motion.Fz},{motion.Vx},{motion.Vy},{motion.Vz},{motion.AllWheels}");
                var e = road.Effects;
                row += FormattableString.Invariant($",{(damage.Valid ? damage.Collision : -1)},{(damage.Valid ? damage.Health : -1):F5},{(damage.Valid ? damage.Tyres : -1)},{e.Hit:F5},{e.Surface:F5},{e.Flat:F5},{e.Pull:F5},{force.Detail}");
            }
            log.WriteLine(row);
        }
        catch (Exception ex) when (ex is SharpGenException or IOException or InvalidOperationException)
        {
            Fail(ex);
        }
    }

    internal void Reset(string reason)
    {
        if (device == null) return;
        previous = default;
        road?.Reset();
        wheelTime = lastRenewal = lastStart = validSince = 0;
        lastCommand = 0;
        mixer = default;
        Status = reason;
        if (!Enabled) return;
        Enabled = false;
        try
        {
            device.Stop();
            log.Flush();
        }
        catch (Exception ex) when (ex is SharpGenException or IOException or InvalidOperationException)
        {
            Fail(ex);
        }
    }

    private void Fail(Exception ex)
    {
        Enabled = false;
        Status = $"FFB ВЫКЛ · {ex.Message}" + (terminal ? " 1 в терминале — повторить." : "");
        Release();
        Console.Error.WriteLine(Status);
    }

    private void Release()
    {
        if (controls != null)
        {
            controls.TakeRequest();
            controls.Requested = false;
        }
        var owned = device;
        device = null;
        try { owned?.Dispose(); }
        catch (Exception ex) when (ex is SharpGenException or IOException or InvalidOperationException)
        {
            Status += $" Ошибка освобождения FFB. {ex.Message}";
            Console.Error.WriteLine(Status);
        }
    }

    public void Dispose()
    {
        if (controls != null) controls.Available = false;
        Reset("FFB выключен.");
        Release();
    }
}
