using Vortice.DirectInput;
using Xunit;

namespace GTA6Wheel.Tests;

public sealed class WheelDiscoveryTests
{
    private static DeviceInstance Controller(string name, DeviceType type = DeviceType.Joystick,
        int subtype = 0)
    {
        var d = new DeviceInstance { ProductName = name, ProductGuid = Guid.NewGuid(), InstanceGuid = Guid.NewGuid() };
        // Vortice only exposes read access to the packed DirectInput type.
        var raw = typeof(DeviceInstance).GetField("RawType",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        raw.SetValue(d, Convert.ChangeType((int)type | (subtype << 8), raw.FieldType));
        return d;
    }

    [Theory]
    [InlineData("Logitech G29 Driving Force")]
    [InlineData("Logitech G920")]
    [InlineData("G923")]
    [InlineData("Thrustmaster T150")]
    [InlineData("T248")]
    [InlineData("Fanatec CSL DD")]
    [InlineData("MOZA R12")]
    [InlineData("Simucube 2 Pro")]
    [InlineData("Simagic Alpha")]
    [InlineData("USB Racing Wheel")]
    public void NamedWheelsAreRecognizedAmongOtherInputs(string name)
    {
        var wheel = Controller(name);
        var kit = new DeviceChoice().Resolve([Controller("Xbox", DeviceType.Gamepad),
            Controller("USB Shifter"), Controller("Rudder Pedals"), Controller("Handbrake"),
            Controller("Virtual Wheel"), wheel]);
        Assert.Same(wheel, kit.Wheel);
        Assert.Null(kit.Pedals);
        Assert.All(WheelSettings.Defaults(kit).Mapping, n => Assert.Equal(0, n));
    }

    [Fact]
    public void UsesDirectInputTypeAndSubtypeForUnknownNames()
    {
        var wheel = Controller("USB-1", DeviceType.Driving);
        var pedals = Controller("USB-2", DeviceType.Supplemental, DeviceSubtype.SupplementalThreepedals);
        Assert.Equal(new WheelKit(wheel, pedals), new DeviceChoice().Resolve([pedals, wheel]));
        Assert.Null(new DeviceChoice().Resolve([Controller("Wheel and Pedals", DeviceType.Driving)]).Pedals);
    }

    [Fact]
    public void ExplicitDevicesWinAndNeverFallBackToAnotherController()
    {
        var wheel = Controller("USB-1");
        var other = Controller("Unknown", DeviceType.Driving);
        var pedals = Controller("USB-2");
        var pad = Controller("Bluetooth XINPUT", DeviceType.Gamepad);
        Assert.Throws<InvalidOperationException>(() => new DeviceChoice().Resolve([wheel, pedals, pad]));
        var fixedChoice = new DeviceChoice(wheel.InstanceGuid, pedals.InstanceGuid);
        var kit = fixedChoice.Resolve([wheel, other, pedals, pad]);
        Assert.Equal(fixedChoice, kit.Fixed);
        Assert.Throws<InvalidOperationException>(() => kit.Fixed.Resolve([other, pedals]));
        Assert.Throws<InvalidOperationException>(() => kit.Fixed.Resolve([wheel, Controller("USB Pedals")]));
        Assert.Throws<InvalidOperationException>(() => new DeviceChoice(wheel.InstanceGuid, wheel.InstanceGuid).Resolve([wheel]));
    }

    [Fact]
    public void AmbiguousCombinationsRequireAnExplicitChoice()
    {
        var a = Controller("Wheel");
        var b = Controller("Wheel");
        var p = Controller("Sim Pedals");
        var q = Controller("USB Pedals");
        Assert.Throws<InvalidOperationException>(() => new DeviceChoice().Resolve([a, b]));
        Assert.Throws<InvalidOperationException>(() => new DeviceChoice().Resolve([a, p, q]));
        Assert.Null(new DeviceChoice(a.InstanceGuid, Guid.Empty).Resolve([b, a, p, q]).Pedals);
        Assert.Same(q, new DeviceChoice(null, q.InstanceGuid).Resolve([a, p, q]).Pedals);
    }

    [Fact]
    public void MixedVendorsAreWatchedByVidAndPidIncludingReplug()
    {
        static (uint, uint)? Id(nint handle) => handle switch
        {
            1 or 5 => (0x1234, 0xabcd),
            2 or 6 => (0x5678, 0x1122),
            _ => (0x5678, 0xabcd)
        };
        static HashSet<(nint, uint)>? Snapshot(params int[] handles) =>
            DirectInputWheel.KitHids(handles.Select(h => new DirectInputWheel.RawDevice(h, 2)).ToArray(),
                Id, 0xabcd1234, 0x11225678);
        var kit = Snapshot(1, 2);
        Assert.False(DirectInputWheel.NeedsDeviceCheck(kit, Snapshot(1, 2, 3)));
        Assert.Throws<IOException>(() => DirectInputWheel.NeedsDeviceCheck(kit, Snapshot(5, 2)));
        Assert.Throws<IOException>(() => DirectInputWheel.NeedsDeviceCheck(kit, Snapshot(1, 6)));
    }

    [Fact]
    public void CustomButtonsAndCameraHaveNoImplicitThrottleOrBrake()
    {
        var map = WheelButtons.Defaults(false);
        var keys = Enumerable.Repeat(true, 128).ToArray();
        Assert.Equal(0u, WheelButtons.Map(keys, -1, map));
        map[2] = 128;
        map[12] = 47;
        map[14] = 35;
        Assert.True(WheelButtons.Valid(map));
        Assert.Equal((1u << 3) | (1u << 5) | (1u << 18), WheelButtons.Map(keys, -1, map));
        keys[46] = false;
        Assert.Equal((1u << 3) | (1u << 12), WheelButtons.Map(keys, -1, map));
        map[8] = 128;
        Assert.False(WheelButtons.Valid(map));
        map[8] = 129;
        Assert.False(WheelButtons.Valid(map));
        Assert.False(WheelButtons.Valid(null));
    }

    [Fact]
    public void EachKitKeepsItsOwnCalibrationAndLegacyProfileIsPreserved()
    {
        using var folder = new TestData();
        var wheel = Controller("Wheel");
        var pedals = Controller("Pedals");
        var first = new WheelKit(wheel, null);
        var second = new WheelKit(wheel, pedals);
        var config = new Configuration(wheel.InstanceGuid, wheel.ProductGuid,
            [new("RotationZ", 1, 0, 1000), new("X", 2, 0, 1000), new("Y", 3, 0, 1000)]);
        var legacy = new ProfileStore(folder.Path);
        int[][] samples = [[500,0,0], [0,0,0], [1000,0,0], [500,1000,0], [500,0,1000]];
        legacy.Save(Program.CreateProfile(config, 900, samples), config);
        Assert.Equal(legacy.FilePath, ProfileStore.ForKit(folder.Path, first).FilePath);
        var other = ProfileStore.ForKit(folder.Path, second);
        var separate = config with { PedalInstanceId = pedals.InstanceGuid, PedalProductId = pedals.ProductGuid,
            Axes = [config.Axes[0], config.Axes[1] with { UsbPedal = true }, config.Axes[2] with { UsbPedal = true }] };
        other.Save(Program.CreateProfile(separate, 2160, samples), separate);
        Assert.Equal(2160, ProfileStore.ForKit(folder.Path, second).Load(separate).Profile.Degrees);
        Assert.Equal(900, legacy.Load(config).Profile.Degrees);
    }

    [Fact]
    public void ManualChoiceAndButtonAndForceSettingsPersistPerWheel()
    {
        using var folder = new TestData();
        var kit = new WheelKit(Controller("Wheel"), null);
        var store = new DeviceStore(folder.Path);
        var buttons = WheelButtons.Defaults(false);
        buttons[2] = 4;
        store.SaveChoice(kit.Fixed);
        store.SaveWheel(kit, new(buttons, true));
        var reloaded = new DeviceStore(folder.Path);
        Assert.Equal(kit.Fixed, reloaded.LoadChoice());
        Assert.True(reloaded.LoadWheel(kit).InvertForce);
        Assert.Equal(buttons, reloaded.LoadWheel(kit with { Pedals = Controller("Pedals") }).Mapping);
        Assert.False(reloaded.LoadWheel(new WheelKit(Controller("Wheel"), null)).InvertForce);
        Assert.Equal(-1, DirectInputWheel.ForcePolarity(kit.Wheel.ProductGuid, 65535, 0));
        Assert.Equal(1, DirectInputWheel.ForcePolarity(kit.Wheel.ProductGuid, 0, 65535));
        Assert.Equal(-1, DirectInputWheel.ForcePolarity(kit.Wheel.ProductGuid, 0, 65535, true));
        Assert.Equal(7500, Program.DefaultLimit);
    }

    private sealed class TestData : IDisposable
    {
        private readonly DirectoryInfo folder = Directory.CreateTempSubdirectory("GTA6Wheel-");
        public string Path => folder.FullName;
        public void Dispose() => folder.Delete(true);
    }
}
