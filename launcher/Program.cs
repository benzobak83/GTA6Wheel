using System.Globalization;

namespace GTA6Wheel.Launcher;

internal static class LauncherProgram
{
    [STAThread]
    private static void Main()
    {
        ApplicationConfiguration.Initialize();
        var systemLanguage = CultureInfo.CurrentUICulture;
        var language = LanguagePreference.Load();
        MainForm.SessionView? view = null;
        while (true)
        {
            LanguagePreference.Apply(language, systemLanguage);
            using var form = new MainForm(language, view);
            Application.Run(form);
            if (form.LanguageChange is not { } change) break;
            (language, view) = change;
        }
    }
}
