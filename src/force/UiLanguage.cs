using System.Text.Json;

namespace GTA6Wheel;

internal static class UiLanguage
{
    private static readonly Lazy<Dictionary<string, string>> English = new(() =>
    {
        using var stream = typeof(UiLanguage).Assembly.GetManifestResourceStream("tracking.english.json")!;
        return JsonSerializer.Deserialize<Dictionary<string, string>>(stream)!;
    });

    internal static string Current { get; private set; } = "ru";
    private static string PreferencePath(string directory) => Path.Combine(directory, "language.txt");

    internal static void Load(string directory)
    {
        try
        {
            var path = PreferencePath(directory);
            if (!File.Exists(path)) path = Path.Combine(directory, "ui-language.txt");
            var choice = File.Exists(path) ? File.ReadAllText(path).Trim() : "system";
            Current = choice is "en" or "ru" ? choice :
                System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ru" ? "ru" : "en";
        }
        catch (IOException) { Current = "ru"; }
        catch (UnauthorizedAccessException) { Current = "ru"; }
    }

    internal static void Save(string directory, string language)
    {
        Directory.CreateDirectory(directory);
        string path = PreferencePath(directory);
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temp, language);
            File.Move(temp, path, overwrite: true);
            Current = language;
        }
        finally { File.Delete(temp); }
    }

    internal static string Localize(string text) =>
        Current == "en" ? English.Value.GetValueOrDefault(text, text) : text;

    internal static string LocalizeFormat(FormattableString text) =>
        string.Format(Localize(text.Format), text.GetArguments());
}
