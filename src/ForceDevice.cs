using System.Runtime.InteropServices;
using Vortice.DirectInput;

namespace GTA6Wheel;

internal interface IForceDevice : IDisposable
{
    void RegisterStopKey();
    bool PumpMessages();
    int Renew(int command, bool restart);
    void Stop();
}

// Only a force mode with a nonzero player limit requests exclusive access.
internal sealed class ForceDevice : IForceDevice
{
    internal const int Ceiling = 10_000; // Full DirectInput ConstantForce scale.
    internal const int DurationUs = 100_000;
    private readonly IDirectInputDevice8 wheel;
    private readonly int polarity;
    private readonly nint console;
    private nint window;
    private const int StopKeyId = 9;
    private bool stopKeyRegistered;
    private IDirectInputEffect? effect;
    private readonly EffectParameters parameters = InitialParameters();

    internal static EffectParameters InitialParameters() => new()
    {
        Flags = EffectFlags.Cartesian | EffectFlags.ObjectOffsets,
        Axes = [(int)JoystickOffset.X],
        Directions = [0], // DirectInput single-axis Cartesian convention
        Duration = DurationUs,
        TriggerButton = -1,
        Gain = 0,
        Parameters = new ConstantForce { Magnitude = 0 }
    };

    internal ForceDevice(IDirectInputDevice8 wheel, nint console, int polarity)
    {
        if (polarity is not (-1 or 1)) throw new InvalidOperationException(T("Force direction is unknown.", "Не определено направление усилия."));
        this.polarity = polarity;
        this.wheel = wheel;
        this.console = console;
        window = CreateWindowExW(0, "STATIC", "GTA6Wheel FFB", 0x80000000, 0, 0, 0, 0,
            0, 0, GetModuleHandleW(null), 0);
        if (window == 0) throw new IOException((IsRussian ? $"Не удалось создать окно FFB ({Marshal.GetLastWin32Error()})." : $"Could not create the FFB window ({Marshal.GetLastWin32Error()})."));
        try
        {
            wheel.Unacquire().CheckError();
            wheel.SetCooperativeLevel(window, CooperativeLevel.Exclusive | CooperativeLevel.Background).CheckError();
            wheel.Acquire().CheckError();
            wheel.CreateEffect(EffectGuid.ConstantForce, parameters, out effect).CheckError();
            if (effect == null) throw new IOException(T("ConstantForce is unavailable.", "ConstantForce недоступен."));
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    internal string DriverStatus()
    {
        try
        {
            var state = wheel.GetForceFeedbackState();
            // T300RS reports UserSafetySwitchOff even while producing torque.
            const ForceFeedbackState off = ForceFeedbackState.SafetySwitchOff | ForceFeedbackState.ActuatorsOff |
                ForceFeedbackState.PowerOff | ForceFeedbackState.Paused | ForceFeedbackState.DeviceLost;
            return (state & off) == 0 ? $"DirectInput — {state}" :
                (IsRussian ? $"DirectInput — {state}. Драйвер сообщает об отключении FFB. Проверьте тест сил в панели драйвера руля." : $"DirectInput — {state}. The driver reports FFB is disabled. Run the force test in the wheel driver settings.");
        }
        catch (SharpGen.Runtime.SharpGenException)
        {
            return T("The driver's FFB status is unavailable.", "Состояние FFB в драйвере недоступно.");
        }
    }

    public int Renew(int command, bool restart)
    {
        if (effect == null || command < -Ceiling || command > Ceiling)
            throw new InvalidOperationException(T("Effect unavailable or force out of range.", "Недоступный эффект или недопустимая сила."));
        parameters.Gain = command == 0 ? 0 : 10_000;
        int magnitude = polarity * command;
        ((ConstantForce)parameters.Parameters).Magnitude = magnitude;
        // DIEP_START restarts one iteration. Never use Vortice's parameterless
        // Start(), which defaults to an infinite iteration count.
        var flags = restart
            ? EffectParameterFlags.Gain | EffectParameterFlags.Duration | EffectParameterFlags.Start
            : EffectParameterFlags.NoRestart;
        effect.SetParameters(parameters, EffectParameterFlags.TypeSpecificParameters | flags);
        return magnitude;
    }

    public void RegisterStopKey()
    {
        const uint noRepeat = 0x4000, f9 = 0x78;
        if (!RegisterHotKey(window, StopKeyId, noRepeat, f9))
            throw new IOException((IsRussian ? $"Не удалось зарегистрировать F9 ({Marshal.GetLastWin32Error()})." : $"Could not register F9 ({Marshal.GetLastWin32Error()})."));
        stopKeyRegistered = true;
    }

    public void Stop()
    {
        try { effect?.Stop().CheckError(); }
        finally
        {
            if (stopKeyRegistered)
            {
                if (!UnregisterHotKey(window, StopKeyId))
                    throw new IOException((IsRussian ? $"Не удалось освободить F9 ({Marshal.GetLastWin32Error()})." : $"Could not unregister F9 ({Marshal.GetLastWin32Error()})."));
                stopKeyRegistered = false;
            }
        }
    }

    public void Dispose()
    {
        if (window == 0) return;
        try
        {
            if (effect != null)
            {
                try { Stop(); }
                finally
                {
                    try { effect.Unload().CheckError(); }
                    finally { effect.Dispose(); effect = null; }
                }
            }
        }
        finally
        {
            try
            {
                wheel.Unacquire();
                wheel.SetCooperativeLevel(console, CooperativeLevel.NonExclusive | CooperativeLevel.Background).CheckError();
                wheel.Acquire().CheckError();
            }
            finally
            {
                DestroyWindow(window);
                window = 0;
            }
        }
    }

    // The bridge thread owns the hidden top-level HWND throughout the lease.
    [StructLayout(LayoutKind.Explicit, Size = 48)]
    private struct Message // MSG, Windows x64
    {
        [FieldOffset(0)] public nint Window;
        [FieldOffset(8)] public uint Id;
        [FieldOffset(16)] public nuint WParam;
    }

    public bool PumpMessages()
    {
        const uint wmHotKey = 0x0312;
        bool stop = false;
        // Bound each pass so a flood of messages cannot starve the watchdog.
        for (int i = 0; i < 16 && PeekMessageW(out var message, 0, 0, 0, 1); i++)
        {
            if (message.Window == window && message.Id == wmHotKey && message.WParam == StopKeyId)
                stop = true;
            else DispatchMessageW(ref message);
        }
        return stop;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(nint hwnd, int id, uint modifiers, uint key);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(nint hwnd, int id);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern nint GetModuleHandleW(string? name);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint CreateWindowExW(uint exStyle, string className, string title, uint style,
        int x, int y, int width, int height, nint parent, nint menu, nint instance, nint param);
    [DllImport("user32.dll")]
    private static extern bool DestroyWindow(nint hwnd);
    [DllImport("user32.dll")]
    private static extern bool PeekMessageW(out Message message, nint hwnd, uint first, uint last, uint remove);
    [DllImport("user32.dll")]
    private static extern nint DispatchMessageW(ref Message message);
}
