using System.Text.Json;

namespace GTA6Wheel;

// Vibration amplitudes are tenths of one percent of the selected FFB limit.
// Kickback is in whole percent and stays off for legacy profiles.
// The road threshold is in thousandths of g. Copies of RoadSettings
// can safely share this immutable profile with the wheel thread.
internal sealed record VibrationProfile(int Idle = 22, int Peak = 44, int IdleHz = 9,
    int PeakHz = 15, int Threshold = 15, int Bump = 55, int Kickback = 0)
{
    internal static readonly VibrationProfile DrivingDefaults = new(
        Idle: 34, Peak: 64, IdleHz: 12, PeakHz: 17, Threshold: 150, Bump: 500, Kickback: 15);
    internal const int MaxAmplitude = 80, MinHz = 6, MaxHz = 24;
    internal const int MinThreshold = 5, MaxThreshold = 150;
    internal const int MaxKickback = 50;
    internal const int MaxBump = MaxKickback * 10;
    internal bool Valid => Idle is >= 0 and <= MaxAmplitude && Peak is >= 0 and <= MaxAmplitude &&
        Bump is >= 0 and <= MaxBump && IdleHz is >= MinHz and <= MaxHz &&
        PeakHz is >= MinHz and <= MaxHz && Threshold is >= MinThreshold and <= MaxThreshold &&
        Kickback is >= 0 and <= MaxKickback;

    private static string FileName(string directory) => Path.Combine(directory, "vibration-v1.json");

    internal static VibrationProfile Load(string directory, VibrationProfile? fallback = null)
    {
        try
        {
            string path = FileName(directory);
            if (JsonSerializer.Deserialize<VibrationProfile>(File.ReadAllText(path)) is { Valid: true } profile)
                return profile;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return fallback ?? new();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
        // A damaged profile must not silently enable kickback or maximum bumps.
        return new();
    }

    internal void Save(string directory)
    {
        if (!Valid) throw new InvalidDataException();
        Directory.CreateDirectory(directory);
        string path = FileName(directory), temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temp, JsonSerializer.Serialize(this));
            File.Move(temp, path, overwrite: true);
        }
        finally { File.Delete(temp); }
    }
}
