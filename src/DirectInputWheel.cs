using System.Runtime.InteropServices;
using SharpGen.Runtime;
using Vortice.DirectInput;

namespace GTA6Wheel;

internal sealed class DirectInputWheel : IDisposable
{
    [DllImport("kernel32.dll")]
    private static extern nint GetConsoleWindow();

    private readonly IDirectInput8 input;
    private readonly IDirectInputDevice8 device;
    private readonly IDirectInputDevice8? pedals;
    public Configuration Configuration { get; }
    internal uint Buttons { get; private set; }

    private readonly WheelSettings settings;
    public WheelKit Kit { get; }
    internal bool[] RawButtons { get; private set; } = [];

    internal static DeviceInstance Select(IEnumerable<DeviceInstance> connected)
    {
        var matches = connected.Where(d => WheelDiscovery.Valid(d) && WheelDiscovery.IsWheel(d)).ToArray();
        return matches.Length switch
        {
            1 => matches[0],
            0 => throw new InvalidOperationException(T("No wheelbase was detected. Select a wheel in Devices or check the driver.", "База не найдена автоматически. Выберите руль в «Устройства» или проверьте драйвер.")),
            _ => throw new InvalidOperationException(T("Multiple wheels detected. Select the wheel in Devices.", "Найдено несколько рулей. Выберите нужный в «Устройства»."))
        };
    }

    internal static DeviceInstance? SelectPedals(IEnumerable<DeviceInstance> connected)
    {
        var matches = connected.Where(d => WheelDiscovery.Valid(d) && WheelDiscovery.IsPedals(d)).ToArray();
        return matches.Length switch
        {
            0 => null,
            1 => matches[0],
            _ => throw new InvalidOperationException(T("Multiple pedal sets detected. Select the pedals in Devices.", "Найдено несколько комплектов педалей. Выберите нужный в «Устройства»."))
        };
    }

    private WheelKit Selected(DeviceChoice choice) =>
        choice.Resolve(input.GetDevices(DeviceClass.GameControl, DeviceEnumerationFlags.AttachedOnly).ToArray());

    internal static void Describe(TextWriter output, DeviceInstance selected, bool? supportsFfb)
    {
        string name = string.IsNullOrWhiteSpace(selected.ProductName) ? selected.InstanceName : selected.ProductName;
        output.WriteLine(string.IsNullOrWhiteSpace(name) ? T("The wheelbase name is unavailable.", "Название базы недоступно.") : name);
        output.WriteLine((IsRussian ? $"ID базы {selected.InstanceGuid}, ID модели {selected.ProductGuid}" : $"Wheelbase ID {selected.InstanceGuid}, model ID {selected.ProductGuid}"));
        output.WriteLine(supportsFfb switch
        {
            true => T("The driver reports FFB support.", "Драйвер заявляет поддержку FFB."),
            false => T("The driver reports no FFB support.", "Драйвер не заявляет поддержку FFB."),
            null => T("FFB support information is unavailable.", "Данные о поддержке FFB недоступны.")
        });
    }

    private readonly nint window;

    public DirectInputWheel(TextWriter output, nint window = 0, WheelKit? expected = null)
    {
        this.window = window != 0 ? window : GetConsoleWindow();
        input = DInput.DirectInput8Create();
        try
        {
            var store = new DeviceStore(Program.DataDirectory());
            Kit = Selected(expected?.Fixed ?? store.LoadChoice());
            var (selected, usb) = Kit;
            if (expected != null && (expected.Wheel.ProductGuid != selected.ProductGuid ||
                expected.Pedals?.ProductGuid != usb?.ProductGuid))
                throw new InvalidOperationException(T("Connected devices changed. Scan again.", "Состав устройств изменился. Повторите поиск."));
            settings = store.LoadWheel(Kit);
            bool? supported = null;
            try
            {
                device = input.CreateDevice(selected.InstanceGuid);
                supported = device.Capabilities.Flags.HasFlag(DeviceFlags.ForceFeedback);
            }
            catch (SharpGenException) when (device is not null)
            {
                // Axis polling may still work without capability information.
            }
            finally { Describe(output, selected, supported); }

            var axes = OpenAxes(device);
            if (usb is not null)
            {
                output.WriteLine((IsRussian ? $"Педали (USB) — {WheelDiscovery.Name(usb)}, ID {usb.InstanceGuid}" : $"USB pedals — {WheelDiscovery.Name(usb)}, ID {usb.InstanceGuid}"));
                pedals = input.CreateDevice(usb.InstanceGuid);
                var pedalAxes = OpenAxes(pedals);
                if (pedalAxes.Length < 2)
                    throw new InvalidOperationException(T("The throttle and brake need two independent USB pedal axes.", "Для газа и тормоза нужны две независимые оси USB-педалей."));
                // Preserve the exact axis layout of existing T300 + T-LCM profiles.
                if (Kit.T300 && axes.Any(a => a.Name == nameof(JoystickOffset.X)))
                    axes = [axes.Single(a => a.Name == nameof(JoystickOffset.X))];
                axes = [.. axes, .. pedalAxes.Select(a => a with { UsbPedal = true })];
            }
            else output.WriteLine(T("Pedals connected through the wheel.", "Педали через руль."));
            Configuration = new Configuration(selected.InstanceGuid, selected.ProductGuid, axes,
                usb?.InstanceGuid, usb?.ProductGuid);
        }
        catch
        {
            pedals?.Dispose();
            device?.Dispose();
            input.Dispose();
            throw;
        }
    }

    // Vortice 3.8.3 leaves dwSize zero in GetObjectInfoByOffset. Supply the
    // full DIDEVICEOBJECTINSTANCEW buffer and read only dwType (the object ID).
    [StructLayout(LayoutKind.Explicit, Size = 576)]
    internal struct ObjectInfoW
    {
        [FieldOffset(0)] public int Size;
        [FieldOffset(24)] public DeviceObjectId ObjectId;
    }

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    internal delegate int GetObjectInfo(nint self, ref ObjectInfoW info, int offset, int how);

    internal static DeviceObjectId IdByOffset(nint self, int offset)
    {
        const int getObjectInfoSlot = 14; // IDirectInputDevice8W::GetObjectInfo
        const int byOffset = 1; // DIPH_BYOFFSET
        nint address = Marshal.ReadIntPtr(Marshal.ReadIntPtr(self), getObjectInfoSlot * IntPtr.Size);
        var getObjectInfo = Marshal.GetDelegateForFunctionPointer<GetObjectInfo>(address);
        var info = new ObjectInfoW { Size = Marshal.SizeOf<ObjectInfoW>() };
        Result result = getObjectInfo(self, ref info, offset, byOffset);
        result.CheckError();
        return info.ObjectId;
    }

    private Axis[] OpenAxes(IDirectInputDevice8 device)
    {
        device.SetCooperativeLevel(window, CooperativeLevel.NonExclusive | CooperativeLevel.Background).CheckError();
        device.SetDataFormat<RawJoystickState>().CheckError();
        // EnumObjects may use native offsets. Resolve positions in the chosen
        // RawJoystickState format. Some bases expose additional vendor axes
        // outside the eight standard positions. Calibration uses mapped axes only.
        var remaining = device.GetObjects(DeviceObjectTypeFlags.AbsoluteAxis)
            .Select(o => o.ObjectId).ToHashSet();
        var axes = new List<Axis>();
        for (int offset = 0; offset <= (int)JoystickOffset.Sliders1; offset += sizeof(int))
        {
            DeviceObjectId id;
            try
            {
                id = IdByOffset(device.NativePointer, offset);
            }
            catch (SharpGenException)
            {
                // Optional positions such as a second slider can be absent.
                continue;
            }
            if (!remaining.Remove(id)) continue;
            var range = device.GetObjectPropertiesById(id).Range;
            if (range.Maximum <= range.Minimum)
                throw new InvalidOperationException((IsRussian ? $"Диапазон оси {(JoystickOffset)offset} недоступен." : $"Range for axis {(JoystickOffset)offset} is unavailable."));
            axes.Add(new Axis(((JoystickOffset)offset).ToString(), (int)id, range.Minimum, range.Maximum));
        }
        if (axes.Count == 0)
            throw new InvalidOperationException(T("Could not determine the DirectInput axis layout.", "Не удалось определить схему осей DirectInput."));
        device.Acquire().CheckError();
        return axes.ToArray();
    }

    // The T300RS (044f:b66e) pulls toward lower raw X for a positive
    // ConstantForce magnitude. Convert physical torque only at the motor.
    internal static int ForcePolarity(Guid product, int leftX, int rightX, bool invert = false) =>
        WheelDiscovery.KnownMotor(product) ^ invert ? leftX.CompareTo(rightX) : rightX.CompareTo(leftX);

    // Keep the existing data format and the separate USB pedals unchanged.
    internal ForceDevice OpenForce(Profile profile)
    {
        int x = Array.FindIndex(Configuration.Axes, a => !a.UsbPedal && a.Name == nameof(JoystickOffset.X));
        // A non-steering axis may have up to 2% noise at either stop. S1
        // requires at least 10% travel on *each* side for the steering axis.
        if (x < 0 || Math.Abs((double)profile.Right[x] - profile.Left[x]) < .2 * Configuration.Axes[x].Span ||
            !device.Capabilities.Flags.HasFlag(DeviceFlags.ForceFeedback))
            throw new InvalidOperationException(T("FFB requires an X-axis for steering and driver support for force feedback.", "Для FFB нужны рулевая ось X и поддержка усилия драйвером."));
        return new ForceDevice(device, window,
            ForcePolarity(Configuration.ProductId, profile.Left[x], profile.Right[x], settings.InvertForce));
    }

    public int[] InitialReading()
    {
        var sample = Read();
        long deadline = Environment.TickCount64 + 2500;
        // The T-LCM driver sometimes starts with every axis at the exact
        // DirectInput midpoint until the first HID report arrives.
        while (Configuration.PedalProductId?.ToString("N").StartsWith("b371044f", StringComparison.Ordinal) == true &&
               IsInitialPedalState(Configuration.Axes, sample))
        {
            if (Environment.TickCount64 >= deadline)
                throw new InvalidOperationException(T("T-LCM has not sent any data. Press and release a pedal, then restart the app.", "Нет начальных данных T-LCM. Нажмите и отпустите педаль, затем перезапустите программу."));
            Thread.Sleep(50);
            sample = Read();
        }
        return sample;
    }

    internal static bool IsInitialPedalState(Axis[] axes, int[] sample) =>
        axes.Any(a => a.UsbPedal) && axes.Select((a, i) =>
            !a.UsbPedal || sample[i] == a.Minimum + Math.Floor(a.Span / 2)).All(atCenter => atCenter);

    public int[] Read()
    {
        var (wheel, usb) = Selected(Kit.Fixed);
        if (wheel.ProductGuid != Configuration.ProductId)
            throw new InvalidOperationException(T("The wheelbase changed. Restart diagnostics.", "База сменилась. Перезапустите диагностику."));
        if (usb?.ProductGuid != Configuration.PedalProductId)
            throw new InvalidOperationException(T("The pedal connection changed. Restart the app.", "Подключение педалей изменилось. Перезапустите программу."));
        return PollAxes();
    }

    // EnumDevices can take >100 ms. Check actual identities only when a
    // selected HID changes, not when an Xbox pad or mouse goes to sleep.
    [StructLayout(LayoutKind.Sequential)]
    internal readonly record struct RawDevice(nint Handle, uint Type);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint GetRawInputDeviceList([Out] RawDevice[]? devices, ref uint count, uint size);

    [StructLayout(LayoutKind.Explicit, Size = 32)]
    private struct RawInfo
    {
        [FieldOffset(0)] public uint Size;
        [FieldOffset(4)] public uint Type;
        [FieldOffset(8)] public uint Vendor;
        [FieldOffset(12)] public uint Product;
    }

    [DllImport("user32.dll")]
    private static extern uint GetRawInputDeviceInfoW(nint handle, uint command, ref RawInfo info, ref uint size);

    private static ReadOnlySpan<RawDevice> Snapshot(ref RawDevice[] buffer)
    {
        const int insufficientBuffer = 122;
        for (int attempt = 0; attempt < 4; attempt++)
        {
            uint count = (uint)buffer.Length;
            uint result = GetRawInputDeviceList(buffer, ref count, (uint)Marshal.SizeOf<RawDevice>());
            if (result > 0 && result <= buffer.Length) return buffer.AsSpan(0, (int)result);
            if (result != uint.MaxValue || Marshal.GetLastWin32Error() != insufficientBuffer) break;
            buffer = new RawDevice[checked(count + 8)];
        }
        throw new IOException(T("Could not read the Windows device list.", "Не удалось прочитать список устройств Windows."));
    }

    private static (uint Vendor, uint Product)? LookupHid(nint handle)
    {
        const uint hid = 2, deviceInfo = 0x2000000b;
        uint size = (uint)Marshal.SizeOf<RawInfo>();
        var info = new RawInfo { Size = size };
        return GetRawInputDeviceInfoW(handle, deviceInfo, ref info, ref size) == info.Size && info.Type == hid
            ? (info.Vendor, info.Product) : null;
    }

    internal static HashSet<(nint Handle, uint Product)>? KitHids(ReadOnlySpan<RawDevice> list,
        Func<nint, (uint Vendor, uint Product)?> lookup, uint wheel, uint? pedals)
    {
        const uint hid = 2;
        var result = new HashSet<(nint, uint)>();
        foreach (var item in list)
        {
            if (item.Type != hid) continue;
            if (lookup(item.Handle) is not { } info) return null;
            uint id = (info.Product << 16) | info.Vendor;
            if (id == wheel || id == pedals) result.Add((item.Handle, id));
        }
        return result;
    }

    internal static bool NeedsDeviceCheck(HashSet<(nint Handle, uint Product)>? previous,
        HashSet<(nint Handle, uint Product)>? current)
    {
        if (previous == null || current == null) return true;
        // A replug can retain the same DirectInput GUID. Never resume FFB
        // automatically across a change of wheel or pedal HID handles.
        if (!previous.SetEquals(current))
            throw new IOException(T("The wheel or pedal connection changed. Restart driving controls.", "Изменилось подключение руля или педалей. Перезапустите управление."));
        return previous.Count == 0;
    }

    public Func<int[]> StartPolling()
    {
        var buffer = new RawDevice[32];
        var previous = Snapshot(ref buffer).ToArray();
        uint wheelProduct = BitConverter.ToUInt32(Configuration.ProductId.ToByteArray());
        uint? pedalProduct = Configuration.PedalProductId is Guid p ? BitConverter.ToUInt32(p.ToByteArray()) : null;
        var kit = KitHids(previous, LookupHid, wheelProduct, pedalProduct);
        Read();
        return () =>
        {
            var current = Snapshot(ref buffer);
            if (!current.SequenceEqual(previous))
            {
                var nextKit = KitHids(current, LookupHid, wheelProduct, pedalProduct);
                bool verify = NeedsDeviceCheck(kit, nextKit);
                var values = verify ? Read() : PollAxes();
                kit = nextKit;
                previous = current.ToArray();
                return values;
            }
            return PollAxes();
        };
    }

    private int[] PollAxes()
    {
        device.Poll().CheckError();
        var wheelState = device.GetCurrentJoystickState();
        RawButtons = wheelState.Buttons;
        Buttons = WheelButtons.Map(RawButtons,
            wheelState.PointOfViewControllers.Length > 0 ? wheelState.PointOfViewControllers[0] : -1, settings.Mapping);
        if (pedals != null) pedals.Poll().CheckError();
        var pedalState = pedals?.GetCurrentJoystickState();
        return Configuration.Axes.Select(axis => ReadAxis(axis, axis.UsbPedal ? pedalState! : wheelState)).ToArray();
    }

    private static int ReadAxis(Axis axis, JoystickState state) => axis.Name switch
        {
            nameof(JoystickOffset.X) => state.X,
            nameof(JoystickOffset.Y) => state.Y,
            nameof(JoystickOffset.Z) => state.Z,
            nameof(JoystickOffset.RotationX) => state.RotationX,
            nameof(JoystickOffset.RotationY) => state.RotationY,
            nameof(JoystickOffset.RotationZ) => state.RotationZ,
            nameof(JoystickOffset.Sliders0) => state.Sliders[0],
            nameof(JoystickOffset.Sliders1) => state.Sliders[1],
            _ => throw new InvalidOperationException(T("Unknown axis.", "Неизвестная ось."))
        };

    public void Dispose()
    {
        try { pedals?.Unacquire(); device.Unacquire(); }
        finally
        {
            pedals?.Dispose();
            device.Dispose();
            input.Dispose();
        }
    }
}
