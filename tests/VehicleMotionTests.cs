using Xunit;

namespace GTA6Wheel.Tests;

public class VehicleMotionTests
{
    private static VehicleMotion Motion(double heading, double forward, double side, int wheels = 1)
    {
        var (x, y) = Math.SinCos(heading);
        return new(VehicleMotion.Protocol, (float)x, (float)y, 0,
            (float)(forward * x + side * y), (float)(forward * y - side * x), 0, wheels);
    }

    [Theory]
    [InlineData(-1, 0, 10)]
    [InlineData(1, 1.57, 20)]
    [InlineData(-1, 3.14, 33)]
    [InlineData(1, -3.14, 50)]
    public void FrontAxleFollowsDirectionOfTravelInASlide(int side, double heading, int interval)
    {
        var road = new RoadFeedback(1000);
        ForceCommand result = default;
        // Rear moves toward side while the nose yaws the other way.
        for (int t = interval; t <= 900; t += interval)
        {
            var m = Motion(heading - side * .0004 * t, 16, side * 5);
            result = road.Sample(0, 0, Math.Sqrt(281), t, 2500, m);
        }
        Assert.InRange(road.Chassis.Side * side, 4.99, 5.01);
        Assert.InRange(road.Chassis.Yaw * side, -.41, -.39);
        Assert.InRange(road.Chassis.Target * side, .32, .36);
        Assert.InRange(result.Final * side, 820, 880);
        Assert.InRange(road.Chassis.Slide, .95, 1);
        road.Reset();
        Assert.Equal(0, road.Chassis.Target);
        Assert.Equal(0, road.Sample(0, 0, 16, 1000, 2500).Final);
    }

    [Theory]
    [InlineData(0, 0, 1)]
    [InlineData(2, 1, 1)]
    [InlineData(12, .5, 1)]
    [InlineData(12, 4, 0)]
    [InlineData(12, 4, -1)]
    [InlineData(-12, 4, 1)]
    [InlineData(6, 15, 1)]
    public void NoAutomaticPullAtCenterWithoutClearSlide(double forward, double side, int wheels)
    {
        var road = new RoadFeedback(1000);
        var m = Motion(.7, forward, side, wheels);
        for (int i = 1; i < 50; i++)
            Assert.Equal(0, road.Sample(0, 0, Math.Sqrt(forward * forward + side * side), i * 20, 5000, m).Final);
    }

    [Fact]
    public void MeasuredCorneringLoadAndContactChangeTorqueAtFixedSteering()
    {
        static int Run(double yaw, int wheels, int direction = 1)
        {
            var road = new RoadFeedback(1000);
            ForceCommand result = default;
            for (int n = 1; n <= 50; n++)
                result = road.Sample(.20, 0, 20, n * 20, 2500, Motion(yaw * .02 * n, direction * 20, 0, wheels));
            Assert.True(result.Final < 0);
            return -result.Final;
        }
        int corner = Run(.4, 1);
        Assert.True(corner > Run(0, 1) * 1.2);
        Assert.True(corner > Run(.4, 0) * 3);
        Assert.True(corner > Run(0, 1, -1) * 2);
    }

    [Fact]
    public void BumpChangesExistingLoadOnlyOncePerFrame()
    {
        var road = new RoadFeedback(1000);
        var m = Motion(0, 15, 0);
        for (int i = 1; i <= 30; i++) road.Sample(.08, 0, 15, i * 20, 2500, m);
        var flat = road.Sample(.08, 0, 15, 620, 2500, m);
        var bump = road.Sample(.08, 0, 15, 640, 2500, m with { Vz = .4f });
        Assert.True(bump.Final < flat.Final);
        Assert.Equal(bump, road.Sample(.08, 0, 15, 640, 2500, m));
        Assert.Equal(0, road.Sample(0, 0, 15, 640, 2500, m).Final);
    }

    [Fact]
    public void RepeatedFrameCannotGrowSlideAndLossOfContactClearsIt()
    {
        var road = new RoadFeedback(1000);
        var m = Motion(0, 12, 5);
        for (int n = 1; n <= 6; n++) road.Sample(0, 0, 13, n * 20, 5000, m);
        double slide = road.Chassis.Slide;
        Assert.InRange(slide, .40, .50);
        for (int n = 0; n < 100; n++) road.Sample(0, 0, 13, 120, 5000, m);
        Assert.Equal(slide, road.Chassis.Slide);
        Assert.Equal(0, road.Sample(0, 0, 13, 140, 5000, m with { AllWheels = 0 }).Final);
        Assert.Equal(0, road.Chassis.Slide);
    }

    [Fact]
    public void MirroredManeuversStaySymmetricWithinChosenLimit()
    {
        var left = new RoadFeedback(1000);
        var right = new RoadFeedback(1000);
        long stamp = 0;
        for (int frame = 0; frame < 10000; frame++)
        {
            stamp += 10 + frame % 28;
            double t = stamp / 1000.0;
            double forward = 12 + 15 * Math.Cos(.35 * t);
            double side = 4 * Math.Sin(1.7 * t);
            double heading = .55 * Math.Cos(.9 * t);
            double v = Math.Sqrt(forward * forward + side * side);
            int contact = frame % 100 > 94 ? 0 : 1;
            double x = .75 * Math.Sin(t);
            double rate = .75 * Math.Cos(t);
            int cap = 100 + (frame % 100) * 100;
            var a = right.Sample(x, rate, v, stamp, cap, Motion(heading, forward, side, contact));
            var b = left.Sample(-x, -rate, v, stamp, cap, Motion(-heading, forward, -side, contact));
            Assert.InRange(a.Final, -cap, cap);
            Assert.Equal(a.Final, -b.Final);
            Assert.True(double.IsFinite(a.Centering) && double.IsFinite(a.Damping));
        }
    }

    [Fact]
    public void BadMotionAndDiscontinuitiesDropSlideAndUseSpeedFallback()
    {
        var m = Motion(0, 12, 5);
        foreach (var invalid in new VehicleMotion[] { default, m with { Magic = 2 }, m with { Fx = float.NaN },
            m with { Fz = 1 }, m with { Vx = float.PositiveInfinity }, m with { Vy = 2 },
            m with { AllWheels = 7 }, Motion(1.7, 12, 5), Motion(0, 12, -5) })
        {
            var road = new RoadFeedback(1000);
            for (int n = 1; n <= 40; n++) road.Sample(0, 0, 13, n * 20, 2500, m);
            Assert.True(road.Chassis.Slide > .9);
            var sample = road.Sample(.15, 0, 13, 820, 2500, invalid);
            Assert.False(road.Chassis.Available);
            Assert.Equal(new RoadFeedback(1000).Sample(.15, 0, 13, 820, 2500), sample);
        }
    }
}
