using Xunit;

namespace GTA6Wheel.Tests;

public class VibrationProfileTests
{
    [Fact]
    public void TuningRoundTripsAndInvalidFilesUseDefaults()
    {
        string directory = Directory.CreateTempSubdirectory("wheel-vibration-").FullName;
        try
        {
            var profile = new VibrationProfile(6, 20, 11, 23, 100, 45);
            Assert.Equal(new VibrationProfile(), VibrationProfile.Load(directory));
            profile.Save(directory);
            Assert.Equal(profile, VibrationProfile.Load(directory));
            var invalid = profile with { Bump = 81 };
            Assert.Throws<InvalidDataException>(() => invalid.Save(directory));
            Assert.Equal(profile, VibrationProfile.Load(directory));
            string path = Assert.Single(Directory.GetFiles(directory));
            foreach (var contents in new[] { "{", "{\"IdleHz\":0}", "{\"Peak\":500}", "{\"Threshold\":-1}" })
            {
                File.WriteAllText(path, contents);
                Assert.Equal(new VibrationProfile(), VibrationProfile.Load(directory));
            }
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Theory]
    [InlineData(800, 100, 10)]
    [InlineData(3900, 200, 12)]
    [InlineData(7000, 300, 14)]
    public void EngineInterpolatesBothEndpointsAndHonorsMaster(int rpm, int amplitude, int hz)
    {
        var road = new RoadFeedback(1000);
        road.Settings.Tuning = new(Idle: 20, Peak: 60, IdleHz: 10, PeakHz: 14);
        road.Settings.Engine = 50;
        var engine = new VehicleEngine(VehicleEngine.Protocol, rpm);
        int cycles = 0, peak = 0, previous = 0;
        for (int i = 0; i < 1000; i++)
        {
            int force = road.Sample(0, 0, 0, 1000 + i / 35 * 35, 10000, timestamp: 1000 + i, engine: engine).Detail;
            if (previous <= 0 && force > 0) cycles++;
            previous = force;
            peak = Math.Max(force, peak);
        }
        Assert.Equal(hz, cycles);
        Assert.Equal(amplitude, peak);
    }

    [Fact]
    public void ThresholdAndBumpStrengthChangeIndependentlyOfEngine()
    {
        int Pulse(int threshold, int bump)
        {
            var road = new RoadFeedback(1000);
            road.Settings.Tuning = new(Threshold: threshold, Bump: bump);
            var m = new VehicleMotion(VehicleMotion.Protocol, 0, 1, 0, 0, 20, 0, 1);
            road.Sample(0, 0, 20, 100, 10000, m);
            road.Sample(0, 0, 20, 135, 10000, m with { Vz = .05f * 9.81f * .035f });
            return road.Sample(0, 0, 20, 135, 10000, m, timestamp: 160).Detail;
        }
        Assert.Equal(0, Pulse(100, 80));
        Assert.Equal(0, Pulse(15, 0));
        Assert.InRange(Pulse(15, 40), -119, -117);
        Assert.InRange(Pulse(15, 80), -238, -235);
    }

    [Fact]
    public void MaximumTuningRespectsCombinedLimitAndLiveMute()
    {
        var road = new RoadFeedback(1000);
        var original = road.Settings.Copy();
        road.Settings.Tuning = new(80, 80, 6, 24, 5, 80);
        Assert.Equal(new VibrationProfile(), original.Tuning);
        var engine = new VehicleEngine(VehicleEngine.Protocol, 800);
        var m = new VehicleMotion(VehicleMotion.Protocol, 0, 1, 0, 0, 20, 0, 1);
        road.Sample(0, 0, 20, 100, 7500, m, engine: engine);
        m = m with { Vz = -.2f };
        road.Sample(0, 0, 20, 135, 7500, m, engine: engine);
        Assert.Equal(600, road.Sample(0, 0, 20, 135, 7500, m, timestamp: 160, engine: engine).Detail);
        road.Settings.Engine = road.Settings.Vibration = 0;
        Assert.Equal(0, road.Sample(0, 0, 20, 135, 7500, m, timestamp: 165, engine: engine).Detail);
    }
}
