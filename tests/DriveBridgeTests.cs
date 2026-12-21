using System.Diagnostics;
using System.IO.MemoryMappedFiles;
using Xunit;

namespace GTA6Wheel.Tests;

public class DriveBridgeTests
{
    [Fact]
    public void XboxAndMouseChangesDoNotInterruptTheKitButReplugDoes()
    {
        static (uint, uint)? Lookup(nint handle) => handle switch
        {
            1 or 5 => (0x044f, 0xb66e),
            2 => (0x044f, 0xb371),
            3 => (0x045e, 0x0b13),
            _ => null
        };
        var kit = DirectInputWheel.KitHids([new(1, 2), new(2, 2)], Lookup, 0xb66e044f, 0xb371044f);
        var withPad = DirectInputWheel.KitHids([new(2, 2), new(3, 2), new(4, 0), new(1, 2)], Lookup, 0xb66e044f, 0xb371044f);
        Assert.False(DirectInputWheel.NeedsDeviceCheck(withPad, kit));
        Assert.False(DirectInputWheel.NeedsDeviceCheck(kit, withPad));
        Assert.True(DirectInputWheel.NeedsDeviceCheck(kit, null));
        foreach (var devices in new DirectInputWheel.RawDevice[][] {
            [new(1, 2)], [new(2, 2)], [new(5, 2), new(2, 2)], [new(1, 2), new(2, 2), new(5, 2)] })
        {
            var changed = DirectInputWheel.KitHids(devices, Lookup, 0xb66e044f, 0xb371044f);
            Assert.Throws<IOException>(() => DirectInputWheel.NeedsDeviceCheck(kit, changed));
        }
    }

    private static Calibration Kit()
    {
        var device = new Configuration(Guid.NewGuid(), Guid.NewGuid(),
            [new("X", 0, 0, 1000), new("X", 0, 0, 1000, true), new("Z", 1, 0, 1000, true)],
            Guid.NewGuid(), Guid.NewGuid());
        var profile = new Profile(1, device, 900, [500, 0, 1000], [0, 0, 1000],
            [1000, 0, 1000], [500, 1000, 1000], [500, 0, 0]);
        return new Calibration(profile, device);
    }

    private readonly string name = $@"Local\GTA6Wheel.Test.{Guid.NewGuid():N}";

    [Theory]
    [InlineData(0, -.0298f)]
    [InlineData(2, -.01f)]
    [InlineData(5, 0f)]
    public void SteeringCompensationRequiresMatchingActiveTripAndPreservesPedals(int deadZone, float expected)
    {
        using var bridge = new DriveBridge(Kit(), name, drive: true, deadZone: deadZone);
        using var map = MemoryMappedFile.OpenExisting(name, MemoryMappedFileRights.Read);
        using var view = map.CreateViewAccessor(0, 0, MemoryMappedFileAccess.Read);
        static int[] Read() => [505, 400, 800];
        bridge.Publish(Read);
        Assert.Equal(-.01f, view.ReadSingle(40));
        long stamp = view.ReadInt64(24);
        var frame = new DriveTelemetry(2, DriveTelemetry.Protocol, 1, stamp, view.ReadInt64(16),
            stamp, stamp, Stopwatch.Frequency, 1, view.ReadUInt32(60), 10, 1, 77);
        var reading = bridge.Publish(Read, frame);
        Assert.Equal(.01, reading.Steering, 6);
        Assert.Equal(expected, view.ReadSingle(40), 6);
        Assert.Equal(.4f, view.ReadSingle(44));
        Assert.Equal(.2f, view.ReadSingle(48));
        foreach (var invalid in new[] { frame with { Active = 0 }, frame with { Bridge = 0 },
            frame with { Profile = frame.Profile + 1 }, frame with { Stamp = 1 }, default })
        {
            bridge.Publish(Read, invalid);
            Assert.Equal(-.01f, view.ReadSingle(40));
        }
    }

    [Fact]
    public void LauncherShowsPhysicalAngleAndClearsFailedSample()
    {
        using var bridge = new DriveBridge(Kit(), name, drive: true);
        Assert.Null(bridge.SteeringDegrees);
        bridge.Publish(() => [250, 0, 1000]);
        Assert.Equal(-225, bridge.SteeringDegrees);
        bridge.Publish(() => [1000, 0, 1000]);
        Assert.Equal(450, bridge.SteeringDegrees);
        Assert.Throws<InvalidDataException>(() => bridge.Publish(() => []));
        Assert.Null(bridge.SteeringDegrees);
    }

    [Fact]
    public void DrivingWithoutTrackerClearsPoseEvenIfPreviousAnglesRemain()
    {
        using var driver = new DriveBridge(Kit(), name, drive: true, buttons: () => 0);
        using var reader = MemoryMappedFile.OpenExisting(name);
        using var view = reader.CreateViewAccessor();
        view.Write(80, (7500UL << 32) | LookInput.Magic);
        driver.Publish(() => [500, 0, 1000]);
        Assert.Equal(0UL, view.ReadUInt64(80));
        Assert.Equal(WheelButtons.Magic, view.ReadUInt32(64));
    }

    [Fact]
    public void CameraExpiresWithoutInterruptingWheelAndPovWins()
    {
        var look = new LookInput();
        using var driver = new DriveBridge(Kit(), name, drive: true, buttons: () => 0, look: look);
        using var reader = MemoryMappedFile.OpenExisting(name, MemoryMappedFileRights.Read);
        using var view = reader.CreateViewAccessor(0, DriveBridge.Size, MemoryMappedFileAccess.Read);
        long time = Stopwatch.GetTimestamp();
        Assert.True(look.Accept($"pose {time} -7500 1600"));
        driver.Publish(() => [500, 0, 1000]);
        Assert.Equal(WheelButtons.Magic, view.ReadUInt32(64));
        Assert.Equal(0u, view.ReadUInt32(76));
        Assert.Equal(LookInput.Magic, view.ReadUInt32(80));
        Assert.Equal(-7500, view.ReadInt16(84));
        Assert.Equal(1600, view.ReadInt16(86));
        Assert.Equal(0u, look.Read(time - 1, 0));
        Assert.Equal(0u, look.Read(time + Stopwatch.Frequency / 5, 0));
        Assert.Equal(0u, look.Read(time, 32 | (1u << 17)));
        look.Read(time + Stopwatch.Frequency, 32);
        Assert.False(look.TakeRecenter());
        look.Read(time, 0);
        look.Read(time, 32);
        look.Read(time + Stopwatch.Frequency, 32);
        Assert.True(look.TakeRecenter());
        Assert.False(look.TakeRecenter());
        Assert.True(look.Accept($"pose {time} 0 0"));
        Assert.Equal((ulong)LookInput.Magic, look.Read(time, 0));
        Assert.False(look.Accept($"{time} 0 0"));
        Assert.False(look.Accept($"pose {time} 11001 0"));
        Assert.False(look.Accept($"pose {time} 0 -4501"));
        Assert.Equal(0u, look.Read(time, 0));
    }

    [Fact]
    public void OnePublisherAndNoReuseAfterFailure()
    {
        using var bridge = new DriveBridge(Kit(), name);
        Assert.Throws<IOException>(() => new DriveBridge(Kit(), name));
        using var reader = MemoryMappedFile.OpenExisting(name, MemoryMappedFileRights.Read);
        using var view = reader.CreateViewAccessor(0, DriveBridge.Size, MemoryMappedFileAccess.Read);
        Assert.Equal(0L, view.ReadInt64(0));
        long before = Stopwatch.GetTimestamp();
        bridge.Publish(() => [250, 750, 750]);
        Assert.Equal(2L, view.ReadInt64(0));
        Assert.Equal(0x31573253, view.ReadInt32(8));
        Assert.Equal(1, view.ReadInt32(12));
        Assert.InRange(view.ReadInt64(24), before, Stopwatch.GetTimestamp());
        Assert.Equal(Stopwatch.Frequency, view.ReadInt64(32));
        Assert.Equal(-.5f, view.ReadSingle(40));
        Assert.Equal(.75f, view.ReadSingle(44));
        Assert.Equal(.25f, view.ReadSingle(48));
        Assert.Equal(900, view.ReadInt32(52));
        Assert.Equal(1, view.ReadInt32(56));
        long first = view.ReadInt64(16);
        Thread.Sleep(125);
        bridge.Publish(() => [500, 0, 1000]);
        Assert.NotEqual(first, view.ReadInt64(16));
        Assert.Throws<InvalidDataException>(() => bridge.Publish(() => [0, -1, 0]));
        Assert.Equal(0L, view.ReadInt64(0));
    }

    [Fact]
    public void DrivingRequiresExplicitSelectionAndExclusivePublisher()
    {
        using (var diagnostics = new DriveBridge(Kit(), name))
            Assert.Throws<IOException>(() => new DriveBridge(Kit(), name, drive: true));
        using var driver = new DriveBridge(Kit(), name, drive: true);
        using var reader = MemoryMappedFile.OpenExisting(name, MemoryMappedFileRights.Read);
        using var view = reader.CreateViewAccessor(0, DriveBridge.Size, MemoryMappedFileAccess.Read);
        driver.Publish(() => [500, 0, 1000]);
        Assert.Equal(0x31443253, view.ReadInt32(8));
        Assert.Throws<IOException>(() => new DriveBridge(Kit(), name));
    }

    [Fact]
    public void WindowCanCancelPublishingAndReleaseTheBridge()
    {
        using var stop = new ManualResetEvent(false);
        using (var bridge = new DriveBridge(Kit(), name, drive: true))
        {
            int calls = 0;
            bridge.Run(() =>
            {
                calls++;
                stop.Set();
                return [500, 0, 1000];
            }, null, stop, _ => { });
            Assert.Equal(1, calls);
            bridge.Run(() => throw new InvalidOperationException("Read after stop"), null, stop, _ => { });
        }
        using var next = new DriveBridge(Kit(), name, drive: true);
    }

    [Fact]
    public void DrivingChangesOnlySteeringSignRegardlessOfStartupPosition()
    {
        using var driver = new DriveBridge(Kit(), name, drive: true);
        using var reader = MemoryMappedFile.OpenExisting(name, MemoryMappedFileRights.Read);
        using var view = reader.CreateViewAccessor(0, DriveBridge.Size, MemoryMappedFileAccess.Read);
        foreach (int position in new[] { 250, 0, 500, 750, 1000, 500 })
        {
            double physical = (position - 500) / 500.0;
            Assert.Equal(new Reading(physical, .75, .25), driver.Publish(() => [position, 750, 750]));
            Assert.Equal((float)-physical, view.ReadSingle(40));
            Assert.Equal(.75f, view.ReadSingle(44));
            Assert.Equal(.25f, view.ReadSingle(48));
        }
    }

    [Fact]
    public void DelayedReadOrUnplugInvalidatesPublication()
    {
        using var bridge = new DriveBridge(Kit(), name);
        using var reader = MemoryMappedFile.OpenExisting(name, MemoryMappedFileRights.Read);
        using var view = reader.CreateViewAccessor(0, DriveBridge.Size, MemoryMappedFileAccess.Read);
        bridge.Publish(() => [100, 0, 0]);
        long session = view.ReadInt64(16);
        Assert.Throws<DriveBridge.LateSampleException>(() => bridge.Publish(() => { Thread.Sleep(120); return [100, 0, 0]; }));
        Assert.Equal(0L, view.ReadInt64(0));
        bridge.Publish(() => [500, 0, 1000]);
        Assert.NotEqual(session, view.ReadInt64(16));
        Assert.Equal(4L, view.ReadInt64(0));
        Assert.Throws<IOException>(() => bridge.Publish(() => throw new IOException("USB")));
        Assert.Equal(0L, view.ReadInt64(0));
    }

    [Fact]
    public void CameraSettingsUpgradeWithoutLosingCustomFov()
    {
        string directory = Directory.CreateTempSubdirectory().FullName;
        try
        {
            File.WriteAllText(Path.Combine(directory, "fov-v1.json"),
                """{"Enabled":true,"Base":95,"Peak":108,"StartKmh":30,"EndKmh":180,"SmoothMs":400}""");
            var old = FovProfile.Load(directory);
            Assert.Equal(new FovProfile(true,95,108,30,180,400), old);
            Assert.True(old.Valid);
            Assert.False((old with { Base = 69 }).Valid);
            Assert.False((old with { Peak = 121 }).Valid);
            File.WriteAllText(Path.Combine(directory, "fov-v2.json"), """{"Base":80,"Peak":90}""");
            Assert.Equal(new FovProfile(), FovProfile.Load(directory));
            new FovProfile().Save(directory);
            Assert.Equal(new FovProfile(), FovProfile.Load(directory));
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public void FovPersistsAndCanBeDisabledLive()
    {
        string directory = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var lens = FovProfile.Load(directory);
            Assert.Equal(new FovProfile(true,90,110,20,160,350), lens);
            using var driver = new DriveBridge(Kit(), name, true, () => 0, fov: () => lens);
            using var reader = MemoryMappedFile.OpenExisting(name);
            using var view = reader.CreateViewAccessor();
            driver.Publish(() => [500, 0, 1000]);
            Assert.Equal(FovProfile.Magic, view.ReadUInt32(88));
            lens = lens with { Base = 85, EndKmh = 125 };
            lens.Save(directory);
            Assert.Equal(lens, FovProfile.Load(directory));
            driver.Publish(() => [500, 0, 1000]);
            Assert.Equal(FovProfile.Magic, view.ReadUInt32(88));
            Assert.Equal(85, view.ReadByte(92));
            lens = lens with { Enabled = false };
            driver.Publish(() => [500, 0, 1000]);
            Assert.Equal(0u, view.ReadUInt32(88));
            Assert.False((lens with { Peak = 80 }).Valid);
            Assert.False((lens with { StartKmh = 125 }).Valid);
            Assert.False((lens with { SmoothMs = 0 }).Valid);
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    // plugin/test.ps1 supplies the freshly compiled C reader for this run.
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void PublishCalibratedAxesAndCheckNativeReaderWhenBuilt(bool drive, bool openTrack)
    {
        string? executable = Environment.GetEnvironmentVariable("GTA6WHEEL_TEST_READER");
        var tracker = new OpenTrackPose(new());
        var packet = OpenTrackTests.Packet(-54, -12);
        var pose = tracker.Input;
        using var bridge = new DriveBridge(Kit(), name, drive, () => 0x10001u, pose, () => new(true, 91, 108, 26, 301, 555));
        Assert.Equal(new Reading(-.5, .75, .25), bridge.Publish(() => [250, 750, 750]));
        if (executable is null) return;
        using var process = Process.Start(new ProcessStartInfo(executable, name)
            { UseShellExecute = false, CreateNoWindow = true })!;
        long timeout = Environment.TickCount64 + 5000;
        try
        {
            while (!process.WaitForExit(2) && Environment.TickCount64 < timeout)
            {
                if (openTrack) tracker.Accept(packet, Stopwatch.GetTimestamp());
                else pose.Accept($"pose {Stopwatch.GetTimestamp()} -5400 1200");
                bridge.Publish(() => [250, 750, 750]);
            }
            Assert.True(process.HasExited);
            Assert.Equal(0, process.ExitCode);
        }
        finally
        {
            if (!process.HasExited) { process.Kill(); process.WaitForExit(); }
        }
    }
}
