using Xunit;

namespace GTA6Wheel.Tests;

public class EngineEffectsTests
{
    private static VehicleEngine Rpm(float value) => new(VehicleEngine.Protocol, value);

    [Theory]
    [InlineData(800, 9, 220)]
    [InlineData(3900, 12, 330)]
    [InlineData(7000, 15, 440)]
    [InlineData(12000, 15, 440)]
    public void VibrationFollowsRpmAtRestBetweenGameFrames(int rpm, int hz, int amplitude)
    {
        var road = new RoadFeedback(1000);
        int cycles = 0, previous = 0, max = 0, sum = 0;
        for (int t = 0; t < 1000; t += 5)
        {
            var sample = road.Sample(0, 0, 0, 1000 + t / 35 * 35, 10000, timestamp: 1000 + t, engine: Rpm(rpm));
            if (sample.Final > 0 && previous <= 0) cycles++;
            previous = sample.Final;
            max = Math.Max(max, sample.Final);
            sum += sample.Final;
        }
        Assert.Equal(hz, cycles);
        Assert.InRange(max, amplitude - 1, amplitude);
        Assert.Equal(0, sum);
    }

    [Theory]
    [InlineData(10)]
    [InlineData(20)]
    [InlineData(35)]
    [InlineData(50)]
    public void DropAcrossFramesProducesOneBalancedPulseWithEngineMuted(int frameMs)
    {
        var road = new RoadFeedback(1000);
        for (int i = 0; i < 4; i++) Assert.True(road.Settings.Change('E'));
        Assert.Equal(0, road.Settings.Engine);
        int positive = 0, negative = 0, sum = 0;
        for (int t = 0; t < 500; t += 5)
        {
            int frame = t / frameMs * frameMs;
            int rpm = 6200 - Math.Min(250, frame) * 14;
            int force = road.Sample(0, 0, 20, 1000 + frame, 10000, timestamp: 1000 + t,
                engine: Rpm(rpm), gas: .8).Final;
            if (force == 360) positive++;
            if (force == -360) negative++;
            sum += force;
        }
        Assert.Equal(1, positive);
        Assert.Equal(1, negative);
        Assert.Equal(0, sum);
    }

    [Theory]
    [InlineData(0, 0, 20, 20)]
    [InlineData(.9, .3, 20, 20)]
    [InlineData(1, 0, 0, 0)]
    [InlineData(1, 0, 20, 19)]
    public void NoShiftWhenCoastingBrakingStationaryOrLosingSpeed(double gas, double brake, double start, double end)
    {
        var road = new RoadFeedback(1000);
        road.Sample(0, 0, start, 1000, 10000, engine: Rpm(5500), gas: 1);
        road.Sample(0, 0, end, 1035, 10000, engine: Rpm(3800), gas: gas, brake: brake);
        road.Sample(0, 0, end, 1035, 10000, timestamp: 1065, engine: Rpm(3800), gas: 1);
        Assert.Equal(0, road.Engine.Shift);
    }

    [Fact]
    public void EngineLossResetsBothEffectsAndDoesNotCarryPeakAcrossRestart()
    {
        foreach (var off in new[] { default, Rpm(0), Rpm(-1), Rpm(float.NaN), Rpm(float.PositiveInfinity),
                                   Rpm(20001), new VehicleEngine(1, 4200) })
        {
            var road = new RoadFeedback(1000);
            road.Sample(0, 0, 20, 1000, 10000, engine: Rpm(6000), gas: 1);
            road.Sample(0, 0, 20, 1035, 10000, engine: Rpm(4200), gas: 1);
            road.Sample(0, 0, 20, 1035, 10000, timestamp: 1065, engine: Rpm(4200), gas: 1);
            Assert.True(road.Engine.Shift > .03);
            Assert.Equal(0, road.Sample(0, 0, 20, 1070, 10000, engine: off, gas: 1).Final);
            road.Sample(0, 0, 20, 1105, 10000, engine: Rpm(1800), gas: 1);
            road.Sample(0, 0, 20, 1140, 10000, engine: Rpm(1800), gas: 1);
            Assert.Equal(0, road.Engine.Shift);
            Assert.NotEqual(0, road.Engine.Vibration);
        }
    }

    [Fact]
    public void GradualRpmDropAndInterruptedFramesNeverProduceAShift()
    {
        var road = new RoadFeedback(1000);
        for (int i = 0; i <= 30; i++)
        {
            road.Sample(0, 0, 20, 1000 + 35 * i, 10000, engine: Rpm(6500 - 90 * i), gas: 1);
            Assert.Equal(0, road.Engine.Shift);
        }
        road.Sample(0, 0, 20, 2200, 10000, engine: Rpm(1700), gas: 1);
        road.Sample(0, 0, 20, 2235, 10000, engine: Rpm(1700), gas: 1);
        Assert.Equal(0, road.Engine.Shift);
    }

    [Fact]
    public void ShiftCanBeDisabledWithoutLosingTheEngine()
    {
        var road = new RoadFeedback(1000);
        for (int i = 0; i < 4; i++) Assert.True(road.Settings.Change('G'));
        road.Sample(0, 0, 20, 1000, 10000, engine: Rpm(6000), gas: 1);
        road.Sample(0, 0, 20, 1035, 10000, engine: Rpm(4200), gas: 1);
        road.Sample(0, 0, 20, 1035, 10000, timestamp: 1065, engine: Rpm(4200), gas: 1);
        Assert.Equal(0, road.Engine.Shift);
        Assert.NotEqual(0, road.Engine.Vibration);
        road.Reset();
        Assert.Equal(0, road.Engine.Vibration);
    }
}
