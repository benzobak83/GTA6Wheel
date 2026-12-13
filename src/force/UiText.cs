using System.Globalization;

namespace GTA6Wheel;

internal static class UiText
{
    internal static bool IsRussian => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ru";

    internal static string T(string english, string russian) => IsRussian ? russian : english;
}
