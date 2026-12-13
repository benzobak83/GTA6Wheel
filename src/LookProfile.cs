using System.Text.Json;
using System.Text.Json.Nodes;

namespace GTA6Wheel;

// Keep the calibration samples and any extra fields owned by the Python tracker.
internal static class LookProfile
{
    internal record Option(string Label, string LabelEn, int Initial, int Min, int Max) { internal string DisplayLabel => T(LabelEn, Label); }
    internal static readonly IReadOnlyDictionary<string, Option> Options = LoadOptions();

    private static Dictionary<string, Option> LoadOptions()
    {
        using var stream = typeof(LookProfile).Assembly.GetManifestResourceStream("tracking.options.json")!;
        return JsonSerializer.Deserialize<Dictionary<string, Option>>(stream, new JsonSerializerOptions
            { PropertyNameCaseInsensitive = true })!;
    }

    private static JsonObject? Read(string path)
    {
        try
        {
            var data = File.Exists(path) ? JsonNode.Parse(File.ReadAllText(path)) as JsonObject : new JsonObject();
            if (data == null) return null;
            foreach (var (key, option) in Options)
                if (!data.ContainsKey(key)) data[key] = option.Initial;
            return Options.Keys.All(k => data[k] is JsonValue n && n.TryGetValue<int>(out _)) ? data : null;
        }
        catch (JsonException) { return null; }
        catch (ArgumentException) { return null; } // duplicate properties
    }

    internal static Dictionary<string, int>? Load(string path)
    {
        var data = Read(path);
        return data == null ? null : Options.ToDictionary(p => p.Key,
            p => Math.Clamp(data[p.Key]!.GetValue<int>(), p.Value.Min, p.Value.Max));
    }

    internal static void Save(string path, IReadOnlyDictionary<string, int> values)
    {
        var data = Read(path) ?? throw new InvalidDataException(T("Open the preview and save your Head Look settings.", "Откройте предпросмотр и сохраните параметры обзора."));
        foreach (var (key, option) in Options)
            data[key] = Math.Clamp(values[key], option.Min, option.Max);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temp, data.ToJsonString());
            File.Move(temp, path, overwrite: true);
        }
        finally { File.Delete(temp); }
    }
}
