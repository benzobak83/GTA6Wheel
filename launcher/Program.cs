namespace GTA6Wheel.Launcher;

internal static class LauncherProgram
{
    [STAThread]
    private static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        UiLanguage.Load(Program.DataDirectory());
        while (true)
        {
            string language = UiLanguage.Current;
            using var form = new MainForm(detectOnStartup: !args.Contains("--no-detect"));
            Application.Run(form);
            if (UiLanguage.Current == language) break;
        }
    }
}
