using System.Text.Json;
using Vortice.DirectInput;
using Xunit;

namespace GTA6Wheel.Tests;

public class RoadRegressionTests
{
    private static VehicleMotion Motion(float u = 20, float side = 0, float z = 0, int wheels = 1, double h = 0) =>
        new(VehicleMotion.Protocol, (float)Math.Sin(h), (float)Math.Cos(h), 0,
            (float)(u * Math.Sin(h) + side * Math.Cos(h)), (float)(u * Math.Cos(h) - side * Math.Sin(h)), z, wheels);

    [Fact]
    public void InvalidButtonDoesNotReverseMotor()
    {
        var temp = Directory.CreateTempSubdirectory();
        try
        {
            var wheel = new DeviceInstance { ProductGuid = Guid.NewGuid(), InstanceGuid = Guid.NewGuid() };
            var kit = new WheelKit(wheel, null);
            var store = new DeviceStore(temp.FullName);
            int[] buttons = WheelButtons.Defaults(false);
            store.SaveWheel(kit, new(buttons, true));
            string path = Directory.GetFiles(Path.Combine(temp.FullName, "wheels")).Single();
            buttons[0] = 129;
            File.WriteAllText(path, JsonSerializer.Serialize(new WheelSettings(buttons, true)));
            var read = store.LoadWheel(kit);
            Assert.True(read.InvertForce);
            Assert.True(WheelButtons.Valid(read.Mapping));
        }
        finally { temp.Delete(true); }
    }

    [Theory]
    [InlineData(20)]
    [InlineData(33)]
    [InlineData(80)]
    public void UndersteerWaitsForObservedDeficit(int interval)
    {
        var road = new RoadFeedback(1000);
        for (int t = -interval * 10; t <= 240; t += interval)
        {
            road.Sample(t < 0 ? 0 : .25, 0, 20, 2000 + t, 7500, Motion());
            Assert.Equal(t > 120, road.Chassis.Understeer > 0);
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(5)]
    public void ContinuousRampKeepsFractionalStepsButNeverBanksUnusedTime(int ms)
    {
        var mixer = new ForceMixer();
        int y = 0;
        for (int t = 0; t < 1000; t += ms) y = mixer.Mix(new(0, 0, 7500), 7500, ms * .001, riseRate: 25);
        Assert.Equal(2500, y);
        for (int i = 0; i < 100; i++) mixer.Mix(default, 7500, .005, riseRate: 25);
        Assert.Equal(12, mixer.Mix(new(0, 0, 7500), 7500, .005, riseRate: 25));
    }

    [Fact]
    public void DefaultRiseReachesFullScaleInOneSecondAndDropsImmediately()
    {
        var mixer = new ForceMixer();
        var full = new ForceCommand(10000, 0, 10000);
        for (int i = 1; i <= 250; i++)
            Assert.Equal(40 * i, mixer.Mix(full, 10000, .004));
        Assert.Equal(100, mixer.Mix(new(100, 0, 100), 10000, .004));
        Assert.Equal(0, mixer.Mix(default, 10000, .004));
        Assert.Equal(40, mixer.Mix(full, 7500, .004));
    }

    [Fact]
    public void UnlimitedFollowsTargetButRetainsZeroCrossingAndDetailAndStrengthLimits()
    {
        var mixer = new ForceMixer();
        var full = new ForceCommand(10000, 0, 10000);
        Assert.Equal(7500, mixer.Mix(full, 7500, .001, riseRate: 0));
        Assert.Equal(0, mixer.Mix(new(-6000, 0, -6000), 7500, .001, riseRate: 0));
        Assert.Equal(-6000, mixer.Mix(new(-6000, 0, -6000), 7500, .001, riseRate: 0));
        Assert.Equal(-22, mixer.Mix(new(0, 0, -600, -600), 7500, .001, riseRate: 0));
        Assert.Equal(0, mixer.Mix(full, 0, .001, riseRate: 0));
    }

    [Fact]
    public void FlatRoadAfterLandingDoesNotRetriggerBumps()
    {
        var road = new RoadFeedback(1000);
        bool landed = false;
        for (int t = 0; t <= 800; t += 20)
        {
            bool flying = t >= 100 && t < 300;
            float z = flying ? -.00981f * (t - 100) : 0;
            road.Sample(0, 0, Math.Sqrt(400 + z * z), 1000 + t, 7500, Motion(z: z, wheels: flying ? 0 : 1));
            if (t == 320) landed = road.Effects.Surface < 0;
            if (t >= 400) Assert.Equal(0, road.Effects.Surface);
        }
        Assert.True(landed);
    }

    [Theory]
    [InlineData(60, 0, 24, true)]
    [InlineData(100, 40, 0, false)]
    public void DamageConfirmationUsesGameTime(int dt, int lag1, int lag2, bool expected)
    {
        var road = new RoadFeedback(1000);
        var hit = Motion(16, -4);
        var intact = new VehicleDamage(VehicleDamage.Protocol, 0, 1, 0);
        road.Sample(0, 0, 20, 980, 7500, Motion(), intact);
        road.Sample(0, 0, Math.Sqrt(272), 1000, 7500, hit, intact, 1000 + lag1);
        var damage = intact with { Health = .8f, Collision = 1 };
        road.Sample(0, 0, Math.Sqrt(272), 1000 + dt, 7500, hit, damage, 1000 + dt + lag2);
        road.Sample(0, 0, Math.Sqrt(272), 1000 + dt, 7500, hit, damage, 1030 + dt + lag2);
        Assert.Equal(expected, road.Effects.Hit < 0);
        Assert.Equal(expected, road.Effects.Pull > 0);
    }

    [Fact]
    public void RestoringMotionOnACircleDoesNotFakeAnUnloading()
    {
        var road = new RoadFeedback(1000);
        for (int t = 0; t <= 3200; t += 20)
        {
            var sample = road.Sample(.25, 0, 20, 1000 + t, 7500, t is >= 2600 and < 2700 ? default : Motion(h: .00048 * t));
            if (t >= 2500) Assert.InRange(-sample.Final, 5035, 5347);
        }
    }

    [Fact]
    public void FallingResponseMustBeFeltEvenWhileMainIsRamping()
    {
        var road = new RoadFeedback(1000);
        var mixer = new ForceMixer();
        int before = 0, after = 0;
        for (int t = 4; t <= 1200; t += 4)
        {
            int frame = t / 20 * 20;
            var c = road.Sample(.25, 0, 20, 1000 + frame, 7500, Motion(h: .00048 * frame - .0004 * Math.Max(0, frame - 1000)));
            after = Math.Abs(mixer.Mix(c, 7500, .004, riseRate: 25));
            if (t == 1000) before = after;
        }
        Assert.True(after < before);
    }

    [Theory]
    [InlineData(30)]
    [InlineData(50)]
    [InlineData(120)]
    public void EstablishedLossMustNotBeMistakenForNewGripDuringAStartupRamp(int fps)
    {
        var road = new RoadFeedback(1000000) { Settings = RoadSettings.DrivingDefaults() };
        var mixer = new ForceMixer();
        int before = 0, during = 0, after = 0;
        for (int t = 4; t <= 3400; t += 4)
        {
            long frame = (long)Math.Round(t * fps / 1000 * 1e6 / fps);
            double time = frame / 1e6;
            var c = road.Sample(.25, 0, 20, 1000000 + frame, 9000,
                Motion(h: .48 * time - .4 * Math.Clamp(time - 1, 0, .8)));
            after = Math.Abs(mixer.Mix(c, 9000, .004, riseRate: 25));
            if (t == 1000) before = after;
            if (t == 1400) during = after;
            if (t == 1780) Assert.True(after <= during && during < before);
        }
        Assert.True(after > before);
    }

    [Fact]
    public void StartingWithNoLateralResponseStillBuildsSteeringWeight()
    {
        var road = new RoadFeedback(1000) { Settings = RoadSettings.DrivingDefaults() };
        var mixer = new ForceMixer();
        int output = 0;
        for (int t = 4; t <= 2500; t += 4)
        {
            var c = road.Sample(.25, 0, 20, 1000 + t / 20 * 20, road.Settings.Limit, Motion());
            output = mixer.Mix(c, road.Settings.Limit, .004, road.Settings.RiseRate);
        }
        Assert.InRange(-output, 1875, 2125); // Previous range scaled by 75% centering and 75/90 strength.
    }

    [Fact]
    public void UncertainPolarityDisablesForceButKeepsReadableBindingsUntilExplicitSave()
    {
        var temp = Directory.CreateTempSubdirectory();
        try
        {
            var kit = new WheelKit(new DeviceInstance { InstanceGuid = Guid.NewGuid() }, null);
            var store = new DeviceStore(temp.FullName);
            Assert.True(store.LoadWheel(kit).DirectionKnown);
            var buttons = WheelButtons.Defaults(false);
            buttons[0] = 27;
            store.SaveWheel(kit, new(buttons, true));
            string path = Directory.GetFiles(Path.Combine(temp.FullName, "wheels")).Single();
            string json = JsonSerializer.Serialize(new { Mapping = buttons });
            File.WriteAllText(path, json);
            var loaded = store.LoadWheel(kit);
            Assert.False(loaded.DirectionKnown);
            Assert.Equal(buttons, loaded.Mapping);
            File.WriteAllText(path, """{"InvertForce":true,"InvertForce":false}""");
            Assert.False(store.LoadWheel(kit).DirectionKnown);
            File.WriteAllText(path, "{");
            Assert.False(store.LoadWheel(kit).DirectionKnown);
            store.SaveWheel(kit, new(buttons, true));
            Assert.True(store.LoadWheel(kit).DirectionKnown);
            Assert.True(store.LoadWheel(kit).InvertForce);
        }
        finally { temp.Delete(true); }
    }

    [Fact]
    public void RiseRateDefaultsForLegacyProfilesAndPersistsEveryChoice()
    {
        var temp = Directory.CreateTempSubdirectory();
        try
        {
            string path = Path.Combine(temp.FullName, "road-v1.json");
            File.WriteAllText(path, """{"Strength":42,"Damping":50}""");
            var settings = RoadSettings.Load(temp.FullName);
            Assert.Equal((42, 50, 100), (settings.Strength, settings.Damping, settings.RiseRate));
            Assert.Equal(100, RoadSettings.DrivingDefaults().RiseRate);
            foreach (int rate in RoadSettings.RiseRates)
            {
                settings.RiseRate = rate;
                settings.Save(temp.FullName);
                var loaded = RoadSettings.Load(temp.FullName);
                Assert.Equal((42, 50, rate), (loaded.Strength, loaded.Damping, loaded.RiseRate));
            }
            File.WriteAllText(path, """{"Strength":42,"RiseRate":-1}""");
            Assert.Equal(0, RoadSettings.Load(temp.FullName).Limit);
        }
        finally { temp.Delete(true); }
    }

    [Fact]
    public void DrivingProfileKeepsUserLimitsEffectsAndExistingVibration()
    {
        var temp = Directory.CreateTempSubdirectory();
        try
        {
            string dir = temp.FullName;
            var settings = RoadSettings.Load(dir);
            Assert.Equal((75, 0, 100), (settings.Strength, settings.DeadZone, settings.RiseRate));
            Assert.Equal((75, 50, 50, 25), (settings.Main, settings.Damping, settings.Boost, settings.Engine));
            Assert.Equal((100, 100, 100, 100, 100),
                (settings.Slide, settings.Vibration, settings.Impact, settings.Shift, settings.Understeer));
            Assert.Equal(new VibrationProfile(34, 64, 12, 17, 150, 500, 15), settings.Tuning);
            var custom = new VibrationProfile(Idle: 5);
            custom.Save(dir);
            foreach (char key in "MDBSVIEGU") Assert.True(settings.Change(key));
            foreach (int limit in new[] { 0, 1, 90, 100 })
            {
                settings.Strength = limit;
                settings.DeadZone = limit == 100 ? 15 : 0;
                settings.Save(dir);
                var loaded = RoadSettings.Load(dir);
                Assert.Equal(limit * 100, loaded.Limit);
                Assert.Equal(JsonSerializer.Serialize(settings), JsonSerializer.Serialize(loaded));
                Assert.Equal(custom, loaded.Tuning);
            }
            foreach (var bad in new[] { "{", "{}", """{"Strength":101}""", """{"Strength":90,"DeadZone":16}""" })
            {
                File.WriteAllText(Path.Combine(dir, "road-v1.json"), bad);
                Assert.Equal(0, RoadSettings.Load(dir).Limit);
            }
        }
        finally { temp.Delete(true); }
    }

    [Fact]
    public void SteeringDeadZoneRemovesCenteringButRetainsDampingAndFullLock()
    {
        var settings = RoadSettings.DrivingDefaults();
        var road = new RoadFeedback(1000);
        long stamp = 1000;
        ForceCommand At(double angle, double rate = 0) =>
            road.Sample(angle, rate, 20, stamp += 4, settings.Limit);

        road.Settings = settings.Copy();
        int atLock = At(1).Final;
        Assert.True(atLock < 0);
        for (int percent = 0; percent <= RoadSettings.MaxDeadZone; percent++)
        {
            settings.DeadZone = percent;
            road.Settings = settings.Copy();
            double edge = percent / 100.0;
            foreach (int side in new[] { -1, 1 })
            {
                Assert.Equal(0, At(side * edge).Final);
                Assert.Equal(0, road.Demand);
                var moving = At(side * edge / 2, side);
                Assert.Equal(0, moving.Centering);
                Assert.True(side * moving.Damping < 0);
                Assert.True(side * At(side * (edge + .001)).Final < 0);
                Assert.Equal(side * atLock, At(side).Final);
            }
        }
    }

    [Fact]
    public void SteeringInvertsInstalledReceiverOnlyWithinValidInput()
    {
        // Mirror drive.c travel(float) at the S2 boundary. Allow two float ULPs at full scale.
        for (int dead = 0; dead <= RoadSettings.MaxDeadZone; dead++)
            for (int i = -1000; i <= 1000; i++)
            {
                double x = i / 1000.0;
                float wire = SteeringCurve.Encode(x, dead);
                Assert.InRange(wire, -1f, 1f);
                float v = Math.Abs(wire);
                float game = v <= .02f ? 0 : Math.Min(1f, (v - .02f) / .98f);
                Assert.InRange(Math.Abs(Math.CopySign(game, wire) - Math.CopySign(SteeringCurve.Travel(x, dead), x)), 0, 2.4e-7);
                if (Math.Abs(i) <= dead * 10) Assert.Equal(0f, game);
                if (dead == 2) Assert.Equal((float)x, wire);
            }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WheelScheduleSkipsMissedSlotsAndHonoursCancellation(bool highResolution)
    {
        Assert.Equal(104, WheelPacer.NextDeadline(100, 100, 4));
        Assert.Equal(116, WheelPacer.NextDeadline(100, 115, 4));
        Assert.Equal(120, WheelPacer.NextDeadline(100, 116, 4));
        using var stop = new ManualResetEvent(true);
        using var pacer = new WheelPacer(stop, highResolution);
        Assert.True(pacer.Wait());
    }

    [Fact]
    public void SaturatedTargetDoesNotHideDetailBeforeActualSaturation()
    {
        var mixer = new ForceMixer();
        var c = new ForceCommand(10000, 0, 10000, 0) { RequestedDetail = 500 };
        for (int i = 0; i < 1000; i++)
        {
            int output = mixer.Mix(c, 10000, .004, riseRate: 1000);
            Assert.InRange(output, 0, 10000);
            if (i == 5) Assert.Equal((2400, 500, 2900), (mixer.Main, mixer.Detail, output));
        }
        Assert.Equal((10000, 0), (mixer.Main, mixer.Detail));
        Assert.Equal(0, mixer.Mix(default, 10000, .004));
    }

    [Fact]
    public void DrivingDefaultsReproduceMoreOfTheEngineWaveAtFourMilliseconds()
    {
        static double Transfer(RoadSettings settings)
        {
            var road = new RoadFeedback(1000) { Settings = settings };
            var mixer = new ForceMixer();
            double requested = 0, actual = 0;
            for (int t = 0; t < 2000; t += 4)
            {
                var c = road.Sample(0, 0, 20, 1000 + t / 20 * 20, 9000, timestamp: 1000 + t,
                    engine: new(VehicleEngine.Protocol, 7000));
                int output = mixer.Mix(c, 9000, .004, settings.RiseRate);
                requested += c.Detail * c.Detail;
                actual += output * output;
            }
            return Math.Sqrt(actual / requested);
        }
        Assert.True(Transfer(new()) < .90);
        Assert.InRange(Transfer(RoadSettings.DrivingDefaults()), .99, 1.001);
    }
}
