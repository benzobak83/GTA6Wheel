using Xunit;

namespace GTA6Wheel.Tests;

public class RoadEffectsTests
{
    private static VehicleMotion Straight(float v = 20) => new(VehicleMotion.Protocol, 0, 1, 0, 0, v, 0, 1);
    private static VehicleDamage Intact => new(VehicleDamage.Protocol, 0, 1, 0);

    [Theory]
    [InlineData(1)]
    [InlineData(-1)]
    public void ConfirmedSideImpactDecaysAndLeavesDamageUntilRepair(int side)
    {
        var road = new RoadFeedback(1000);
        var m = Straight(16) with { Vx = side * 4 };
        var damaged = Intact with { Collision = 1, Health = .88f };
        double v = Math.Sqrt(272);
        road.Sample(0, 0, 20, 1000, 10000, Straight(), Intact);
        road.Sample(0, 0, v, 1030, 10000, m, damaged);
        var hit = road.Sample(0, 0, v, 1030, 10000, m, damaged, 1060);
        Assert.InRange(side * hit.Detail, 350, 800);
        for (int i = 1; i <= 20; i++)
            road.Sample(0, 0, v, 1030 + 30*i, 10000, m, damaged);
        Assert.Equal(0, road.Effects.Hit);
        Assert.InRange(-side * road.Effects.Pull, .01, .035);
        // Repair clears the pull. The continuing lateral motion still calls for countersteer.
        Assert.True(side * road.Sample(0, 0, v, 1660, 10000, m, Intact).Final > 0);
        Assert.Equal(0, road.Effects.Pull);
    }

    [Fact]
    public void DelayedDamageCanConfirmRecentImpulseButNotOneFromAnotherTrip()
    {
        var road = new RoadFeedback(1000);
        var m = Straight(15) with { Vx = -2 };
        double v = Math.Sqrt(229);
        var damage = Intact with { Health = .8f };
        road.Sample(0, 0, 20, 100, 5000, Straight(), Intact);
        road.Sample(0, 0, v, 130, 5000, m, Intact);
        Assert.Equal(0, road.Effects.Hit);
        road.Sample(0, 0, v, 160, 5000, m, damage);
        road.Sample(0, 0, v, 160, 5000, m, damage, 190);
        Assert.True(road.Effects.Hit < 0 && road.Effects.Pull > 0);
        road.Reset();
        road.Sample(0, 0, v, 200, 5000, m, damage);
        road.Sample(0, 0, v, 230, 5000, m, damage with { Collision = 1 });
        Assert.Equal(0, road.Effects.Pull);
        Assert.Equal(0, road.Effects.Hit);
    }

    [Fact]
    public void OldMotionCanSuggestImpactButUnconfirmedDiscontinuitiesAreRejected()
    {
        var road = new RoadFeedback(1000);
        int Hit(float speed, VehicleDamage damage)
        {
            road.Reset();
            road.Sample(0, 0, 20, 1000, 10000, Straight(), damage);
            road.Sample(0, 0, speed, 1030, 10000, Straight(speed), damage);
            return road.Sample(0, 0, speed, 1030, 10000, Straight(speed), damage, 1060).Detail;
        }
        Assert.True(Hit(15, default) > 100);
        Assert.Equal(0, Hit(15, Intact));
        Assert.Equal(0, Hit(19.8f, Intact with { Collision = 1 }));
        Assert.Equal(0, Hit(100, Intact with { Collision = 1 }));
        Assert.Equal(0, Hit(100, default));
    }

    [Theory]
    [InlineData(1, -1)]
    [InlineData(2, 1)]
    [InlineData(3, 0)]
    [InlineData(4, 0)]
    [InlineData(8, 0)]
    public void FlatTyreRotatesAndFrontPullIsMirrored(int mask, int side)
    {
        var road = new RoadFeedback(1000);
        var tyre = Intact with { Tyres = mask };
        int min = 0, max = 0;
        for (int i = 1; i <= 200; i++)
        {
            var sample = road.Sample(0, 0, 20, i*5, 10000, Straight(), tyre);
            min = Math.Min(min, sample.Detail);
            max = Math.Max(max, sample.Detail);
        }
        Assert.True(min < -100 && max > 100);
        Assert.Equal(side, Math.Sign(road.Effects.Pull));
        Assert.Equal(0, road.Sample(0, 0, 20, 1005, 10000, Straight(), Intact).Final);
        for (int i = 1; i <= 10; i++)
            Assert.Equal(0, road.Sample(0, 0, 0, 1005 + i*10, 10000, Straight(0), tyre).Final);
        Assert.Equal(0, road.Effects.Pull);
    }

    [Fact]
    public void BumpAtCenterRingsOnceOnWheelClockAndStopsOnLossOfContact()
    {
        var road = new RoadFeedback(1000);
        var m = Straight() with { Vz = .35f };
        road.Sample(0, 0, 20, 100, 10000, Straight(), Intact);
        road.Sample(0, 0, 20, 130, 10000, m, Intact);
        var first = road.Sample(0, 0, 20, 130, 10000, m, Intact, 150);
        road.Sample(0, 0, 20, 195, 10000, m, Intact);
        var returnStroke = road.Sample(0, 0, 20, 260, 10000, m, Intact);
        Assert.True(first.Detail < -200 && returnStroke.Detail > 70);
        Assert.Equal(0, road.Sample(0, 0, 20, 270, 10000, m with { AllWheels = 0 }, Intact).Final);
        road.Reset();
        Assert.Equal(0, road.Sample(0, 0, 20, 280, 10000, m, Intact).Final);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(1)]
    public void SharpBumpAfterRippleFollowsSideImpulseAndFinishesOneStroke(int side)
    {
        var road = new RoadFeedback(1000);
        var ripple = Straight() with { Vz = .015f };
        var jolt = Straight() with { Vx = .2f * side, Vz = .2f };
        road.Sample(0, 0, 20, 100, 7500, Straight(), Intact);
        road.Sample(0, 0, 20, 130, 7500, ripple, Intact);
        Assert.InRange(road.Sample(0, 0, 20, 130, 7500, ripple, Intact, 155).Detail, -150, -100);
        road.Sample(0, 0, 20, 160, 7500, jolt, Intact);
        int At(int time) => road.Sample(0, 0, 20, time, 7500, jolt, Intact).Detail * side;
        Assert.InRange(At(200), 400, 413);
        Assert.InRange(At(250), -50, 0);
        Assert.InRange(At(290), -413, -400);
        Assert.Equal(0, At(335));
    }

    [Fact]
    public void SmallMeasuredRippleProducesOneBalancedPulseAndRespectsSlider()
    {
        var road = new RoadFeedback(1000);
        var m = Straight() with { Vz = .05f * 9.81f * .035f };
        road.Sample(0, 0, 20, 100, 10000, Straight(), Intact);
        int Sample(int ms) => road.Sample(0, 0, 20, 135, 10000, m, Intact, 135 + ms).Detail;
        Assert.Equal(0, Sample(0));
        int peak = Sample(25);
        Assert.InRange(peak, -165, -160);
        road.Settings.Vibration = 0;
        Assert.Equal(0, Sample(30));
        road.Settings.Vibration = 50;
        Assert.InRange(Sample(75), 80, 83);
        Assert.Equal(0, Sample(100));
    }

    [Fact]
    public void SmoothRoadAndSubThresholdNoiseStaySilent()
    {
        var road = new RoadFeedback(1000);
        for (int i = 1; i <= 30; i++)
        {
            var m = Straight() with { Vz = i % 2 * .002f };
            Assert.Equal(0, road.Sample(0, 0, 20, i * 35, 10000, m, Intact).Detail);
        }
    }

    [Fact]
    public void SettingsCanMuteEachEffectWithoutChangingTheLimit()
    {
        var road = new RoadFeedback(1000);
        foreach (char key in "mdsbviegu")
            for (int i = 0; i < 4; i++) Assert.True(road.Settings.Change(key));
        Assert.False(road.Settings.Change('1'));
        var damage = Intact with { Collision = 1, Health = .8f, Tyres = 1 };
        road.Sample(0, 0, 20, 100, 10000, Straight(), Intact);
        for (int i = 1; i <= 20; i++)
            Assert.Equal(0, road.Sample(.4, 1, 15, 100+i*10, 10000, Straight(15), damage).Final);
        Assert.True(road.Settings.Change('V'));
        Assert.Equal(100, road.Settings.Vibration);
        Assert.NotEqual(0, road.Sample(0, 0, 15, 315, 10000, Straight(15), damage).Detail);
    }

    [Fact]
    public void MixerLimitsAllChannelsAndDoesNotAccelerateNormalSteeringAfterAnImpact()
    {
        var mixer = new ForceMixer();
        int last = 0;
        for (int i = 0; i < 2000; i++)
        {
            int sign = (i / 35) % 2 == 0 ? 1 : -1;
            int next = mixer.Mix(new(0, 0, 1000 * sign, 80 * sign), 1000, .005);
            Assert.InRange(next, -1000, 1000);
            Assert.True(last * next >= 0);
            last = next;
        }
        mixer = default;
        Assert.Equal(110, mixer.Mix(new(0, 0, 800, 800), 10000, .005));
        Assert.Equal(50, mixer.Mix(new(10000, 0, 10000), 10000, .005));
        Assert.Equal(0, mixer.Mix(new(0, 0, 0), 0, .01));
    }

    [Fact]
    public void DamageChannelRejectsWrongTagsAndOutOfRangeValues()
    {
        Assert.False(default(VehicleDamage).Valid);
        Assert.False((Intact with { Health = float.NaN }).Valid);
        Assert.False((Intact with { Health = 1000 }).Valid);
        Assert.False((Intact with { Collision = 2 }).Valid);
        Assert.False((Intact with { Tyres = 16 }).Valid);
        Assert.True((Intact with { Health = -1, Tyres = -1, Collision = -1 }).Valid);
    }
}
