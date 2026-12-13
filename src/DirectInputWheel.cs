using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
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

    internal static DeviceInstance Select(IEnumerable<DeviceInstance> connected)
    {
        var matches = connected.Where(d =>
        {
            // DirectInput HID product GUID starts with PID and VID.
            string id = d.ProductGuid.ToString("N");
            return id.StartsWith("b66e044f", StringComparison.Ordinal) ||
                (id[4..8] == "044f" && Regex.IsMatch($"{d.ProductName} {d.InstanceName}",
                    @"\bT\s*300(?:\s*RS)?\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant));
        }).ToArray();
        return matches.Length switch
        {
            1 when matches[0].InstanceGuid != Guid.Empty => matches[0],
            1 => throw new InvalidOperationException("Идентификатор базы недоступен."),
            0 => throw new InvalidOperationException("T300RS не найдена. Проверьте подключение USB и драйвер Windows."),
            _ => throw new InvalidOperationException("Обнаружено несколько баз T300RS. Оставьте подключённой одну.")
        };
    }

    internal static DeviceInstance? SelectPedals(IEnumerable<DeviceInstance> connected)
    {
        var matches = connected.Where(d => d.ProductGuid.ToString("N").StartsWith("b371044f", StringComparison.Ordinal)).ToArray();
        return matches.Length switch
        {
            0 => null,
            1 when matches[0].InstanceGuid != Guid.Empty => matches[0],
            1 => throw new InvalidOperationException("Идентификатор T-LCM недоступен."),
            _ => throw new InvalidOperationException("Подключено несколько T-LCM. Оставьте один комплект.")
        };
    }

    private (DeviceInstance Wheel, DeviceInstance? Pedals) Selected()
    {
        var devices = input.GetDevices(DeviceClass.GameControl, DeviceEnumerationFlags.AttachedOnly);
        return (Select(devices), SelectPedals(devices));
    }

    internal static void Describe(TextWriter output, DeviceInstance selected, bool? supportsFfb)
    {
        string name = string.IsNullOrWhiteSpace(selected.ProductName) ? selected.InstanceName : selected.ProductName;
        output.WriteLine(string.IsNullOrWhiteSpace(name) ? "Название базы недоступно." : name);
        output.WriteLine($"ID базы {selected.InstanceGuid}, ID модели {selected.ProductGuid}");
        output.WriteLine(supportsFfb switch
        {
            true => "Драйвер заявляет поддержку FFB.",
            false => "Драйвер не заявляет поддержку FFB.",
            null => "Данные о поддержке FFB недоступны."
        });
    }

    private readonly nint window;

    public DirectInputWheel(TextWriter output, nint window = 0)
    {
        this.window = window != 0 ? window : GetConsoleWindow();
        input = DInput.DirectInput8Create();
        try
        {
            var (selected, usb) = Selected();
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
                output.WriteLine($"Педали T-LCM (USB) — {usb.ProductName}, ID {usb.InstanceGuid}");
                pedals = input.CreateDevice(usb.InstanceGuid);
                var pedalAxes = OpenAxes(pedals);
                if (pedalAxes.Length < 2 || !axes.Any(a => a.Name == nameof(JoystickOffset.X)))
                    throw new InvalidOperationException("Недоступны ось руля X или раздельные оси T-LCM.");
                // Ignore unused pedal inputs on the base when T-LCM is connected over USB.
                axes = [axes.Single(a => a.Name == nameof(JoystickOffset.X)),
                    .. pedalAxes.Select(a => a with { UsbPedal = true })];
            }
            else output.WriteLine("Педали через базу T300RS. Отдельные T-LCM по USB не обнаружены.");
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
        // RawJoystickState format and check that every absolute axis is present.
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
                throw new InvalidOperationException($"Диапазон оси {(JoystickOffset)offset} недоступен.");
            axes.Add(new Axis(((JoystickOffset)offset).ToString(), (int)id, range.Minimum, range.Maximum));
        }
        if (remaining.Count != 0 || axes.Count == 0)
            throw new InvalidOperationException("Не удалось определить схему осей DirectInput.");
        device.Acquire().CheckError();
        return axes.ToArray();
    }

    // The T300RS (044f:b66e) pulls toward lower raw X for a positive
    // ConstantForce magnitude. Convert physical torque only at the motor.
    internal static int ForcePolarity(Guid product, int leftX, int rightX) =>
        product.ToString("N").StartsWith("b66e044f", StringComparison.Ordinal)
            ? leftX.CompareTo(rightX) : 1;

    // Keep the existing data format and the separate USB pedals unchanged.
    internal ForceDevice OpenForce(Profile profile)
    {
        int x = Array.FindIndex(Configuration.Axes, a => !a.UsbPedal && a.Name == nameof(JoystickOffset.X));
        // A non-steering axis may have up to 2% noise at either stop. S1
        // requires at least 10% travel on *each* side for the steering axis.
        if (x < 0 || Math.Abs((double)profile.Right[x] - profile.Left[x]) < .2 * Configuration.Axes[x].Span ||
            !device.Capabilities.Flags.HasFlag(DeviceFlags.ForceFeedback))
            throw new InvalidOperationException("Для FFB нужны рулевая ось X и поддержка усилия драйвером.");
        return new ForceDevice(device, window,
            ForcePolarity(Configuration.ProductId, profile.Left[x], profile.Right[x]));
    }

    public int[] InitialReading()
    {
        var sample = Read();
        long deadline = Environment.TickCount64 + 2500;
        // The T-LCM driver sometimes starts with every axis at the exact
        // DirectInput midpoint until the first HID report arrives.
        while (IsInitialPedalState(Configuration.Axes, sample))
        {
            if (Environment.TickCount64 >= deadline)
                throw new InvalidOperationException("Нет начальных данных T-LCM. Нажмите и отпустите педаль, затем перезапустите программу.");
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
        var (wheel, usb) = Selected();
        if (wheel.InstanceGuid != Configuration.InstanceId)
            throw new InvalidOperationException("База сменилась. Перезапустите диагностику.");
        if (usb?.InstanceGuid != Configuration.PedalInstanceId)
            throw new InvalidOperationException("Подключение T-LCM изменилось. Перезапустите программу.");
        return PollAxes();
    }

    // EnumDevices can take >100 ms. Check actual identities only when a
    // Thrustmaster HID changes, not when an Xbox pad or mouse goes to sleep.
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
        throw new IOException("Не удалось прочитать список устройств Windows.");
    }

    private static (uint Vendor, uint Product)? LookupHid(nint handle)
    {
        const uint hid = 2, deviceInfo = 0x2000000b;
        uint size = (uint)Marshal.SizeOf<RawInfo>();
        var info = new RawInfo { Size = size };
        return GetRawInputDeviceInfoW(handle, deviceInfo, ref info, ref size) == info.Size && info.Type == hid
            ? (info.Vendor, info.Product) : null;
    }

    internal static HashSet<(nint Handle, uint Product)>? ThrustmasterHids(ReadOnlySpan<RawDevice> list,
        Func<nint, (uint Vendor, uint Product)?> lookup)
    {
        const uint hid = 2;
        var result = new HashSet<(nint, uint)>();
        foreach (var item in list)
        {
            if (item.Type != hid) continue;
            if (lookup(item.Handle) is not { } info) return null;
            if (info.Vendor == 0x044f) result.Add((item.Handle, info.Product));
        }
        return result;
    }

    internal static bool NeedsDeviceCheck(HashSet<(nint Handle, uint Product)>? previous,
        HashSet<(nint Handle, uint Product)>? current, uint wheelProduct)
    {
        if (previous == null || current == null) return true;
        if (previous.SetEquals(current)) return false;
        // A replug can retain the same DirectInput GUID. Never resume FFB
        // automatically across a change of wheel or pedal HID handles.
        if (previous.Except(current).Concat(current.Except(previous))
            .Any(item => item.Product == wheelProduct || item.Product == 0xb371))
            throw new IOException("Изменилось подключение руля или T-LCM. Перезапустите мост.");
        return true;
    }

    public Func<int[]> StartPolling()
    {
        var buffer = new RawDevice[32];
        var previous = Snapshot(ref buffer).ToArray();
        var kit = ThrustmasterHids(previous, LookupHid);
        uint wheelProduct = BitConverter.ToUInt16(Configuration.ProductId.ToByteArray(), 2);
        Read();
        return () =>
        {
            var current = Snapshot(ref buffer);
            if (!current.SequenceEqual(previous))
            {
                var nextKit = ThrustmasterHids(current, LookupHid);
                bool verify = NeedsDeviceCheck(kit, nextKit, wheelProduct);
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
        Buttons = WheelButtons.Map(wheelState.Buttons,
            wheelState.PointOfViewControllers.Length > 0 ? wheelState.PointOfViewControllers[0] : -1);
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
            _ => throw new InvalidOperationException("Неизвестная ось.")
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
