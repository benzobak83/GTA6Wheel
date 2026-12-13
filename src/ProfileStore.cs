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

    internal static ProfileStore ForKit(string directory, WheelKit kit)
    {
        var store = new ProfileStore(Path.Combine(directory, "profiles", kit.Key));
        var legacy = new ProfileStore(directory);
        if (!File.Exists(store.FilePath) && File.Exists(legacy.FilePath))
        {
            try
            {
                var old = JsonSerializer.Deserialize<Profile>(File.ReadAllText(legacy.FilePath), Options)?.Device;
                if (old?.InstanceId == kit.Wheel.InstanceGuid && old.ProductId == kit.Wheel.ProductGuid &&
                    old.PedalInstanceId == kit.Pedals?.InstanceGuid && old.PedalProductId == kit.Pedals?.ProductGuid)
                    return legacy;
            }
            catch (JsonException) { /* Leave a damaged legacy file untouched. */ }
        }
        return store;
    }

    public Calibration Load(Configuration current)
    {
        try
        {
            using var file = File.OpenRead(FilePath);
            var profile = JsonSerializer.Deserialize<Profile>(file, Options);
            return new Calibration(profile ?? throw new InvalidDataException(T("The profile is empty.", "Профиль пуст.")), current);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException(T("The profile JSON is corrupt.", "Повреждён JSON профиля."), ex);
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
