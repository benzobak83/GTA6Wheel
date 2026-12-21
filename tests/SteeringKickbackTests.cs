using Xunit;

namespace GTA6Wheel.Tests;

public class SteeringKickbackTests
{
    private static VehicleMotion Motion(float side = 0, float vertical = 0, int contact = 1, float speed = 20) =>
        new(VehicleMotion.Protocol, 0, 1, 0, side, speed, vertical, contact);

    private static RoadFeedback Model(int kick = 22) => new(1000)
    {
        Settings = new RoadSettings { Tuning = new(Bump: 0, Kickback: kick) }
    };

    [Theory]
    [InlineData(-1)]
    [InlineData(1)]
    public void LateralImpulseProducesOneBalancedStrokeOnTheWheelClock(int side)
    {
        var road = Model();
        road.Sample(0, 0, 20, 1000, 7500, Motion());
        var bump = Motion(.12f * side, .18f);
        double sum = 0;
        var mixer = new ForceMixer();
        int last = 0;
        for (int i = 0; i <= 250; i++)
        {
            long frame = 1030 + i / 30 * 30;
            var f = road.Sample(0, 0, 20, frame, 7500, bump, timestamp: 1030 + i);
            int force = mixer.Mix(f, 7500, .001, riseRate: 1000);
            Assert.Equal(0, f.Detail);
            Assert.InRange(force, -1650, 1650);
            Assert.True(force * last >= 0);
            if (i == 40) Assert.Equal(1650, force * side);
            if (i == 140) Assert.Equal(-1100, force * side);
            if (i >= 200) Assert.Equal(0, force);
            sum += f.Kickback;
            last = force;
        }
        Assert.InRange(Math.Abs(sum), 0, 10);
    }

    [Fact]
    public void LiveSettingsAndResetCannotReplayAnOldJolt()
    {
        var road = Model();
        var bump = Motion(.12f, .18f);
        road.Sample(0, 0, 20, 1000, 7500, Motion());
        int At(int t) => road.Sample(0, 0, 20, 1030, 7500, bump, timestamp: t).Final;
        Assert.Equal(0, At(1030));
        Assert.Equal(1650, At(1070));
        road.Settings.Vibration = 50;
        Assert.Equal(825, At(1070));
        road.Settings.Vibration = 0;
        Assert.Equal(0, At(1070));
        road.Settings.Vibration = 100;
        Assert.Equal(0, At(1071));
        road.Sample(0, 0, 20, 1080, 7500, Motion());
        road.Settings.Tuning = new(Bump: 0, Kickback: 0);
        Assert.Equal(0, road.Sample(0, 0, 20, 1080, 7500, Motion(), timestamp: 1120).Final);
        road.Settings.Tuning = new(Bump: 0, Kickback: 22);
        road.Reset();
        Assert.Equal(0, road.Sample(0, 0, 20, 1130, 7500, bump).Final);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void MissingContactStopsTheStrokeAndLandingDoesNotLaunchAnother(int contact)
    {
        var road = Model();
        road.Sample(0, 0, 20, 1000, 7500, Motion());
        road.Sample(0, 0, 20, 1030, 7500, Motion(.12f, .18f));
        Assert.NotEqual(0, road.Sample(0, 0, 20, 1030, 7500, timestamp: 1050).Kickback);
        Assert.Equal(0, road.Sample(0, 0, 20, 1060, 7500, Motion(0, -.5f, contact)).Kickback);
        for (int t = 1090; t < 1400; t += 30)
            Assert.Equal(0, road.Sample(0, 0, 20, t, 7500, Motion()).Kickback);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1.9f)]
    [InlineData(-10)]
    public void ParkingAndReverseAreQuiet(float speed)
    {
        var road = Model();
        for (int t = 0; t < 60; t++)
            Assert.Equal(0, road.Sample(0, 0, Math.Abs(speed), 1000 + t * 30, 7500,
                Motion(.1f, (t % 2) * .18f, speed: speed)).Kickback);
    }

    [Fact]
    public void SmoothCornerAndConstantGradeDoNotTriggerKickback()
    {
        var road = Model();
        for (int t = 0; t < 90; t++)
        {
            float x = MathF.Sin(t * .015f), y = MathF.Cos(t * .015f);
            var m = new VehicleMotion(VehicleMotion.Protocol, .98f * x, .98f * y, .199f, 19.6f*x, 19.6f*y, 3.98f, 1);
            Assert.Equal(0, road.Sample(.15, 0, 20, 1000 + t * 30, 7500, m).Kickback);
        }
    }

    [Fact]
    public void RejectsImpactAndStaleMotionButAllowsBumpsWithPersistentCollisionFlag()
    {
        var road = Model();
        var intact = new VehicleDamage(VehicleDamage.Protocol, 0, 1, 0);
        var scrape = intact with { Collision = 1 };
        var bump = Motion(.12f, .18f);
        road.Sample(0, 0, 20, 1000, 7500, Motion(), intact);
        road.Sample(0, 0, 20, 1030, 7500, bump, scrape);
        Assert.Equal(0, road.Sample(0, 0, 20, 1030, 7500, bump, scrape, 1070).Kickback);
        for (int t = 1080; t <= 1320; t += 30) road.Sample(0, 0, 20, t, 7500, bump, scrape);
        road.Sample(0, 0, 20, 1350, 7500, Motion(), scrape);
        Assert.True(road.Sample(0, 0, 20, 1350, 7500, Motion(), scrape, 1390).Kickback < 0);
        Assert.Equal(0, road.Sample(0, 0, 20, 1400, 7500, default).Kickback);
        road.Sample(0, 0, 20, 1430, 7500, Motion());
        Assert.Equal(0, road.Sample(0, 0, 20, 1550, 7500, bump, timestamp: 1590).Kickback);
    }
}
