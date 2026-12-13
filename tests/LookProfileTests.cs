using System.Text.Json;
using System.Text.Json.Nodes;
using Xunit;

namespace GTA6Wheel;

public sealed class LookProfileTests : IDisposable
{
    private readonly string path = Path.Combine(Path.GetTempPath(), $"look-{Guid.NewGuid():N}.json");
    public void Dispose() => File.Delete(path);

    private static JsonObject Sample()
    {
        var fields = new JsonObject();
        foreach (var (key, option) in LookProfile.Options) fields[key] = option.Initial;
        fields["points"] = JsonSerializer.SerializeToNode(Enumerable.Range(0, 9)
            .Select(i => new double[] { i * .01, -.2, .04, .5 }));
        fields["extra"] = "untouched";
        return fields;
    }

    [Fact]
    public void SettingsCanChangeWithoutLosingCalibration()
    {
        var sample = Sample();
        sample.Remove("horizontal");
        sample.Remove("gazeHorizontal");
        File.WriteAllText(path, sample.ToJsonString());
        var values = LookProfile.Load(path)!;
        Assert.Equal(9, values.Count);
        Assert.Equal(0, values["gaze"]);
        Assert.Equal(18, values["pitchGain"]);
        Assert.Equal(0, values["horizontal"]);
        Assert.Equal(1, values["gazeHorizontal"]);
        values["gazeHorizontal"] = 0;
        values["horizontal"] = 1;
        Assert.False(values.ContainsKey("eyes"));
        values["yaw"] = 140;
        values["dead"] = -1;
        LookProfile.Save(path, values);
        var saved = JsonNode.Parse(File.ReadAllText(path))!;
        Assert.True(JsonNode.DeepEquals(sample["points"], saved["points"]));
        Assert.Equal("untouched", saved["extra"]!.GetValue<string>());
        var reloaded = LookProfile.Load(path)!;
        Assert.Equal(1, reloaded["horizontal"]);
        Assert.Equal(0, reloaded["gazeHorizontal"]);
        Assert.Equal(110, reloaded["yaw"]);
        Assert.Equal(0, reloaded["dead"]);
    }

    [Fact]
    public void MigratesOnlyCalibrationAndLeavesOriginalProfileAlone()
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            string old = Path.Combine(folder.FullName, "look-v1.json");
            string current = Path.Combine(folder.FullName, "look-pose-v1.json");
            var sample = Sample();
            sample["head"] = 85;
            sample.Remove("yaw");
            var original = sample.ToJsonString();
            File.WriteAllText(old, original);
            var values = LookProfile.Load(current)!;
            Assert.Equal(300, values["head"]);
            Assert.False(File.Exists(current));
            values["head"] = 100;
            LookProfile.Save(current, values);
            Assert.Equal(100, LookProfile.Load(current)!["head"]);
            Assert.Equal(original, File.ReadAllText(old));
        }
        finally { folder.Delete(true); }
    }

    [Theory]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("[[0,0,0,0]]")]
    [InlineData("[1,2,3,4,5,6,7,8,9]")]
    public void LegacyEyeSamplesAreIgnored(string points)
    {
        var sample = Sample();
        sample["points"] = JsonNode.Parse(points);
        string original = sample.ToJsonString();
        File.WriteAllText(path, original);
        Assert.Equal(2, LookProfile.Load(path)!["dead"]);
        Assert.Equal(original, File.ReadAllText(path));
    }

    [Fact]
    public void MissingProfileUsesHeadDefaults()
    {
        Assert.Equal(81, LookProfile.Load(path)!["smooth"]);
        File.WriteAllText(path, "{");
        Assert.Null(LookProfile.Load(path));
    }
}
