using static GTA6Wheel.UiLanguage;
using System.Diagnostics;
using System.Runtime.InteropServices;
using SharpGen.Runtime;

namespace GTA6Wheel;

internal readonly record struct ForceCommand(double Centering, double Damping, int Final, int Detail = 0)
{
    // Detail preserves the legacy pre-mixer CSV value. RequestedDetail also
    // includes detail masked by saturation of a main target not yet reached.
    internal int? RequestedDetail { get; init; }
    internal double Kickback { get; init; }
    internal double SurfaceMain { get; init; }
    internal double GripScale { get; init; }
    internal double LoadLoss { get; init; }
}

internal struct ForceMixer
{
    private int main, detail, last;

    private double baseFraction, detailFraction, previousGrip;
    internal int Main => main;
    internal int Detail => detail;

    private static int Step(double budget, ref double fraction)
    {
        double accumulated = budget + fraction;
        int step = (int)accumulated;
        fraction = accumulated - step;
        return step;
    }

    internal int Mix(ForceCommand command, int limit, double seconds,
        int riseRate = RoadSettings.DefaultRiseRate, int startupLimit = ForceFeedback.Ceiling)
    {
        double dt = Math.Clamp(seconds, 0, .020);
        int bound = Math.Min(limit, startupLimit);
        int target = Math.Clamp(command.Final - command.Detail, -bound, bound);
        if (main * target < 0) target = 0;
        if (riseRate != 0)
        {
            // Unload the force already felt during a turn even when the
            // requested force has not yet been reached at a low rise rate.
            int magnitude = Math.Abs(main);
            if (command.GripScale > 0 && command.GripScale < previousGrip)
                magnitude = (int)Math.Round(magnitude * command.GripScale / previousGrip);
            double ramp = main * target > 0 ? 1 - Math.Clamp(command.LoadLoss, 0, 1) : 1;
            bound = magnitude + Step(riseRate * 100.0 * dt * ramp, ref baseFraction);
        }
        previousGrip = command.GripScale;
        main = Math.Clamp(target, -bound, bound);
        if (main == target) baseFraction = 0;

        // Give the detail lane only the headroom actually available now.
        int maxDetail = Math.Min(800, (int)(limit * .08));
        int desired = Math.Clamp(command.RequestedDetail ?? command.Detail, -maxDetail, maxDetail);
        desired = Math.Clamp(desired, -limit - main, limit - main);
        int change = Step(22000 * Math.Min(.01, dt), ref detailFraction);
        detail = desired == 0 ? 0 : detail + Math.Clamp(desired - detail, -change, change);
        if (detail == desired) detailFraction = 0;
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
    internal volatile int Rpm = -1;
    internal volatile int Command;
    internal volatile RoadSettings Settings = new();

    internal void Request(bool enabled) => Interlocked.Exchange(ref pending, enabled ? 1 : -1);
    internal int TakeRequest() => Interlocked.Exchange(ref pending, 0);
}

internal sealed class ForceFeedback : IDisposable
{
    internal const int Ceiling = ForceDevice.Ceiling;
    private readonly Func<IForceDevice> open;
    private readonly Func<long> clock;
    private readonly long frequency;
    private readonly int limit;
    private readonly TextWriter log;
    private readonly FeedbackJournal? journal;
    private long lastReadEnd;
    private readonly RoadFeedback road;
    private IForceDevice? device;
    private DriveTelemetry previous;
    private long wheelTime, lastRenewal, lastStart, validSince, enabledAt;
    private int lastCommand;
    private ForceMixer mixer;
    private double angle;
    private readonly bool terminal;
    private readonly FeedbackControls? controls;
    private string Off => terminal ? Localize("FFB ВЫКЛ · 1 в терминале — включить.") : Localize("FFB выключен.");
    internal bool Requested => device != null;
    internal bool Enabled { get; private set; }
    internal string Status { get; private set; }

    internal ForceFeedback(Func<IForceDevice> open, int limit, TextWriter log, long frequency,
        bool startEnabled = true, bool terminal = true, FeedbackControls? controls = null,
        FeedbackJournal? journal = null, RoadSettings? settings = null, Func<long>? clock = null)
    {
        this.open = open;
        this.clock = clock ?? Stopwatch.GetTimestamp;
        this.limit = Math.Clamp(limit, 0, Ceiling);
        this.log = log;
        this.journal = journal;
        this.frequency = frequency;
        this.terminal = terminal;
        this.controls = controls;
        Status = Off;
        road = new RoadFeedback(frequency);
        if (settings != null) road.Settings = settings.Copy();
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
            Status = Localize("FFB ВКЛ · ожидание поездки.");
        }
        catch (Exception ex) when (ex is SharpGenException or IOException or InvalidOperationException)
        {
            Fail(ex);
        }
    }

    internal void TerminalKey(char key)
    {
        if (key is '0' or '1') SetRequested(key == '1');
        else if (road.Settings.Change(key)) Console.WriteLine(road.Settings);
    }

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint window, out uint pid);

    internal void Poll(Reading reading, long stamp, long session, uint profile, long readEnd,
        DriveTelemetry data, VehicleMotion motion, VehicleDamage damage, VehicleEngine engine, VehicleTraction traction)
    {
        ApplyControls();
        // Only the terminal consumes these keys. In-game digits remain game controls.
        if (terminal && Console.KeyAvailable) TerminalKey(Console.ReadKey(intercept: true).KeyChar);
        if (device == null) return;
        uint foreground = GetWindowThreadProcessId(GetForegroundWindow(), out var pid) == 0 ? 0 : pid;
        bool disable = GetAsyncKeyState(0x78) < 0;
        Update(data, reading, stamp, session, profile, foreground, disable,
            motion: motion, damage: damage, engine: engine, traction: traction, readEnd: readEnd);
    }

    internal void ApplyControls()
    {
        if (controls == null) return;
        road.Settings = controls.Settings;
        int request = controls.TakeRequest();
        if (request != 0) SetRequested(request > 0);
    }

    internal void Update(DriveTelemetry data, Reading wheel, long stamp, long session, uint profile,
        uint foreground, bool f9, long? timestamp = null, VehicleMotion motion = default, VehicleDamage damage = default,
        VehicleEngine engine = default, VehicleTraction traction = default, long readEnd = 0)
    {
        if (device == null) return;
        if (device.PumpMessages() || (f9 && Enabled))
        {
            Reset("F9 · " + Off);
            Release();
            return;
        }
        if (f9)
        {
            Reset(Localize("FFB ВКЛ · ожидание отпускания F9."));
            return;
        }
        long now = timestamp ?? clock();
        if (!data.Valid(now, frequency, session, profile, foreground))
        {
            Reset(data.Sequence == 0 ? Localize("FFB ВКЛ · ожидание данных игры.") :
                Localize("FFB ВКЛ · ожидание активной поездки в окне игры."));
            return;
        }
        long dt = now - lastRenewal;
        if (readEnd == 0) readEnd = now;
        if ((Enabled && (dt <= 0 || now - lastStart >= frequency / 10)) ||
            readEnd < stamp || readEnd > now || readEnd <= lastReadEnd ||
            stamp <= 0 || stamp > now || now - stamp > frequency / 10 ||
            !(Math.Abs(wheel.Steering) <= 1 && wheel.Gas is >= 0 and <= 1 && wheel.Brake is >= 0 and <= 1) ||
            (wheelTime != 0 && (stamp <= wheelTime || stamp - wheelTime > frequency / 10 ||
                                !data.Continues(previous))))
        {
            Reset(Localize("FFB ВКЛ · ожидание свежих данных поездки."));
            return;
        }

        previous = data;
        wheelTime = stamp;

        bool starting = !Enabled;
        if (starting)
        {
            Status = Localize("FFB ВКЛ · проверка связи с игрой.");
            // Require a continuous stream longer than one frame's expiry.
            if (validSince == 0) validSince = stamp;
            if (stamp - validSince < frequency * 150 / 1000) return;
        }

        // Always start at zero. Never differentiate through a gap or across an arm event.
        double rate = starting ? 0 : (wheel.Steering - angle) * frequency / (readEnd - lastReadEnd);
        lastReadEnd = readEnd;
        ForceCommand force = starting ? default :
            road.Sample(wheel.Steering, rate, data.Mps, data.Stamp, limit, motion, damage, now, engine, wheel.Gas, wheel.Brake);
        int command = 0;
        if (starting) enabledAt = now;
        else
        {
            // Open the main force envelope over 500 ms after each arm, even
            // with unlimited rise. Ordinary steering reversals never re-arm it.
            int startupLimit = (int)Math.Min(limit, (now - enabledAt) * 2.0 * limit / frequency);
            command = mixer.Mix(force, limit, (double)dt / frequency, road.Settings.RiseRate, startupLimit);
        }
        try
        {
            journal?.CheckHealth();
            if (starting) device.RegisterStopKey();
            // Keep the 100 ms hardware timeout. Update magnitude in place between
            // refreshes, restarting on gain transitions and every 40 ms.
            long before = timestamp ?? clock();
            bool Stale(long time) => time < now || time - data.Stamp > frequency / 10 || time - stamp > frequency / 10;
            if (Stale(before) || (!starting && before - lastStart >= frequency / 10))
            {
                if (starting) device.Stop(); // Release the just-registered hotkey.
                Reset(Localize("FFB ВКЛ · ожидание свежих данных поездки."));
                return;
            }
            bool restart = starting || (command == 0) != (lastCommand == 0) ||
                before - lastStart >= frequency / 25;
            int driverCommand = device.Renew(command, restart);
            long after = timestamp ?? clock();
            if (restart) lastStart = before;
            // A slow driver may return after the packet or effect expired.
            // Stop immediately on return, including on the first zero renewal.
            Enabled = true;
            if (after < before || Stale(after) || after - lastStart >= frequency / 10)
            {
                Reset(Localize("FFB ВКЛ · ожидание свежих данных поездки."));
                return;
            }
            lastCommand = command;
            lastRenewal = now;
            angle = wheel.Steering;
            if (controls != null)
            {
                controls.Rpm = engine.Valid ? (int)Math.Round(engine.Rpm) : -1;
                controls.Command = command;
            }
            Status = road.Chassis.Available ? Localize("FFB ВКЛ · Road активен, движение кузова.") :
                Localize("FFB ВКЛ · Road активен, скорость и руль.");
            if (journal == null && log == TextWriter.Null) return;
            var c = road.Chassis;
            var e = road.Effects;
            var sample = new FeedbackSample(DateTime.UtcNow, now, frequency, data, angle, limit,
                force, driverCommand, motion, damage, engine, traction, c.Available, c.Forward, c.Side,
                c.Yaw, c.LateralG, c.VerticalG, c.Contact, c.Slip, c.Target, c.Slide, c.Understeer,
                e.Hit, e.Surface, e.Flat, e.Pull, road.Engine.Vibration, road.Engine.Shift, stamp,
                readEnd, before, after, restart, rate, road.Demand, c.Confidence, c.Deficit,
                road.DetailRaw, mixer.Main, mixer.Detail, command, journal?.Dropped ?? 0);
            if (journal != null) journal.Post(sample);
            else sample.Write(log, null);
        }
        catch (Exception ex) when (ex is SharpGenException or IOException or InvalidOperationException)
        {
            Fail(ex);
        }
    }

    internal void Reset(string reason)
    {
        if (device == null) return;
        bool stop = Enabled;
        ClearState();
        Status = reason;
        if (!stop) return;
        try
        {
            device.Stop();
            journal?.Transition(clock(), reason);
            log.Flush();
        }
        catch (Exception ex) when (ex is SharpGenException or IOException or InvalidOperationException)
        {
            Fail(ex);
        }
    }

    // No I/O here. A failed renewal or stop must not bring a previous lease
    // back through a fast retry, even when telemetry has remained continuous.
    private void ClearState()
    {
        Enabled = false;
        angle = 0;
        previous = default;
        road.Reset();
        if (controls != null)
        {
            controls.Rpm = -1;
            controls.Command = 0;
        }
        wheelTime = lastReadEnd = lastRenewal = lastStart = validSince = enabledAt = 0;
        lastCommand = 0;
        mixer = default;
    }

    private void Fail(Exception ex)
    {
        ClearState();
        Status = LocalizeFormat($"FFB ВЫКЛ · {ex.Message}") + (terminal ? Localize(" 1 в терминале — повторить.") : "");
        Release();
        journal?.Transition(clock(), Status);
        Console.Error.WriteLine(Status);
    }

    private void Release()
    {
        if (controls != null)
        {
            controls.TakeRequest();
            controls.Requested = false;
            controls.Rpm = -1;
        }
        var owned = device;
        device = null;
        try { owned?.Dispose(); }
        catch (Exception ex) when (ex is SharpGenException or IOException or InvalidOperationException)
        {
            Status += LocalizeFormat($" Ошибка освобождения FFB. {ex.Message}");
            Console.Error.WriteLine(Status);
        }
    }

    public void Dispose()
    {
        if (controls != null) controls.Available = false;
        Reset(Localize("FFB выключен."));
        Release();
    }
}
