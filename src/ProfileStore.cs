using System.Text.Json;
using System.Text.Json.Serialization;

namespace GTA6Wheel;

internal sealed class ProfileStore(string directory)
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        IgnoreReadOnlyProperties = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    public string FilePath { get; } = Path.Combine(directory, "profile.json");

    public Calibration Load(Configuration current)
    {
        try
        {
            using var file = File.OpenRead(FilePath);
            var profile = JsonSerializer.Deserialize<Profile>(file, Options);
            return new Calibration(profile ?? throw new InvalidDataException("Профиль пуст."), current);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("Повреждён JSON профиля.", ex);
        }
    }

    public void Save(Profile profile, Configuration current, bool overwrite = true)
    {
        _ = new Calibration(profile, current);
        Directory.CreateDirectory(directory);
        string temporary = Path.Combine(directory, $"{Guid.NewGuid():N}.tmp");
        try
        {
            using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(file, profile, Options);
                file.Flush(flushToDisk: true);
            }
            File.Move(temporary, FilePath, overwrite);
        }
        finally
        {
            File.Delete(temporary);
        }
    }
}
