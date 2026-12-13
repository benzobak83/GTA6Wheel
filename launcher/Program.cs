namespace GTA6Wheel.Launcher;

internal static class LauncherProgram
{
    [STAThread]
    private static void Main()
    {
        ApplicationConfiguration.Initialize();
        Application.Run(new MainForm());
    }
}
