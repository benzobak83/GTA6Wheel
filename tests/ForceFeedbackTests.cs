using System.Diagnostics;
using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using Vortice.DirectInput;
using Xunit;

namespace GTA6Wheel.Tests;

public class ForceFeedbackTests
{
    private static readonly Guid T300 = Guid.Parse("b66e044f-0000-0000-0000-504944564944");

    private delegate int SimpleCall(nint self);
    private delegate int SetCall(nint self, nint pointer, int flags);
    private delegate int CreateCall(nint self, nint guid, nint parameters, nint result, nint outer);

    [DllImport("user32.dll")]
    private static extern bool PostMessageW(nint hwnd, uint message, nuint wParam, nint lParam);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ActualVorticeAdapterUsesFiniteRenewalsAndRestoresOrdinaryAccess(bool deny)
    {
        // Stand in for IDirectInputDevice8W and IDirectInputEffect at the COM
        // boundary. No DirectInput enumeration, real device or driver involved.
        nint wheel = Marshal.AllocHGlobal(34 * IntPtr.Size);
        nint effect = Marshal.AllocHGlobal(14 * IntPtr.Size);
        Marshal.WriteIntPtr(wheel, wheel + IntPtr.Size);
        Marshal.WriteIntPtr(effect, effect + IntPtr.Size);
        var callbacks = new List<Delegate>();
        void Slot(nint obj, int index, Delegate callback)
        {
            callbacks.Add(callback);
            Marshal.WriteIntPtr(obj, (index + 1) * IntPtr.Size, Marshal.GetFunctionPointerForDelegate(callback));
        }
        var levels = new List<int>();
        var updates = new List<(int duration, int gain, int force, int flags)>();
        int acquired = 0, stops = 0, unloaded = 0;
        nint window = 0;
        const int error = unchecked((int)0x80070005);
        Slot(wheel, 2, (SimpleCall)(_ => 0));
        Slot(wheel, 7, (SimpleCall)(_ => { acquired++; return 0; }));
        Slot(wheel, 8, (SimpleCall)(_ => 0));
        Slot(wheel, 13, (SetCall)((_, hwnd, flags) =>
        {
            levels.Add(flags);
            window = hwnd;
            return (deny && levels.Count == 1) || hwnd == 0 ? error : 0;
        }));
        Slot(wheel, 18, (CreateCall)((_, guid, p, result, _) =>
        {
            if (Marshal.PtrToStructure<Guid>(guid) != EffectGuid.ConstantForce ||
                Marshal.ReadInt32(p, 0) != 80 || Marshal.ReadInt32(p, 28) != 1 ||
                Marshal.ReadInt32(Marshal.ReadIntPtr(p, 32)) != (int)JoystickOffset.X ||
                Marshal.ReadInt32(p, 8) != 100_000 || Marshal.ReadInt32(p, 16) != 0)
                return error;
            Marshal.WriteIntPtr(result, effect);
            return 0;
        }));
        Slot(effect, 2, (SimpleCall)(_ => 0));
        Slot(effect, 6, (SetCall)((_, p, flags) =>
        {
            updates.Add((Marshal.ReadInt32(p, 8), Marshal.ReadInt32(p, 16),
                Marshal.ReadInt32(Marshal.ReadIntPtr(p, 64)), flags));
            return updates.Count > 6 ? error : 0;
        }));
        Slot(effect, 8, (SimpleCall)(_ => { stops++; return 0; }));
        Slot(effect, 11, (SimpleCall)(_ => { unloaded++; return 0; }));
        try
        {
            using var input = new IDirectInputDevice8(wheel);
            int polarity = DirectInputWheel.ForcePolarity(T300, 0, 65535);
            if (deny)
                Assert.Throws<SharpGen.Runtime.SharpGenException>(() => new ForceDevice(input, 1, polarity));
            else
            {
                using var driver = new ForceDevice(input, 1, polarity);
                // Queue a synthetic WM_HOTKEY directly. Never register a real shortcut.
                Assert.True(PostMessageW(window, 0x0312, 9, 0x780000));
                Assert.True(driver.PumpMessages());
                Assert.False(driver.PumpMessages());
                Assert.Throws<InvalidOperationException>(() => driver.Renew(10_001, true));
                Assert.Throws<InvalidOperationException>(() => driver.Renew(-10_001, true));
                driver.Renew(0, true);
                driver.Renew(-100, true);
                driver.Renew(-10_000, false);
                driver.Renew(10_000, true);
                Assert.Equal((100_000, 0, 0, 0x20000105), updates[0]);
                Assert.Equal((100_000, 10_000, 100, 0x20000105), updates[1]);
                Assert.Equal((100_000, 10_000, 10_000, 0x40000100), updates[2]);
                Assert.Equal((100_000, 10_000, -10_000, 0x20000105), updates[3]);
                // Replay both stationary stops from the 540 degree drive.
                // The old magnitudes (-2940 at right, +2940 at left) pushed outward.
                foreach (int side in new[] { -1, 1 })
                {
                    int torque = RoadSample(side, 0, 0, 5000).Final;
                    Assert.True(torque * side < 0);
                    Assert.Equal(-torque, driver.Renew(torque, false));
                    Assert.Equal(-torque, updates.Last().force);
                }
                Assert.Throws<SharpGen.Runtime.SharpGenException>(() => driver.Renew(50, true));
            }
            Assert.Equal(new[] { 9, 10 }, levels); // background exclusive, then nonexclusive
            Assert.Equal(deny ? 1 : 2, acquired);
            Assert.Equal(deny ? 0 : 1, stops);
            Assert.Equal(stops, unloaded);
        }
        finally
        {
            GC.KeepAlive(callbacks);
            Marshal.FreeHGlobal(wheel);
            Marshal.FreeHGlobal(effect);
        }
    }

    private sealed class Motor : IForceDevice
    {
        public int Stops, Calls, Last;
        public long Now, Expires;
        public bool FailStop, FailRenew, Disposed;
        public bool Registered, QueuedTap, DenyKey;
        public Action? OnRegister, OnRenew;
        public int Output => Now < Expires ? Last : 0;

        public void RegisterStopKey()
        {
            Assert.False(Registered);
            if (DenyKey) throw new IOException("F9");
            Registered = true;
            OnRegister?.Invoke();
        }

        public bool PumpMessages()
        {
            bool tapped = QueuedTap;
            QueuedTap = false;
            return tapped;
        }

        public int Renew(int command, bool restart)
        {
            Assert.False(Disposed);
            Assert.True(Registered);
            if (FailRenew) throw new IOException("renew");
            Calls++;
            Last = command;
            OnRenew?.Invoke();
            if (restart) Expires = Now + ForceDevice.InitialParameters().Duration / 1000;
            return command;
        }

        public void Stop()
        {
            Stops++;
            Registered = false;
            if (FailStop) throw new IOException("stop");
            Expires = 0;
        }

        public void Dispose() { Disposed = true; Registered = false; }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void LateRegistrationOrDriverCallCannotExtendAStaleLease(bool onRegister)
    {
        var motor = new Motor();
        using var feedback = new ForceFeedback(() => motor, 7500, TextWriter.Null, 1000,
            terminal: false, clock: () => motor.Now);
        void Tick(int t)
        {
            motor.Now = t;
            var frame = new DriveTelemetry((ulong)t * 2, DriveTelemetry.Protocol, 1, 500,
                60, 900, t, 1000, (uint)t, 55, 20, 1, 77);
            feedback.Update(frame, new(.25, 0, 0), t, 60, 55, 77, false);
        }
        if (onRegister) motor.OnRegister = () => motor.Now += 101;
        for (int t = 1000; t <= 1150; t += 5) Tick(t);
        if (!onRegister)
        {
            Assert.True(feedback.Enabled);
            motor.OnRenew = () => motor.Now += 101;
            Tick(1155);
        }
        Assert.False(feedback.Enabled);
        Assert.False(motor.Registered);
        Assert.Equal(onRegister ? 0 : 2, motor.Calls);
        Assert.Equal(1, motor.Stops);
    }

    [Fact]
    public void JournalKeepsLegacyColumnsAndRecordsTheActualCommandAndStop()
    {
        var temp = Directory.CreateTempSubdirectory();
        try
        {
            var motor = new Motor();
            var controls = new FeedbackControls();
            string path = Path.Combine(temp.FullName, "force-road-test.csv");
            using (var journal = new FeedbackJournal(path))
            using (var feedback = new ForceFeedback(() => motor, 7500, TextWriter.Null, 1000,
                terminal: false, controls: controls, journal: journal))
            {
                for (int i = 0; i <= 70; i++)
                {
                    long now = motor.Now = 1000 + i * 5;
                    var data = new DriveTelemetry((ulong)(2 + i * 2), DriveTelemetry.Protocol, 1, 500,
                        60, 900, now, 1000, (uint)i + 1, 55, 20, 1, 77);
                    feedback.Update(data, new(.25, 0, 0), now - 2, 60, 55, 77, i == 70, now, readEnd: now - 1);
                    Assert.Equal(motor.Output, controls.Command);
                }
                Assert.False(feedback.Requested);
                Assert.Equal(0, journal.Dropped);
            }
            var legacy = File.ReadAllLines(path);
            var diag = File.ReadAllLines(Path.Combine(temp.FullName, "diagnostics-v1-force-road-test.csv"));
            Assert.All(legacy, line => Assert.Equal(46, line.Split(',').Length));
            Assert.Equal(legacy.Length + 1, diag.Length);
            Assert.All(diag, line => Assert.Equal(27, line.Split(',').Length));
            Assert.EndsWith(",kickback", diag[0]);
            var row = diag[^2].Split(',');
            Assert.Equal("sample", row[0]);
            Assert.Equal("1343", row[2]);
            Assert.Equal("1344", row[3]);
            Assert.Equal("1345", row[6]);
            Assert.Equal(legacy[^1].Split(',')[12], row[23]);
            Assert.Equal("-1950", row[23]); // 195 ms at the default 100%/s, below the activation cap.
            Assert.True(int.Parse(row[19]) < int.Parse(row[23]));
            Assert.StartsWith("stop,", diag[^1]);
            Assert.Contains("F9", diag[^1]);
        }
        finally { temp.Delete(true); }
    }

    private sealed class Rig
    {
        public readonly Motor Motor = new() { Now = 1000 };
        public readonly StringWriter Log = new();
        public readonly ForceFeedback Feedback;
        public DriveTelemetry Data = new(2, DriveTelemetry.Protocol, 1, 500, 60, 900, 1000, 1000,
            1, 55, 10, 1, 77);
        public int Opens;
        public Rig(int limit = 1000, bool startEnabled = true, FeedbackControls? controls = null) =>
            Feedback = new(() => { Opens++; Motor.Disposed = false; return Motor; }, limit, Log, 1000,
                startEnabled, terminal: controls == null, controls: controls);

        public void Tick(bool f9 = false, double x = 0, double gas = 0,
            double brake = 0, int elapsed = 5, bool frozen = false, long? stamp = null, uint foreground = 77,
            VehicleMotion motion = default, VehicleDamage damage = default, VehicleEngine engine = default)
        {
            Motor.Now += elapsed;
            if (!frozen) Data = Data with { Sequence = Data.Sequence + 2, Stamp = Motor.Now, Frame = Data.Frame + 1 };
            Feedback.Update(Data, new(x, gas, brake), stamp ?? Motor.Now,
                60, 55, foreground, f9, Motor.Now, motion, damage, engine);
        }

        public void WaitForAutoStart()
        {
            Tick();
            for (int i = 0; i < 3; i++) Tick(elapsed: 50);
        }

        public void Arm()
        {
            WaitForAutoStart();
            Assert.True(Feedback.Enabled);
            Assert.Equal(0, Motor.Output);
            Tick(x: .1);
            Tick(x: .1);
            Assert.True(Motor.Output < 0);
        }
    }

    [Fact]
    public void WindowChangesRoadSettingsAndRequiresExplicitRestartAfterF9()
    {
        var controls = new FeedbackControls();
        var rig = new Rig(controls: controls);
        using var feedback = rig.Feedback;
        Assert.True(controls.Available);
        Assert.True(controls.Requested);
        feedback.ApplyControls();
        rig.Arm();
        controls.Settings = new RoadSettings { Main = 0, Damping = 0 };
        feedback.ApplyControls();
        rig.Tick(x: .1);
        Assert.Equal(0, rig.Motor.Output);
        rig.Tick(f9: true);
        Assert.False(controls.Requested);
        feedback.ApplyControls();
        rig.WaitForAutoStart();
        Assert.False(feedback.Enabled);
        controls.Request(true);
        feedback.ApplyControls();
        rig.WaitForAutoStart();
        Assert.True(feedback.Enabled);
        controls.Request(false);
        feedback.ApplyControls();
        Assert.False(feedback.Enabled);
        Assert.True(rig.Motor.Disposed);
    }

    private static ForceCommand RoadSample(double steering, double rate, double kph, int limit) =>
        new RoadFeedback(1000).Sample(steering, rate, kph / 3.6, 1, limit);

    [Theory]
    [InlineData(-1)]
    [InlineData(1)]
    public void T300TorqueOpposesDisplacementAndMotionWithEitherAxisOrder(int side)
    {
        int polarity = DirectInputWheel.ForcePolarity(T300, 0, 65535);
        Assert.Equal(-1, polarity);
        Assert.Equal(1, DirectInputWheel.ForcePolarity(T300, 65535, 0));
        Assert.Equal(1, DirectInputWheel.ForcePolarity(Guid.Empty, 0, 65535));
        foreach (int speed in new[] { 0, 10, 60 })
        {
            var stationary = RoadSample(side * .25, 0, speed, 5000);
            var crossing = RoadSample(0, side, speed, 5000);
            Assert.True(polarity * stationary.Final * side > 0);
            Assert.True(polarity * crossing.Final * side > 0);
            Assert.Equal(0, RoadSample(0, 0, speed, 5000).Final);
        }
    }

    [Theory]
    [InlineData(-.0201)]
    [InlineData(.0201)]
    public void SmallestOffsetsStillDistinguishTheTwoSpeeds(double x)
    {
        double low = RoadSample(x, 0, 10, 1000).Centering;
        double high = RoadSample(x, 0, 60, 1000).Centering;
        Assert.True(low * x < 0 && high * x < 0 && Math.Abs(low) < Math.Abs(high));
        Assert.Equal(0, RoadSample(Math.Sign(x) * .0199, 0, 60, 1000).Final);
    }

    [Theory]
    [InlineData(-.1)]
    [InlineData(.1)]
    public void PhysicalCenteringSpeedDampingAndSaturation(double x)
    {
        for (int pair = 0; pair < 3; pair++)
        {
            var low = RoadSample(x, 0, 10, 1000);
            var high = RoadSample(x, 0, 60, 1000);
            Assert.True(low.Final * x < 0 && high.Final * x < 0);
            Assert.True(Math.Abs(high.Final) > Math.Abs(low.Final));
            Assert.Equal(0, low.Damping);
        }
        Assert.Equal(0, RoadSample(Math.Sign(x) * .02, 0, 60, 1000).Final);
        var moving = RoadSample(x, x * 10, 10, 1000);
        Assert.True(moving.Damping * x < 0);
        foreach (int limit in new[] { 0, 50, 1000, 9999, 10_001 })
        {
            var command = RoadSample(x, x * 1000, 100, limit);
            Assert.InRange(Math.Abs(command.Final), 0, Math.Min(limit, 10_000));
        }
    }

    [Theory]
    [InlineData(null, 0)]
    [InlineData("", 7500)]
    [InlineData(" вКЛ ", 7500)]
    [InlineData("on", 7500)]
    [InlineData("ВЫКЛ", 0)]
    [InlineData("OFF", 0)]
    [InlineData("0", 0)]
    [InlineData("1", 100)]
    [InlineData("10", 1000)]
    [InlineData("11", 1100)]
    [InlineData("50", 5000)]
    [InlineData("51", 5100)]
    [InlineData("75", 7500)]
    [InlineData("100", 10000)]
    [InlineData("100%", 10000)]
    [InlineData("101", 0)]
    [InlineData("100%%", 0)]
    [InlineData("-1", 0)]
    [InlineData("NaN", 0)]
    public void TerminalDefaultsOnWithExplicitOffAndNoForceOnBadInput(string? reply, int expected)
    {
        Assert.Equal(expected, Program.ChooseLimit(_ => reply));
        var rig = new Rig(0);
        rig.WaitForAutoStart();
        rig.Feedback.TerminalKey('1');
        Assert.Equal(0, rig.Motor.Calls);
        Assert.Equal(0, rig.Opens);
    }

    [Theory]
    [InlineData(5000)]
    [InlineData(7500)]
    [InlineData(10000)]
    public void HighLimitRampsInBothDirectionsAndStopsImmediately(int limit)
    {
        foreach (int side in new[] { -1, 1 })
        {
            // A fast driving ramp isolates the independent 500 ms activation cap.
            var rig = new Rig(limit, controls: new() { Settings = new() { RiseRate = 1000 } });
            rig.Feedback.ApplyControls();
            rig.WaitForAutoStart();
            Assert.True(rig.Feedback.Enabled);
            Assert.Equal(0, rig.Motor.Output);
            int steady = Math.Abs(RoadSample(side, 0, 36, limit).Final);
            if (limit == 10_000) Assert.True(steady > 5000);
            for (int i = 1; i <= 50; i++)
            {
                rig.Tick(x: side, elapsed: 10);
                Assert.Equal(-side * Math.Min(i * limit / 50, steady), rig.Motor.Output);
            }
            rig.Tick(x: -side);
            Assert.Equal(0, rig.Motor.Output);
            rig.Tick(x: -side);
            Assert.Equal(500, side * rig.Motor.Output);
            rig.Tick(f9: true);
            Assert.Equal(0, rig.Motor.Output);
            Assert.False(rig.Feedback.Enabled);
        }
    }

    [Fact]
    public void LiveRiseRateChangesBypassOnlyTheDrivingRampAndRearmAfterFocusLoss()
    {
        var controls = new FeedbackControls();
        var rig = new Rig(10000, controls: controls);
        using var feedback = rig.Feedback;
        rig.WaitForAutoStart();
        for (int i = 0; i < 50; i++) rig.Tick(elapsed: 10);
        controls.Settings = new() { RiseRate = 250 };
        feedback.ApplyControls();
        rig.Tick(x: 1, elapsed: 4);
        Assert.Equal(-100, rig.Motor.Output);
        controls.Settings = new() { RiseRate = 0 };
        feedback.ApplyControls();
        rig.Tick(x: 1, elapsed: 4);
        Assert.Equal(RoadSample(1, 0, 36, 10000).Final, rig.Motor.Output);
        rig.Tick(x: -1);
        Assert.Equal(0, rig.Motor.Output);
        rig.Tick(x: -1);
        Assert.Equal(RoadSample(-1, 0, 36, 10000).Final, rig.Motor.Output);
        rig.Tick(foreground: 0);
        Assert.Equal(0, rig.Motor.Output);
        rig.WaitForAutoStart();
        rig.Tick(x: 1, elapsed: 10);
        Assert.Equal(-200, rig.Motor.Output);
        rig.Tick(f9: true);
        Assert.Equal(0, rig.Motor.Output);
    }

    [Fact]
    public void HighwayWeightBoostsSmallCorrectionsAndDampingWithoutPullingAtCenter()
    {
        static ForceCommand At(double kph, double x, double rate) =>
            new RoadFeedback(1000).Sample(x, rate, kph / 3.6, 1, 10000);
        Assert.True(-At(110, .06, 0).Centering > 2500);
        Assert.True(-At(110, .06, 0).Centering > -At(70, .06, 0).Centering);
        // 30 km/h still has a small parking-scrub contribution.
        Assert.InRange(At(110, 0, 1).Damping / At(30, 0, 1).Damping, 1.85, 2.0);
        Assert.Equal(0, At(160, 0, 0).Final);
        Assert.Equal(-At(120, .06, .5).Final, At(120, -.06, -.5).Final);
    }

    [Fact]
    public void RoadFeedbackResistsParkingMotionAndEasesAtHighCorneringDemand()
    {
        static ForceCommand Sample(double x, double rate, double mps) =>
            new RoadFeedback(1000).Sample(x, rate, mps, 1, 2500);
        Assert.Equal(0, Sample(0, 0, 30).Final);
        Assert.InRange(Math.Abs(Sample(1, 0, 0).Final), 0, 65);
        Assert.True(Math.Abs(Sample(0, 1, 0).Damping) > Math.Abs(Sample(0, 1, 25).Damping));
        Assert.True(Math.Abs(Sample(.1, 0, 30).Final) > Math.Abs(Sample(.1, 0, 17).Final));
        Assert.True(Math.Abs(Sample(.3, 0, 25).Final) < Math.Abs(Sample(.2, 0, 25).Final));
        foreach (double speed in new double[] { 0, 3, 10, 20, 40, 100 })
        foreach (double pos in new double[] { .03, .1, .2, .5, 1 })
        foreach (double rate in new double[] { 0, .1, 1, 40 })
        {
            var right = Sample(pos, rate, speed);
            Assert.True(right.Centering < 0 && right.Damping <= 0);
            Assert.InRange(right.Final, -2500, 0);
            Assert.Equal(-right.Final, Sample(-pos, -rate, speed).Final);
        }
    }

    [Fact]
    public void RoadLoadUsesDistinctGameFramesAndClearsAfterResetOrSpeedJump()
    {
        var road = new RoadFeedback(1000);
        var baseline = road.Sample(.12, 0, 15, 1000, 2500);
        road.Reset();
        road.Sample(.12, 0, 15.35, 1000, 2500);
        var braking = road.Sample(.12, 0, 15, 1050, 2500);
        Assert.True(braking.Centering < baseline.Centering);
        Assert.Equal(braking, road.Sample(.12, 0, 15, 1050, 2500));
        road.Reset();
        Assert.Equal(baseline, road.Sample(.12, 0, 15, 1070, 2500));
        road.Sample(.12, 0, 14.65, 1100, 2500);
        Assert.True(road.Sample(.12, 0, 15, 1150, 2500).Centering > baseline.Centering);
        road.Sample(.12, 0, 50, 1160, 2500);
        Assert.Equal(baseline, road.Sample(.12, 0, 15, 1170, 2500));
        Assert.Equal(0, road.Sample(1, 10, 15, 1180, 0).Final);
    }

    [Fact]
    public void InPlaceUpdatesDoNotExtendHardwareTimeout()
    {
        var rig = new Rig(5000);
        rig.Arm();
        long expiry = rig.Motor.Expires;
        rig.Tick(x: .15, elapsed: 30);
        Assert.Equal(expiry, rig.Motor.Expires);
        rig.Tick(x: .16, elapsed: 65);
        Assert.False(rig.Feedback.Enabled);
        Assert.Equal(0, rig.Motor.Output);
    }

    [Fact]
    public void QueuedF9TapStopsBeforeRenewalAndReleasesShortcut()
    {
        var rig = new Rig();
        rig.Tick();
        Assert.False(rig.Motor.Registered);
        rig.Arm();
        Assert.True(rig.Motor.Registered);
        int calls = rig.Motor.Calls;
        rig.Motor.QueuedTap = true;
        rig.Tick(f9: false, elapsed: 40);
        Assert.False(rig.Feedback.Enabled);
        Assert.False(rig.Motor.Registered);
        Assert.Equal(calls, rig.Motor.Calls);
        Assert.Equal(1, rig.Motor.Stops);
        rig.WaitForAutoStart();
        Assert.False(rig.Feedback.Enabled);
        rig.Feedback.TerminalKey('1');
        rig.Arm();
        rig.Feedback.Dispose();
        Assert.False(rig.Motor.Registered);
    }

    [Fact]
    public void UnavailableF9BlocksFirstRenewal()
    {
        var rig = new Rig();
        rig.Motor.DenyKey = true;
        rig.WaitForAutoStart();
        Assert.False(rig.Feedback.Enabled);
        Assert.True(rig.Motor.Disposed);
        Assert.Equal(0, rig.Motor.Calls);
        Assert.Contains("F9", rig.Feedback.Status);
    }

    [Theory]
    [InlineData(100)]
    [InlineData(103)]
    public void SlowPollCannotRearmExpiredEffectWithFreshTelemetry(int elapsed)
    {
        var rig = new Rig();
        rig.Arm();
        long start = rig.Motor.Now;
        int calls = rig.Motor.Calls;
        rig.Data = rig.Data with { Sequence = rig.Data.Sequence + 2, Frame = rig.Data.Frame + 1, Stamp = start + 90 };
        rig.Tick(elapsed: elapsed, frozen: true, stamp: start + 4);
        Assert.Equal(calls, rig.Motor.Calls);
        Assert.False(rig.Feedback.Enabled);
        Assert.False(rig.Motor.Registered);
        rig.Tick();
        Assert.False(rig.Feedback.Enabled);
    }

    [Fact]
    public void CompletedWheelReadDeterminesDampingDespiteDelayedProcessing()
    {
        var rig = new Rig();
        using var feedback = rig.Feedback;
        rig.Arm();
        long start = rig.Motor.Now;
        var frame = rig.Data with { Sequence = rig.Data.Sequence + 2, Frame = rig.Data.Frame + 1, Stamp = start + 4 };
        feedback.Update(frame, new(.104, 0, 0), start + 3, 60, 55, 77, false, start + 20, readEnd: start + 4);
        var row = rig.Log.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries).Last();
        var expected = RoadSample(.104, 1, 36, 1000);
        Assert.Equal(FormattableString.Invariant($"{expected.Damping:F3}"), row.Split(',')[11]);
        feedback.Update(frame, new(.105, 0, 0), start + 4, 60, 55, 77, false, start + 21, readEnd: start + 4);
        Assert.False(feedback.Enabled);
        Assert.Equal(0, rig.Motor.Output);
    }

    [Fact]
    public void DampingUsesProcessingIntervalEvenWhenReadStartedEarlier()
    {
        var rig = new Rig();
        rig.Arm();
        rig.Tick(x: .12, elapsed: 40, stamp: rig.Motor.Now + 4);
        string row = rig.Log.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries).Last();
        var expected = RoadSample(.12, (.12 - .1) / .04, 36, 1000);
        Assert.Equal(FormattableString.Invariant($"{expected.Damping:F3}"), row.Split(',')[11]);
    }

    [Fact]
    public void AutoStartRequiresFreshFramesButNotCenterOrReleasedPedals()
    {
        var rig = new Rig();
        for (int i = 0; i < 5; i++) rig.Tick(foreground: 0, elapsed: 50);
        rig.Tick(x: -.8, gas: .7);
        rig.Tick(x: -.8, gas: .7, elapsed: 75);
        rig.Tick(x: -.8, gas: .7, elapsed: 74);
        Assert.Equal(0, rig.Motor.Calls);
        rig.Tick(x: -.8, gas: .7, elapsed: 1);
        Assert.True(rig.Feedback.Enabled);
        Assert.Equal(0, rig.Motor.Output);
        Assert.Equal(1, rig.Motor.Calls);
        rig.Tick(x: -.8, gas: .7, elapsed: 10);
        Assert.Equal(20, rig.Motor.Output);
    }

    [Fact]
    public void AutoResumesAfterFocusLossAndNewVehicleWithWheelTurned()
    {
        var rig = new Rig(5000);
        rig.Arm();
        rig.Tick(foreground: 0);
        Assert.Equal(0, rig.Motor.Output);
        for (int i = 0; i < 6; i++) rig.Tick(x: .25, brake: .6, elapsed: 50);
        Assert.True(rig.Feedback.Enabled);
        Assert.True(rig.Motor.Output < 0);
        rig.Data = rig.Data with { Trip = rig.Data.Trip + 1 };
        rig.Tick();
        Assert.Equal(0, rig.Motor.Output);
        for (int i = 0; i < 5; i++) rig.Tick(x: -.3, gas: .4, elapsed: 50);
        Assert.True(rig.Motor.Output > 0);
        rig.Data = rig.Data with { Active = 0 };
        rig.WaitForAutoStart();
        Assert.False(rig.Feedback.Enabled);
        rig.Data = rig.Data with { Active = 1 };
        rig.Arm();
    }

    [Fact]
    public void TerminalSwitchStartsOffWithoutDeviceAndAcceptsThreePercentOffset()
    {
        var rig = new Rig(Program.DefaultLimit, startEnabled: false);
        rig.WaitForAutoStart();
        Assert.False(rig.Feedback.Requested);
        Assert.Equal(0, rig.Opens);
        rig.Feedback.TerminalKey('1');
        rig.Feedback.TerminalKey('1');
        Assert.Equal(1, rig.Opens);
        for (int i = 0; i < 4; i++) rig.Tick(x: .030, elapsed: 50);
        Assert.True(rig.Feedback.Enabled);
        Assert.Equal(0, rig.Motor.Output);
        rig.Tick(x: .1);
        Assert.True(rig.Motor.Output < 0);
        rig.Feedback.TerminalKey('0');
        rig.Feedback.TerminalKey('0');
        Assert.False(rig.Feedback.Enabled);
        Assert.True(rig.Motor.Disposed);
        Assert.Equal(0, rig.Motor.Output);
        Assert.Equal(1, rig.Motor.Stops);
        rig.WaitForAutoStart();
        Assert.False(rig.Feedback.Requested);
        rig.Feedback.TerminalKey('1');
        rig.Arm();
        Assert.Equal(2, rig.Opens);
    }

    [Fact]
    public void BackgroundF9DoesNotSilentlyTurnOffAutomaticModeBeforeDriving()
    {
        var rig = new Rig();
        rig.Tick(foreground: 0, f9: true);
        for (int i = 0; i < 6; i++) rig.Tick(f9: true, elapsed: 50);
        Assert.True(rig.Feedback.Requested);
        Assert.Equal(0, rig.Motor.Calls);
        rig.Arm();
    }

    [Fact]
    public void ManualStopSurvivesPauseAndTerminalCanEnableOutsideTheGame()
    {
        var rig = new Rig();
        rig.Arm();
        rig.Tick(f9: true);
        Assert.False(rig.Feedback.Enabled);
        Assert.Equal(1, rig.Motor.Stops);
        rig.Tick(foreground: 0);
        Assert.False(rig.Feedback.Requested);
        Assert.Contains("ВЫКЛ", rig.Feedback.Status);
        rig.WaitForAutoStart();
        rig.Feedback.TerminalKey('x');
        rig.WaitForAutoStart();
        Assert.False(rig.Feedback.Enabled);
        rig.Feedback.TerminalKey('1');
        rig.Tick(foreground: 0, x: .1);
        Assert.True(rig.Feedback.Requested);
        Assert.False(rig.Feedback.Enabled);
        rig.Arm();
        rig.Feedback.Dispose();
        Assert.True(rig.Motor.Disposed);
        Assert.Equal(2, rig.Motor.Stops);
    }

    [Fact]
    public void RevokeOnBadOrInterruptedPublication()
    {
        Func<DriveTelemetry, DriveTelemetry>[] corruptions = [
            t => default, t => t with { Sequence = 1 }, t => t with { Sequence = 0 },
            t => t with { Sequence = t.Sequence - 2 }, t => t with { Version = 2 },
            t => t with { Magic = 0 }, t => t with { Game = 501 }, t => t with { Trip = 905 },
            t => t with { Bridge = 59 }, t => t with { Active = 0 }, t => t with { Active = 2 },
            t => t with { Profile = 1 }, t => t with { Pid = 78 }, t => t with { Frequency = 2000 },
            t => t with { Mps = float.NaN }, t => t with { Mps = float.PositiveInfinity },
            t => t with { Mps = -1 }, t => t with { Stamp = t.Stamp + 6 },
            t => t with { Stamp = t.Stamp - 101 }, t => t with { Frame = t.Frame - 1 },
            t => t with { Sequence = t.Sequence + 2, Stamp = t.Stamp + 5 }, // stale frame restamped
            t => t with { Frame = t.Frame + 1, Stamp = t.Stamp + 5 } // reused sequence
        ];
        foreach (var corrupt in corruptions)
        {
            var rig = new Rig();
            rig.Arm();
            var valid = rig.Data;
            rig.Data = corrupt(valid);
            rig.Tick(frozen: true);
            Assert.Equal(1, rig.Motor.Stops);
            Assert.Equal(0, rig.Motor.Output);
            rig.Data = valid;
            rig.Tick();
            Assert.False(rig.Feedback.Enabled);
            rig.Arm();
        }
    }

    [Fact]
    public void IndependentWatchdogAndWheelFailures()
    {
        var rig = new Rig();
        rig.Arm();
        rig.Tick(x: .1, frozen: true, elapsed: 50);
        rig.Tick(x: .1, frozen: true, elapsed: 50);
        Assert.True(rig.Feedback.Enabled);
        rig.Tick(x: .1, frozen: true, elapsed: 1);
        Assert.Equal(0, rig.Motor.Output);
        rig.Arm();
        rig.Tick(elapsed: 101);
        Assert.False(rig.Feedback.Enabled);
        rig.Arm();
        rig.Tick(stamp: rig.Motor.Now - 101);
        Assert.False(rig.Feedback.Enabled);
        rig.Arm();
        rig.Tick(x: double.NaN);
        Assert.False(rig.Feedback.Enabled);
        rig.Arm();
        rig.Tick(foreground: 88);
        Assert.False(rig.Feedback.Enabled);
        rig.Arm();
        rig.Feedback.Reset("USB");
        Assert.Equal(6, rig.Motor.Stops);
        rig.Tick();
        Assert.False(rig.Feedback.Enabled);
    }

    [Fact]
    public void FiniteSingleAxisEffectExpiresDuringCompleteProcessStall()
    {
        var p = ForceDevice.InitialParameters();
        Assert.Equal(100_000, p.Duration);
        Assert.Equal(0, p.Gain);
        Assert.Equal(0, Assert.IsType<ConstantForce>(p.Parameters).Magnitude);
        Assert.Equal((int)JoystickOffset.X, Assert.Single(p.Axes));
        Assert.Equal(0, Assert.Single(p.Directions));
        Assert.Equal(-1, p.TriggerButton);
        var rig = new Rig();
        rig.Arm();
        rig.Motor.Now = rig.Motor.Expires - 1;
        Assert.NotEqual(0, rig.Motor.Output);
        rig.Motor.Now += 1;
        Assert.Equal(0, rig.Motor.Output);
        Assert.Equal(0, rig.Motor.Stops);
        rig.Motor.Now += 50;
        Assert.Equal(0, rig.Motor.Output);
        rig.Tick();
        Assert.False(rig.Feedback.Enabled);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void FailedRenewOrStopRetiresTheDevice(bool stop)
    {
        var rig = new Rig();
        rig.Arm();
        rig.Motor.FailStop = stop;
        rig.Motor.FailRenew = !stop;
        rig.Tick(f9: stop);
        Assert.True(rig.Motor.Disposed);
        Assert.False(rig.Feedback.Enabled);
        Assert.Contains(stop ? "stop" : "renew", rig.Feedback.Status);
        rig.Tick();
        rig.Tick();
        Assert.False(rig.Feedback.Enabled);
    }

    [Fact]
    public void DiagnosticsReportPhysicalAngleAndLimitedCommand()
    {
        var rig = new Rig(100);
        rig.Arm();
        rig.Tick(x: .1, elapsed: 40);
        rig.Tick(x: .1, elapsed: 40);
        var rows = rig.Log.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(5, rows.Length);
        var columns = rows.Last().Split(',');
        Assert.Equal(46, columns.Length);
        Assert.Equal("-1.00000", columns[44]);
        Assert.Equal("0.00000", columns[45]);
        Assert.Equal("-1.0", columns[41]);
        Assert.True(DateTime.TryParse(columns[0], out _));
        Assert.Equal("36.0000", columns[8]);
        Assert.Equal("0.100000", columns[9]);
        Assert.StartsWith("-", columns[10]);
        Assert.Equal(RoadSample(.1, 0, 36, 100).Final.ToString(), columns[12]);
        Assert.Equal("100", columns[13]);
        Assert.Equal("0.000", columns[14]);
        Assert.Equal(columns[12], columns[15]);
    }

    [Fact]
    public void RoadSteersIntoASustainedSlideOnlyWithFreshGameFramesAndStopsOnF9()
    {
        var rig = new Rig(2500);
        rig.WaitForAutoStart();
        var m = new VehicleMotion(VehicleMotion.Protocol, 0, 1, 0, 3, 9.539392f, 0, 1);
        for (int i = 0; i < 30; i++) rig.Tick(elapsed: 20, motion: m);
        Assert.InRange(rig.Motor.Output, 810, 880);
        Assert.Contains("кузова", rig.Feedback.Status);
        var row = rig.Log.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries).Last().Split(',');
        Assert.Equal(46, row.Length);
        Assert.Equal("-1", row[33]);
        Assert.Equal("-1", row[35]);
        Assert.Equal("1", row[16]);
        Assert.Equal("3.0000", row[18]);
        Assert.Equal("3", row[29]);
        Assert.Equal("1", row[32]);
        rig.Tick(f9: true, motion: m);
        Assert.Equal(0, rig.Motor.Output);
        rig.WaitForAutoStart();
        Assert.False(rig.Feedback.Enabled);
        rig.Feedback.TerminalKey('1');
        rig.WaitForAutoStart();
        Assert.Equal(0, rig.Motor.Output);
        Assert.Contains("скорость", rig.Feedback.Status);
    }

    [Fact]
    public void PauseAndEmergencyStopCancelImpactAndFlatWithoutReplayingOnReturn()
    {
        var rig = new Rig(10000);
        rig.Arm();
        var m = new VehicleMotion(VehicleMotion.Protocol, 0, 1, 0, 0, 10, 0, 1);
        var damage = new VehicleDamage(VehicleDamage.Protocol, 0, 1, 0);
        rig.Tick(motion: m, damage: damage);
        rig.Data = rig.Data with { Mps = 7 };
        m = m with { Vy = 7 };
        damage = damage with { Health = .8f, Collision = 1, Tyres = 2 };
        for (int i = 0; i < 6; i++) rig.Tick(motion: m, damage: damage);
        Assert.True(rig.Motor.Output > 0);
        rig.Tick(foreground: 0, motion: m, damage: damage);
        Assert.Equal(0, rig.Motor.Output);
        rig.WaitForAutoStart();
        rig.Tick(motion: m);
        Assert.Equal(0, rig.Motor.Output);
        rig.Tick(motion: m, damage: damage);
        Assert.NotEqual(0, rig.Motor.Output);
        rig.Tick(f9: true, motion: m, damage: damage);
        Assert.Equal(0, rig.Motor.Output);
        Assert.False(rig.Feedback.Requested);
    }

    [Fact]
    public void IdleReachesSimulatedMotorAndStopsOnShutdownStaleFramesAndF9()
    {
        var controls = new FeedbackControls();
        var rig = new Rig(7500, controls: controls);
        using var feedback = rig.Feedback;
        rig.Data = rig.Data with { Mps = 0 };
        var idle = new VehicleEngine(VehicleEngine.Protocol, 800);
        rig.WaitForAutoStart();
        rig.Tick(engine: idle);
        rig.Tick(engine: idle, frozen: true);
        Assert.InRange(rig.Motor.Output, 45, 47);
        Assert.Equal(800, controls.Rpm);
        Assert.Contains(",800.0,", rig.Log.ToString());
        rig.Tick(engine: idle with { Rpm = 0 });
        Assert.Equal(0, controls.Rpm);
        Assert.Equal(0, rig.Motor.Output);
        rig.Tick(engine: idle);
        rig.Tick(engine: idle);
        Assert.NotEqual(0, rig.Motor.Output);
        for (int i = 0; i < 21; i++) rig.Tick(engine: idle, frozen: true);
        Assert.Equal(-1, controls.Rpm);
        Assert.Equal(0, rig.Motor.Output);
        Assert.False(feedback.Enabled);
        rig.WaitForAutoStart();
        rig.Tick(engine: idle);
        rig.Tick(engine: idle);
        Assert.NotEqual(0, rig.Motor.Output);
        rig.Tick(engine: idle, f9: true);
        Assert.Equal(-1, controls.Rpm);
        Assert.Equal(0, rig.Motor.Output);
        Assert.False(feedback.Requested);
    }

    [Fact]
    public void RejectMissingOrBusyMapping()
    {
        string name = $@"Local\GTA6Wheel.Test.{Guid.NewGuid():N}";
        Assert.Equal(DriveTelemetry.Size, Marshal.SizeOf<DriveTelemetry>());
        Assert.Equal(VehicleMotion.Size, Marshal.SizeOf<VehicleMotion>());
        Assert.Equal(VehicleDamage.Size, Marshal.SizeOf<VehicleDamage>());
        Assert.Equal(VehicleEngine.Size, Marshal.SizeOf<VehicleEngine>());
        Assert.Equal(VehicleTraction.Size, Marshal.SizeOf<VehicleTraction>());
        Assert.Equal(default, DriveTelemetry.Read(name));
        using var map = MemoryMappedFile.CreateNew(name, DriveTelemetry.Size);
        using var view = map.CreateViewAccessor();
        view.Write(0, 1UL);
        Assert.Equal(default, DriveTelemetry.Read(name));
        view.Write(0, 2UL);
        view.Write(68, 1u);
        Assert.Equal(2UL, DriveTelemetry.Read(out var legacy, out var missing, out var engine, out var grip, name).Sequence);
        Assert.Equal(default, grip);
        Assert.Equal(default, engine);
        Assert.Equal(default, missing);
        Assert.Equal(default, legacy);
    }

    [Fact]
    public async Task ReadActualNativeTelemetryWhenBuilt()
    {
        string? executable = Environment.GetEnvironmentVariable("GTA6WHEEL_TEST_READER");
        if (executable == null) return;
        string name = $@"Local\GTA6Wheel.Test.{Guid.NewGuid():N}";
        using var process = Process.Start(new ProcessStartInfo(executable, $"--telemetry {name}")
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true
        })!;
        using var timeout = new CancellationTokenSource(5000);
        try
        {
            Assert.Equal("active", await process.StandardOutput.ReadLineAsync(timeout.Token));
            var data = DriveTelemetry.Read(out var motion, out var damage, out var engine, out var grip, name);
            Assert.Equal(new VehicleTraction(VehicleTraction.Protocol, .625f), grip);
            Assert.Equal(new VehicleEngine(VehicleEngine.Protocol, 4250.5f), engine);
            Assert.Equal(new VehicleDamage(VehicleDamage.Protocol, 1, .75f, 6), damage);
            Assert.True(data.Valid(data.Stamp, Stopwatch.Frequency, -1, 0xABC12345, (uint)process.Id));
            Assert.Equal(42u, data.Frame);
            Assert.Equal(12.5f, data.Mps);
            Assert.Equal(new VehicleMotion(VehicleMotion.Protocol, 0, 1, 0, -3.5f, 12, 0, 1), motion);
            process.StandardInput.Write("x");
            Assert.Equal("reset", await process.StandardOutput.ReadLineAsync(timeout.Token));
            var reset = DriveTelemetry.Read(out var afterReset, out var cleared, out var stopped, out var lost, name);
            Assert.Equal(default, lost);
            Assert.Equal(default, stopped);
            Assert.Equal(default, cleared);
            Assert.True(reset.Sequence > data.Sequence && reset.Active == 0);
            Assert.Equal(default, afterReset);
            process.StandardInput.Write("x");
            await process.WaitForExitAsync(timeout.Token);
            Assert.Equal(0, process.ExitCode);
        }
        finally
        {
            if (!process.HasExited) { process.Kill(); await process.WaitForExitAsync(); }
        }
        Assert.Equal(default, DriveTelemetry.Read(name));
    }

    [Theory]
    [InlineData(4)]
    [InlineData(100)]
    public void FastRetryAfterRenewFailureStartsANewLease(int delay)
    {
        var rig = new Rig(7500, controls: new() { Settings = new() { RiseRate = 1000 } });
        rig.Feedback.ApplyControls();
        rig.Arm();
        for (int i = 0; i < 600; i++) rig.Tick(x: .25, elapsed: 4);
        Assert.True(rig.Motor.Output < -1000);
        rig.Motor.FailRenew = true;
        rig.Tick(x: .25, elapsed: 4);
        Assert.False(rig.Feedback.Requested);
        rig.Motor.FailRenew = false;
        rig.Feedback.SetRequested(true);
        rig.Tick(x: .25, elapsed: delay);
        Assert.False(rig.Feedback.Enabled);
        for (int i = 0; i < 38; i++) rig.Tick(x: .25, elapsed: 4);
        Assert.True(rig.Feedback.Enabled);
        Assert.Equal(0, rig.Motor.Output);
        rig.Tick(x: .25, elapsed: 4);
        Assert.Equal(-60, rig.Motor.Output);
    }
}
