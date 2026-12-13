using System.Globalization;

namespace GTA6Wheel;

internal enum LanguageChoice { System, Russian, English }

internal static class LanguagePreference
{
    private static string FilePath => Path.Combine(Program.DataDirectory(), "ui-language.txt");

    internal static LanguageChoice Load()
    {
        try
        {
            return File.ReadAllText(FilePath).Trim() switch
            {
                "ru" => LanguageChoice.Russian,
                "en" => LanguageChoice.English,
                _ => LanguageChoice.System
            };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return LanguageChoice.System;
        }
    }

    internal static void Save(LanguageChoice choice)
    {
        string path = FilePath;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, choice switch
            {
                LanguageChoice.Russian => "ru",
                LanguageChoice.English => "en",
                _ => "system"
            });
            File.Move(temporary, path, overwrite: true);
        }
        finally { File.Delete(temporary); }
    }

    internal static void Apply(LanguageChoice choice, CultureInfo systemLanguage)
    {
        string language = choice switch
        {
            LanguageChoice.Russian => "ru",
            LanguageChoice.English => "en",
            _ => systemLanguage.TwoLetterISOLanguageName
        };
        var culture = CultureInfo.GetCultureInfo(language == "ru" ? "ru-RU" : "en-US");
        CultureInfo.CurrentUICulture = CultureInfo.DefaultThreadCurrentUICulture = culture;
    }
}
