using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using Vortice.DirectInput;
using Xunit;

namespace GTA6Wheel.Tests;

public sealed class CalibrationTests : IDisposable
{
    private readonly DirectoryInfo folder = Directory.CreateTempSubdirectory("GTA6Wheel-");
    private readonly Configuration device = new(Guid.NewGuid(), Guid.NewGuid(),
        [new("Y", 1, 0, 1000), new("X", 3, -1000, 1000), new("RotationZ", 5, 0, 1000)]);

    // Inverted brake, reversed steering with asymmetric travel, normal accelerator.
    private Profile Valid => new(Profile.CurrentVersion, device, 720,
        [900, 0, 100], [900, 800, 100], [900, -600, 100], [900, 0, 900], [100, 0, 100]);

    public void Dispose() => folder.Delete(recursive: true);

    [Theory]
    [InlineData("ru-RU", true, "Драйвер заявляет поддержку FFB.")]
    [InlineData("ru-RU", false, "Драйвер не заявляет поддержку FFB.")]
    [InlineData("ru-RU", null, "Данные о поддержке FFB недоступны.")]
    [InlineData("en-US", true, "The driver reports FFB support.")]
    [InlineData("en-US", false, "The driver reports no FFB support.")]
    [InlineData("en-US", null, "FFB support information is unavailable.")]
    public void ReportsDeviceAndDriverCapability(string culture, bool? supported, string status)
    {
        using var language = new UiCultureScope(culture);
        var selected = new DeviceInstance
        {
            ProductName = "T300RS", InstanceGuid = device.InstanceId, ProductGuid = device.ProductId
        };
        using var output = new StringWriter();
        DirectInputWheel.Describe(output, selected, supported);
        string text = output.ToString();
        Assert.Contains("T300RS", text);
        Assert.Contains(device.InstanceId.ToString(), text);
        Assert.Contains(device.ProductId.ToString(), text);
        Assert.Contains(status, text);
    }

    [Fact]
    public void CalibrationUtilityDoesNotCallDirectInputForceCommands()
    {
        // Check the compiled app, including the native adapter omitted by simulated captures.
        using var assembly = new PEReader(File.OpenRead(typeof(Program).Assembly.Location));
        var metadata = assembly.GetMetadataReader();
        var calls = metadata.MemberReferences.Select(h => metadata.GetMemberReference(h))
            .Where(m => m.Parent.Kind == HandleKind.TypeReference &&
                metadata.GetString(metadata.GetTypeReference((TypeReferenceHandle)m.Parent).Namespace) == "Vortice.DirectInput")
            .Select(m => metadata.GetString(m.Name)).ToArray();
        Assert.Contains("Poll", calls);
        Assert.DoesNotContain(calls, name => name.Contains("Effect") || name.Contains("ForceFeedback")
            || name.StartsWith("set_") || name == "SendDeviceData");
    }

    [Fact]
    public void LooksUpFormattedOffsetWithSizedUnicodeObjectInfo()
    {
        var id = new DeviceObjectId(DeviceObjectTypeFlags.AbsoluteAxis, 7);
        DirectInputWheel.GetObjectInfo lookup = (nint self, ref DirectInputWheel.ObjectInfoW info, int offset, int how) =>
        {
            if (info.Size != 576 || offset != 20 || how != 1)
                return unchecked((int)0x80070057); // DIERR_INVALIDPARAM
            info.ObjectId = id;
            return 0;
        };
        // Stand in for a COM device with only GetObjectInfo in its vtable.
        nint stub = Marshal.AllocHGlobal(16 * IntPtr.Size);
        try
        {
            Marshal.WriteIntPtr(stub, stub + IntPtr.Size);
            Marshal.WriteIntPtr(stub, 15 * IntPtr.Size, Marshal.GetFunctionPointerForDelegate(lookup));
            Assert.Equal(24, Marshal.OffsetOf<DirectInputWheel.ObjectInfoW>("ObjectId").ToInt32());
            Assert.Equal(id, DirectInputWheel.IdByOffset(stub, (int)JoystickOffset.RotationZ));
        }
        finally
        {
            GC.KeepAlive(lookup);
            Marshal.FreeHGlobal(stub);
        }
    }

    [Fact]
    public void SelectsSeparateUsbPedalsAndRejectsDuplicateSets()
    {
        var wheel = new DeviceInstance { ProductGuid = Guid.Parse("b66e044f-0000-0000-0000-504944564944"), InstanceGuid = Guid.NewGuid() };
        var pedals = new DeviceInstance { ProductGuid = Guid.Parse("b371044f-0000-0000-0000-504944564944"),
            InstanceGuid = Guid.NewGuid(), ProductName = "Sim Pedals" };
        Assert.Null(DirectInputWheel.SelectPedals([wheel]));
        Assert.Same(wheel, DirectInputWheel.Select([wheel, pedals]));
        Assert.Same(pedals, DirectInputWheel.SelectPedals([wheel, pedals]));
        Assert.Throws<InvalidOperationException>(() => DirectInputWheel.SelectPedals([wheel, pedals, pedals]));
    }

    [Fact]
    public void UsbPedalsAndWheelCanShareAxisNamesAndIdsAcrossRestart()
    {
        var store = new ProfileStore(folder.FullName);
        var kit = new Configuration(device.InstanceId, device.ProductId,
            [new("X", 2, 0, 65535), new("X", 2, 0, 65535, true),
             new("Y", 258, 0, 65535, true), new("Z", 514, 0, 65535, true)],
            Guid.NewGuid(), Guid.Parse("b371044f-0000-0000-0000-504944564944"));
        Assert.True(DirectInputWheel.IsInitialPedalState(kit.Axes, [32622, 32767, 32767, 32767]));
        Assert.False(DirectInputWheel.IsInitialPedalState(kit.Axes, [32622, 0, 0, 0]));
        Assert.False(DirectInputWheel.IsInitialPedalState(device.Axes, [500, 0, 500]));
        var samples = new Queue<int[]>([[32622, 0, 0, 0], [0, 0, 0, 0], [65535, 0, 0, 0],
            [32622, 65535, 0, 0], [32622, 0, 0, 65535]]);
        var replies = new Queue<string>(["900", "", "", "", "", ""]);
        Program.Calibrate(kit, store, samples.Dequeue, _ => replies.Dequeue());
        var c = new ProfileStore(folder.FullName).Load(kit);
        Assert.Equal(new Reading(0, 1, 0), c.Map([32622, 65535, 0, 0]));
        Assert.Equal(new Reading(0, 0, 1), c.Map([32622, 0, 0, 65535]));
        Assert.Equal(new Reading(1, 0, 0), c.Map([65535, 0, 65535, 0]));
        Assert.Throws<InvalidDataException>(() => store.Load(device));
        Assert.Throws<InvalidDataException>(() => store.Load(kit with { PedalInstanceId = Guid.NewGuid() }));
        Assert.Throws<InvalidDataException>(() => store.Load(kit with { PedalProductId = Guid.NewGuid() }));
    }

    [Fact]
    public void SelectsOnlyOneAttachedThrustmaster()
    {
        using var language = new UiCultureScope("ru-RU");
        var other = new DeviceInstance { ProductGuid = Guid.Parse("1234044f-0000-0000-0000-504944564944"), ProductName = "T150" };
        var impostor = new DeviceInstance { ProductGuid = Guid.Empty, ProductName = "T300RS" };
        var base1 = new DeviceInstance { ProductGuid = Guid.Parse("b66e044f-0000-0000-0000-504944564944"), InstanceGuid = Guid.NewGuid() };
        var base2 = new DeviceInstance { ProductGuid = Guid.Parse("b66f044f-0000-0000-0000-504944564944"),
            InstanceGuid = Guid.NewGuid(), ProductName = "Thrustmaster T300 RS Racing Wheel" };
        Assert.Contains("не найдена", Assert.Throws<InvalidOperationException>(() => DirectInputWheel.Select([other, impostor])).Message);
        Assert.Same(base1, DirectInputWheel.Select([other, base1]));
        Assert.Same(base2, DirectInputWheel.Select([base2]));
        Assert.Contains("несколько", Assert.Throws<InvalidOperationException>(() => DirectInputWheel.Select([base1, base2])).Message);
    }

    [Fact]
    public void EachSideUsesMeasuredCenterAndSaturates()
    {
        var c = new Calibration(Valid, device);
        foreach (var (position, expected) in new (int, double)[]
                 { (1000, -1), (800, -1), (400, -0.5), (8, -0.01), (0, 0), (-300, 0.5), (-600, 1), (-1000, 1) })
            Assert.Equal(new Reading(expected, 0, 0), c.Map([900, position, 100]));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(200, 0.25)]
    [InlineData(400, 0.5)]
    [InlineData(800, 1)]
    [InlineData(900, 1)]
    [InlineData(-100, 0)]
    public void PedalsAreIndependentAndSaturate(int travel, double expected)
    {
        var c = new Calibration(Valid, device);
        Assert.Equal(new Reading(0, expected, 0), c.Map([900, 0, 100 + travel]));
        Assert.Equal(new Reading(0, 0, expected), c.Map([900 - travel, 0, 100]));
        Assert.Equal(new Reading(0.5, expected, 0.5), c.Map([500, -300, 100 + travel]));
    }

    [Fact]
    public void CrossPedalMovementIsRejectedOnSaveAndLoadInBothDirections()
    {
        using var language = new UiCultureScope("ru-RU");
        var store = new ProfileStore(folder.FullName);
        var config = device with { Axes = [new("X", 1, 0, 1000), new("Y", 2, 0, 1000), new("Z", 3, 0, 1000)] };
        var profile = new Profile(Profile.CurrentVersion, config, 720,
            [500, 0, 0], [0, 0, 0], [1000, 0, 0], [500, 1000, 0], [500, 0, 100]);
        foreach (var bad in new[]
        {
            profile with { Gas = [500, 1000, 20] },
            profile with { Brake = [500, 20, 100] }
        })
        {
            store.Save(profile, config);
            Assert.Contains("второй", Assert.Throws<InvalidDataException>(() => store.Save(bad, config)).Message);
            Assert.Equal(0, store.Load(config).Map(profile.Gas).Brake);
            var data = JsonNode.Parse(File.ReadAllText(store.FilePath))!;
            data["Gas"] = JsonSerializer.SerializeToNode(bad.Gas);
            data["Brake"] = JsonSerializer.SerializeToNode(bad.Brake);
            File.WriteAllText(store.FilePath, data.ToJsonString());
            Assert.Contains("второй", Assert.Throws<InvalidDataException>(() => store.Load(config)).Message);
        }
    }

    [Fact]
    public void InvalidSamplesCannotReplaceProfile()
    {
        using var language = new UiCultureScope("ru-RU");
        var store = new ProfileStore(folder.FullName);
        var p = Valid;
        store.Save(p, device);
        byte[] previous = File.ReadAllBytes(store.FilePath);
        foreach (var (bad, message) in new (Profile, string)[]
        {
            (p with { Gas = p.Brake }, "Общая ось"),
            (p with { Gas = p.Left }, "Общая ось"),
            (p with { Gas = p.Neutral }, "ход"),
            (p with { Brake = [850, 0, 100] }, "ход"),
            (p with { Right = p.Left }, "центр"),
            (p with { Left = p.Neutral }, "ход"),
            (p with { Gas = [400, 0, 900] }, "несколько осей"),
            (p with { Left = [900, 1001, 100] }, "вне диапазона"),
            (p with { Brake = [] }, "набора"),
            (p with { Degrees = 0 }, "Угол"),
            (p with { Degrees = 2161 }, "Угол")
        })
        {
            Assert.Contains(message, Assert.Throws<InvalidDataException>(() => store.Save(bad, device)).Message);
            Assert.Equal(previous, File.ReadAllBytes(store.FilePath));
        }
    }

    [Fact]
    public void FirstRunCreatesMissingDirectoryAndSavesOnFifthCapture()
    {
        string path = Path.Combine(folder.FullName, "GTA6Wheel");
        var config = device with { Axes = [
            new("X", 2, 0, 65535), new("Y", 258, 0, 65535),
            new("RotationZ", 514, 0, 65535), new("Sliders0", 770, 0, 65535)] };
        var samples = new Queue<int[]>([
            [33070, 65535, 65535, 65535], [0, 65535, 65535, 65535], [65535, 65535, 65535, 65535],
            [33070, 0, 65535, 65535], [33070, 65535, 0, 65535]]);
        var replies = new Queue<string>(["900", "", "", "", "", ""]);
        Program.Calibrate(config, new ProfileStore(path), samples.Dequeue, _ => replies.Dequeue());
        var restored = new ProfileStore(path).Load(config);
        Assert.Equal(900, restored.Profile.Degrees);
        Assert.Equal(new Reading(0, 0, 0), restored.Map([33070, 65535, 65535, 65535]));
        Assert.Empty(replies);
    }

    [Fact]
    public void InvalidCaptureExplainsFailureThenRetriesWithoutAskingForAngleAgain()
    {
        using var language = new UiCultureScope("ru-RU");
        var store = new ProfileStore(folder.FullName);
        var p = Valid;
        var samples = new Queue<int[]>([p.Neutral, p.Left, p.Right, p.Gas, p.Neutral,
            p.Neutral, p.Left, p.Right, p.Gas, p.Brake]);
        var prompts = new List<string>();
        Program.Calibrate(device, store, samples.Dequeue, message =>
        {
            prompts.Add(message);
            Assert.False(File.Exists(store.FilePath));
            return prompts.Count == 1 ? "720" : "";
        });
        Assert.Contains(prompts, s => s.Contains("не сохранён") && s.Contains("тормоз"));
        Assert.Single(prompts, s => s.Contains("угол"));
        Assert.Equal(720, store.Load(device).Profile.Degrees);
    }

    [Fact]
    public void FirstRunCannotOverwriteProfileCreatedByAnotherWindow()
    {
        var store = new ProfileStore(folder.FullName);
        var p = Valid;
        var samples = new Queue<int[]>([p.Neutral, p.Left, p.Right, p.Gas, p.Brake]);
        var replies = new Queue<string>(["540", "", "", "", "", ""]);
        Assert.Throws<IOException>(() => Program.Calibrate(device, store, () =>
        {
            if (samples.Count == 1) store.Save(p, device);
            return samples.Dequeue();
        }, _ => replies.Dequeue()));
        Assert.Equal(720, store.Load(device).Profile.Degrees);
    }

    [Fact]
    public void WizardSavesActualAngleAndRestoresAfterRestart()
    {
        var store = new ProfileStore(folder.FullName);
        var p = Valid;
        store.Save(p, device);
        var measurements = new Queue<int[]>([p.Neutral, p.Left, p.Right, p.Gas, p.Brake, p.Neutral]);
        var replies = new Queue<string>(["540", "", "", "", "", "", ""]);
        Program.Calibrate(device, store, measurements.Dequeue, _ => replies.Dequeue());
        var loaded = new ProfileStore(folder.FullName).Load(device with { Axes = [.. device.Axes] });
        Assert.Equal(540, loaded.Profile.Degrees);
        Assert.Equal(new Reading(0, 0, 0), loaded.Map(p.Neutral));
        Assert.Equal(new Reading(-1, 0, 0), loaded.Map(p.Left));
        Assert.Equal(new Reading(1, 0, 0), loaded.Map(p.Right));
        Assert.Equal(new Reading(0, 1, 0), loaded.Map(p.Gas));
        Assert.Equal(new Reading(0, 0, 1), loaded.Map(p.Brake));
    }

    [Theory]
    [InlineData("Q")]
    [InlineData(null)]
    [InlineData("")]
    public void CancellationOrDisconnectAtSaveKeepsOldFile(string? confirmation)
    {
        var store = new ProfileStore(folder.FullName);
        var p = Valid;
        store.Save(p, device);
        var measurements = new Queue<int[]>([p.Neutral, p.Left, p.Right, p.Gas, p.Brake]);
        var replies = new Queue<string?>(["540", "", "", "", "", "", confirmation]);
        int[] Read() => measurements.Count == 0 ? throw new IOException("USB") : measurements.Dequeue();
        void Wizard() => Program.Calibrate(device, store, Read, _ => replies.Dequeue());
        if (confirmation == "") Assert.Throws<IOException>(Wizard);
        else Assert.Throws<OperationCanceledException>(Wizard);
        Assert.Equal(720, new ProfileStore(folder.FullName).Load(device).Profile.Degrees);
    }

    [Fact]
    public void FailedReplacementLeavesOldProfileAndCleansUpTemporaryFile()
    {
        var store = new ProfileStore(folder.FullName);
        store.Save(Valid, device);
        using (File.Open(store.FilePath, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var error = Record.Exception(() => store.Save(Valid with { Degrees = 900 }, device));
            Assert.True(error is IOException or UnauthorizedAccessException);
        }
        Assert.Single(folder.GetFiles());
        Assert.Equal(720, store.Load(device).Profile.Degrees);
    }

    [Fact]
    public void RejectsDifferentDeviceOrAxisLayout()
    {
        var store = new ProfileStore(folder.FullName);
        store.Save(Valid, device);
        Assert.Throws<InvalidDataException>(() => store.Load(device with { InstanceId = Guid.NewGuid() }));
        Assert.Throws<InvalidDataException>(() => store.Load(device with { ProductId = Guid.NewGuid() }));
        Assert.Throws<InvalidDataException>(() => store.Load(device with { Axes = [.. device.Axes.Reverse()] }));
        Assert.Throws<InvalidDataException>(() => store.Load(device with
            { Axes = [device.Axes[0] with { Maximum = 2000 }, device.Axes[1], device.Axes[2]] }));
    }

    [Theory]
    [InlineData("Version", "2")]
    [InlineData("Neutral", "null")]
    [InlineData("Gas", "[100,0,100]")]
    [InlineData("Device", "null")]
    [InlineData("Degrees", "0")]
    [InlineData("", "{")]
    [InlineData("", "null")]
    public void FileIsRevalidatedBeforeUse(string field, string corruption)
    {
        var store = new ProfileStore(folder.FullName);
        store.Save(Valid, device);
        var data = JsonNode.Parse(File.ReadAllText(store.FilePath))!;
        if (field.Length > 0) data[field] = JsonNode.Parse(corruption);
        File.WriteAllText(store.FilePath, field.Length > 0 ? data.ToJsonString() : corruption);
        Assert.Throws<InvalidDataException>(() => store.Load(device));
    }

    [Fact]
    public void MissingRangeBoundIsNotReadAsZero()
    {
        var store = new ProfileStore(folder.FullName);
        store.Save(Valid, device);
        var data = JsonNode.Parse(File.ReadAllText(store.FilePath))!;
        data["Device"]!["Axes"]![0]!.AsObject().Remove("Minimum");
        File.WriteAllText(store.FilePath, data.ToJsonString());
        Assert.Throws<InvalidDataException>(() => store.Load(device));
    }

    [Fact]
    public void DemoShowsT1WithoutNegativeZero()
    {
        using var output = new StringWriter();
        Program.Demo(output);
        string text = output.ToString();
        Assert.DoesNotContain("-0%", text);
        foreach (string value in new[] { "-100%", "+100%", "25%", "50%" })
            Assert.Contains(value, text);
    }
}
