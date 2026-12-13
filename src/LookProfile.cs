using System.Text.Json;
using System.Text.Json.Nodes;

namespace GTA6Wheel;

// Keep the calibration samples and any extra fields owned by the Python tracker.
internal static class LookProfile
{
    internal record Option(string Label, string LabelEn, int Initial, int Min, int Max)
    {
        internal string DisplayLabel => T(LabelEn, Label);
    }
    internal static readonly IReadOnlyDictionary<string, Option> Options = LoadOptions();

    private static Dictionary<string, Option> LoadOptions()
    {
        using var stream = typeof(LookProfile).Assembly.GetManifestResourceStream("tracking.options.json")!;
        return JsonSerializer.Deserialize<Dictionary<string, Option>>(stream, new JsonSerializerOptions
            { PropertyNameCaseInsensitive = true })!;
    }

    private static JsonObject? Read(string path)
    {
        bool import = !File.Exists(path) && Path.GetFileName(path) == "look-pose-v1.json";
        if (import) path = Path.Combine(Path.GetDirectoryName(path)!, "look-v1.json");
        if (!File.Exists(path)) return null;
        try
        {
            if (JsonNode.Parse(File.ReadAllText(path)) is not JsonObject data ||
                data["points"] is not JsonArray { Count: 9 } points ||
                !points.All(row => row is JsonArray { Count: 4 } values &&
                    values.All(v => v is JsonValue n && n.TryGetValue<double>(out var d) && double.IsFinite(d)))) return null;
            if (import)
            {
                data = new JsonObject { ["points"] = points.DeepClone() };
                foreach (var (key, option) in Options) data[key] = option.Initial;
            }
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
        var data = Read(path) ?? throw new InvalidDataException(T("Calibrate gaze tracking first.", "Сначала пройдите калибровку взгляда."));
        foreach (var (key, option) in Options)
            data[key] = Math.Clamp(values[key], option.Min, option.Max);
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temp, data.ToJsonString());
            File.Move(temp, path, overwrite: true);
        }
        finally { File.Delete(temp); }
    }
}
