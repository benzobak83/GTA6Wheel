using static GTA6Wheel.UiLanguage;
using System.Text.Json;
using System.Text.RegularExpressions;
using Vortice.DirectInput;

namespace GTA6Wheel;

// null asks for discovery. An empty pedal GUID explicitly selects the base.
internal sealed record DeviceChoice(Guid? Wheel = null, Guid? Pedals = null)
{
    internal WheelKit Resolve(IReadOnlyList<DeviceInstance> devices)
    {
        DeviceInstance Find(Guid id, string label) =>
            devices.FirstOrDefault(d => d.InstanceGuid == id && WheelDiscovery.Valid(d))
            ?? throw new InvalidOperationException(LocalizeFormat($"{label} недоступны. Проверьте USB или измените выбор в «Устройства»."));

        var wheel = Wheel.HasValue ? Find(Wheel.Value, Localize("Данные выбранного руля")) : DirectInputWheel.Select(devices);
        var pedals = Pedals switch
        {
            null => DirectInputWheel.SelectPedals(devices.Where(d => d.InstanceGuid != wheel.InstanceGuid)),
            Guid id when id == Guid.Empty => null,
            Guid id => Find(id, Localize("Выбранные педали"))
        };
        if (pedals?.InstanceGuid == wheel.InstanceGuid)
            throw new InvalidOperationException(Localize("Для педалей на базе выберите «Через руль»."));
        return new(wheel, pedals);
    }
}

internal sealed record WheelKit(DeviceInstance Wheel, DeviceInstance? Pedals)
{
    internal DeviceChoice Fixed => new(Wheel.InstanceGuid, Pedals?.InstanceGuid ?? Guid.Empty);
    internal string Summary => $"{WheelDiscovery.Name(Wheel)}  ·  " +
        (Pedals == null ? Localize("педали через руль") : WheelDiscovery.Name(Pedals));
    internal bool T300 => WheelDiscovery.IsT300(Wheel);
    internal string Key => $"{Wheel.InstanceGuid:N}-{Pedals?.InstanceGuid.ToString("N") ?? "base"}";
}

internal static class WheelDiscovery
{
    internal static DeviceInstance[] Scan()
    {
        using var input = DInput.DirectInput8Create();
        return input.GetDevices(DeviceClass.GameControl, DeviceEnumerationFlags.AttachedOnly)
            .Where(Valid).OrderBy(Name).ToArray();
    }

    internal static bool Valid(DeviceInstance d) => d.InstanceGuid != Guid.Empty && d.ProductGuid != Guid.Empty;
    internal static string Name(DeviceInstance d) => !string.IsNullOrWhiteSpace(d.ProductName)
        ? d.ProductName : !string.IsNullOrWhiteSpace(d.InstanceName) ? d.InstanceName : $"DirectInput {d.InstanceGuid:N}";
    internal static bool KnownMotor(Guid id) => id.ToString("N").StartsWith("b66e044f", StringComparison.Ordinal);
    internal static bool IsT300(DeviceInstance d) => KnownMotor(d.ProductGuid) ||
        (d.ProductGuid.ToString("N")[4..8] == "044f" && Match(d, @"\bT\s*300(?:\s*RS)?\b"));

    private static bool Match(DeviceInstance d, string pattern) => Regex.IsMatch(
        $"{d.ProductName} {d.InstanceName}", pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private const string WheelName = @"\b(wheel(?:\s*base)?|steering|racingwheel|руль|G(25|27|29|920|923)|" +
        @"T(80|128|150|248|300|500|818)(?:RS)?|TMX|TX Racing|TS[- ]?(PC|XW)|CSL DD|GT DD Pro|Podium DD\w*|" +
        @"MOZA R\d+\w*|Simucube \d+|Simagic Alpha\w*)\b";

    internal static bool IsPedals(DeviceInstance d)
    {
        if (d.ProductGuid.ToString("N").StartsWith("b371044f", StringComparison.Ordinal)) return true;
        if (d.Type == DeviceType.Flight || Match(d, @"\b(flight|rudder|virtual|vjoy)\b")) return false;
        if (d.Type == DeviceType.Supplemental && d.Subtype is DeviceSubtype.SupplementalDualpedals
            or DeviceSubtype.SupplementalThreepedals) return true;
        return Match(d, @"\b(pedals?|педал\w*|T[- ]?LCM|HE Sprint|SimPedals)\b") && !Match(d, WheelName);
    }

    internal static bool IsWheel(DeviceInstance d)
    {
        if (IsT300(d)) return true;
        if (IsPedals(d) || d.Type is DeviceType.Gamepad or DeviceType.Flight ||
            Match(d, @"\b(shifter|handbrake|button box|gamepad|xbox controller|vjoy|virtual|rudder|flight)\b"))
            return false;
        // An unknown game controller must remain available for explicit selection.
        return d.Type == DeviceType.Driving || Match(d, WheelName);
    }
}

internal sealed record WheelSettings(int[] Mapping, bool InvertForce = false)
{
    [System.Text.Json.Serialization.JsonIgnore]
    internal bool DirectionKnown { get; init; } = true;

    internal static WheelSettings Defaults(WheelKit kit) => new(WheelButtons.Defaults(kit.T300));
}

internal sealed class DeviceStore(string directory)
{
    private string Choices => Path.Combine(directory, "devices.json");
    private string Settings(WheelKit kit) => Path.Combine(directory, "wheels", $"{kit.Wheel.InstanceGuid:N}.json");
    internal DeviceChoice LoadChoice() => Load<DeviceChoice>(Choices) ?? new();
    internal void SaveChoice(DeviceChoice choice) => Save(Choices, choice);

    internal WheelSettings LoadWheel(WheelKit kit)
    {
        var defaults = WheelSettings.Defaults(kit);
        try
        {
            // A damaged binding must never silently reverse the motor. Read its
            // polarity independently, including when Mapping cannot deserialize.
            using var document = JsonDocument.Parse(File.ReadAllText(Settings(kit)));
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return defaults with { DirectionKnown = false };
            var flags = root.EnumerateObject().Where(p => p.NameEquals(nameof(WheelSettings.InvertForce))).ToArray();
            bool known = flags.Length == 1 && flags[0].Value.ValueKind is JsonValueKind.True or JsonValueKind.False;
            var settings = defaults with { DirectionKnown = known, InvertForce = known && flags[0].Value.GetBoolean() };
            if (root.TryGetProperty(nameof(WheelSettings.Mapping), out var buttons))
            {
                try
                {
                    var map = buttons.Deserialize<int[]>();
                    if (WheelButtons.Valid(map)) return settings with { Mapping = map! };
                }
                catch (JsonException) { }
            }
            return settings;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return defaults; // First use, no saved override.
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return defaults with { DirectionKnown = false };
        }
    }

    internal void SaveWheel(WheelKit kit, WheelSettings settings)
    {
        if (!WheelButtons.Valid(settings.Mapping)) throw new InvalidDataException(Localize("Проверьте назначения кнопок."));
        Save(Settings(kit), settings);
    }

    private static T? Load<T>(string path) where T : class
    {
        try { return File.Exists(path) ? JsonSerializer.Deserialize<T>(File.ReadAllText(path)) : null; }
        catch (JsonException) { return null; }
    }

    private static void Save<T>(string path, T data)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temporary = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(data));
            File.Move(temporary, path, true);
        }
        finally { File.Delete(temporary); }
    }
}
