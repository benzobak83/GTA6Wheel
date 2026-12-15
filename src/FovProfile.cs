using System.Text.Json;

namespace GTA6Wheel;

// Horizontal degrees at 16:9, matching Vodka's native first-person setting.
internal sealed record FovProfile(bool Enabled = true, int Base = 90, int Peak = 110,
    int StartKmh = 20, int EndKmh = 160, int SmoothMs = 350)
{
    internal const uint Magic = 0x31564f46;
    internal const int MinAngle = 70;
    internal bool Valid => Base >= MinAngle && Base <= Peak && Peak <= 120 &&
        StartKmh >= 0 && StartKmh < EndKmh && EndKmh <= 400 && SmoothMs is >= 50 and <= 2000;

    private static string FileName(string directory) => Path.Combine(directory, "fov-native.json");

    internal static FovProfile Load(string directory)
    {
        try
        {
            string path = FileName(directory);
            // Only v1 shares the native scale. Never reinterpret v2 vertical degrees.
            if (!File.Exists(path) && !File.Exists(Path.Combine(directory, "fov-v2.json")))
                path = Path.Combine(directory, "fov-v1.json");
            if (!File.Exists(path)) return new();
            if (JsonSerializer.Deserialize<FovProfile>(File.ReadAllText(path)) is { Valid: true } profile)
                return profile;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
        return new(Enabled: false);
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
