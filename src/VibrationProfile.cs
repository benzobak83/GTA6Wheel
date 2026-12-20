using System.Text.Json;

namespace GTA6Wheel;

// Amplitudes are tenths of one percent of the selected FFB limit.
// The road threshold is in thousandths of g. Copies of RoadSettings
// can safely share this immutable profile with the wheel thread.
internal sealed record VibrationProfile(int Idle = 22, int Peak = 44, int IdleHz = 9,
    int PeakHz = 15, int Threshold = 15, int Bump = 55)
{
    internal const int MaxAmplitude = 80, MinHz = 6, MaxHz = 24;
    internal const int MinThreshold = 5, MaxThreshold = 150;
    internal bool Valid => Idle is >= 0 and <= MaxAmplitude && Peak is >= 0 and <= MaxAmplitude &&
        Bump is >= 0 and <= MaxAmplitude && IdleHz is >= MinHz and <= MaxHz &&
        PeakHz is >= MinHz and <= MaxHz && Threshold is >= MinThreshold and <= MaxThreshold;

    private static string FileName(string directory) => Path.Combine(directory, "vibration-v1.json");

    internal static VibrationProfile Load(string directory)
    {
        try
        {
            string path = FileName(directory);
            if (File.Exists(path) &&
                JsonSerializer.Deserialize<VibrationProfile>(File.ReadAllText(path)) is { Valid: true } profile)
                return profile;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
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
