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
        File.WriteAllText(path, sample.ToJsonString());
        var values = LookProfile.Load(path)!;
        Assert.Equal(6, values.Count);
        Assert.Equal(55, values["eyes"]);
        values["eyes"] = 0;
        values["pulse"] = 1400;
        values["dead"] = -1;
        LookProfile.Save(path, values);
        var saved = JsonNode.Parse(File.ReadAllText(path))!;
        Assert.True(JsonNode.DeepEquals(sample["points"], saved["points"]));
        Assert.Equal("untouched", saved["extra"]!.GetValue<string>());
        var reloaded = LookProfile.Load(path)!;
        Assert.Equal(0, reloaded["eyes"]);
        Assert.Equal(1200, reloaded["pulse"]);
        Assert.Equal(10, reloaded["dead"]);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("[[0,0,0,0]]")]
    [InlineData("[1,2,3,4,5,6,7,8,9]")]
    public void InvalidCalibrationCannotBeReplacedByEditingSensitivity(string points)
    {
        var sample = Sample();
        sample["points"] = JsonNode.Parse(points);
        string original = sample.ToJsonString();
        File.WriteAllText(path, original);
        Assert.Null(LookProfile.Load(path));
        Assert.Throws<InvalidDataException>(() => LookProfile.Save(path, new Dictionary<string, int>()));
        Assert.Equal(original, File.ReadAllText(path));
    }

    [Fact]
    public void MissingOrUnreadableProfileRequiresCalibration()
    {
        Assert.Null(LookProfile.Load(path));
        File.WriteAllText(path, "{");
        Assert.Null(LookProfile.Load(path));
        var sample = Sample();
        sample["points"]![1]![2] = "unknown";
        File.WriteAllText(path, sample.ToJsonString());
        Assert.Null(LookProfile.Load(path));
    }
}
