using static GTA6Wheel.UiLanguage;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace GTA6Wheel;

internal sealed class RoadSettings
{
    internal const int MaxDeadZone = 15;
    internal const int DefaultRiseRate = 100;
    // Percentage points of full DirectInput scale per second. Zero bypasses the rate limiter.
    internal static ReadOnlySpan<int> RiseRates => [25, 50, DefaultRiseRate, 250, 500, 750, 1000, 1500, 2000, 0];
    public int RiseRate { get; set; } = DefaultRiseRate;
    // Standalone model callers retain the original 2% input curve.
    public int DeadZone { get; set; } = 2;
    [JsonRequired] public int Strength { get; set; } = 75;
    public int Main { get; set; } = 100;
    public int Damping { get; set; } = 100;
    public int Boost { get; set; } = 100;
    public int Slide { get; set; } = 100;
    public int Vibration { get; set; } = 100;
    public int Impact { get; set; } = 100;
    public int Engine { get; set; } = 100;
    public int Shift { get; set; } = 100;
    public int Understeer { get; set; } = 100;
    internal VibrationProfile Tuning = new();

    internal static RoadSettings DrivingDefaults() =>
        new()
        {
            Strength = 75, DeadZone = 0, Main = 75, Damping = 50, Boost = 50, Engine = 25,
            Tuning = VibrationProfile.DrivingDefaults
        };

    internal int Limit => Strength * 100;
    private bool Valid => Strength is >= 0 and <= 100 && DeadZone is >= 0 and <= MaxDeadZone && RiseRates.Contains(RiseRate) &&
        new[] { Main, Damping, Boost, Slide, Vibration, Impact, Engine, Shift, Understeer }
            .All(x => x is >= 0 and <= 100 && x % 25 == 0);

    internal static RoadSettings Load(string directory)
    {
        RoadSettings settings;
        try
        {
            string json = File.ReadAllText(Path.Combine(directory, "road-v1.json"));
            settings = JsonSerializer.Deserialize<RoadSettings>(json) ?? throw new InvalidDataException();
            if (!settings.Valid) throw new InvalidDataException();
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
        {
            settings = DrivingDefaults();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
        {
            settings = DrivingDefaults();
            settings.Strength = 0; // Never replace an unreadable limit with a high one.
        }
        settings.Tuning = VibrationProfile.Load(directory, VibrationProfile.DrivingDefaults);
        return settings;
    }

    internal void Save(string directory)
    {
        if (!Valid) throw new InvalidDataException();
        Directory.CreateDirectory(directory);
        string path = Path.Combine(directory, "road-v1.json");
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temp, JsonSerializer.Serialize(this));
            File.Move(temp, path, overwrite: true);
        }
        finally { File.Delete(temp); }
    }

    internal RoadSettings Copy() => (RoadSettings)MemberwiseClone();

    internal bool Change(char key)
    {
        static int Next(int n) => n > 0 ? n - 25 : 100;
        switch (char.ToUpperInvariant(key))
        {
            case 'M': Main = Next(Main); break;
            case 'D': Damping = Next(Damping); break;
            case 'B': Boost = Next(Boost); break;
            case 'S': Slide = Next(Slide); break;
            case 'V': Vibration = Next(Vibration); break;
            case 'I': Impact = Next(Impact); break;
            case 'E': Engine = Next(Engine); break;
            case 'G': Shift = Next(Shift); break;
            case 'U': Understeer = Next(Understeer); break;
            default: return false;
        }
        return true;
    }

    public override string ToString() =>
        LocalizeFormat($"M возврат {Main}% · D сопротивление {Damping}% · B слабые силы {Boost}% · S занос {Slide}% · V вибрации {Vibration}% · I удары {Impact}% · E двигатель {Engine}% · G передачи {Shift}% · U снос {Understeer}%");
}

internal static class SteeringCurve
{
    internal static double Travel(double x, int percent)
    {
        double dead = percent / 100.0;
        return Math.Max(0, Math.Abs(x) - dead) / (1 - dead);
    }

    // The installed S2 receiver always applies plugin/drive.c travel().
    // Encode its inverse only for a confirmed drive. Walking reads raw degrees.
    internal static float Encode(double x, int percent)
    {
        if (percent == 2) return (float)x;
        double travel = Travel(x, percent);
        return travel == 0 ? 0 : (float)Math.CopySign(.02 + .98 * travel, x);
    }
}
