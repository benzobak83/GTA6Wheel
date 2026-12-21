using static GTA6Wheel.UiLanguage;
using System.Diagnostics;
using System.Text;

namespace GTA6Wheel.Launcher;

// The portable exe lives above Data. Source builds keep plugin beside the exe
// and use the repository's tracking scripts.
internal static class LauncherFiles
{
    private static readonly string Data = Path.Combine(AppContext.BaseDirectory, "Data");
    internal static readonly string Root = Directory.Exists(Data) ? Data : AppContext.BaseDirectory;

    // Fall back to the source tree only for a development build.
    internal static string TrackingRoot
    {
        get
        {
            if (Root == Data || File.Exists(Path.Combine(Root, "Start-EyeTrack.cmd"))) return Root;
            string source = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../.."));
            return File.Exists(Path.Combine(source, "launcher", "GTA6Wheel.Launcher.csproj")) ? source : Root;
        }
    }
}

internal sealed class Webcam : ILookSource
{
    private static readonly string Root = LauncherFiles.TrackingRoot;
    private static readonly string Python = Path.Combine(Root, ".tracking", "Scripts", "python.exe");
    private static readonly string Script = Path.Combine(Root, "tracking", "tracker.py");
    internal static bool Bundled => File.Exists(Script) && File.Exists(Path.Combine(Root, "Start-EyeTrack.cmd"))
        && File.Exists(Path.Combine(Root, "tracking", "setup_ui.py"))
        && File.Exists(Path.Combine(Root, "tracking", "requirements.txt"))
        && File.Exists(Path.Combine(Root, "tracking", "options.json"))
        && File.Exists(Path.Combine(Root, "tracking", "english.json"));
    internal static bool Available => Bundled && File.Exists(Python) && File.Exists(Path.Combine(Root, ".tracking", "ready"));
    internal static string ProfilePath => Path.Combine(Program.DataDirectory(), "look-pose-v1.json");

    internal static async Task Install(CancellationToken token)
    {
        var info = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"),
            "/d /c Start-EyeTrack.cmd --install-only")
        {
            WorkingDirectory = Root, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardError = true, StandardErrorEncoding = Encoding.UTF8,
            RedirectStandardOutput = true
        };
        using var child = Process.Start(info) ?? throw new IOException(Localize("Не удалось запустить установку."));
        child.BeginOutputReadLine();
        var errors = child.StandardError.ReadToEndAsync();
        try { await child.WaitForExitAsync(token); }
        catch (OperationCanceledException)
        {
            if (!child.HasExited) child.Kill(entireProcessTree: true);
            await child.WaitForExitAsync();
            throw;
        }
        string details = (await errors).Trim();
        if (child.ExitCode != 0 || !Available)
            throw new IOException(Localize("Проверьте Python 3.12 x64 с командой py, доступ к сети и права записи в папку приложения.")
                + (details.Length == 0 ? "" : "\n\n" + details[^Math.Min(details.Length, 650)..]));
    }

    private readonly Process process;
    public LookInput Input { get; } = new();
    private static string Active => Localize("Обзор по положению головы активен");
    private volatile string state = Localize("Подключение камеры…");
    private long received;

    private static Process Start(bool setup, bool calibrateEyes = false)
    {
        var info = new ProcessStartInfo(Python)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true,
            RedirectStandardOutput = true, StandardOutputEncoding = Encoding.UTF8,
            WorkingDirectory = Path.GetDirectoryName(Script)!
        };
        info.ArgumentList.Add("-X");
        info.ArgumentList.Add("utf8");
        info.ArgumentList.Add(Script);
        info.Environment["GTA6WHEEL_LANGUAGE"] = UiLanguage.Current;
        if (setup) info.ArgumentList.Add("--setup");
        if (calibrateEyes) info.ArgumentList.Add("--calibrate-eyes");
        return Process.Start(info) ?? throw new IOException(Localize("Не удалось запустить трекер."));
    }

    internal static async Task Setup(bool calibrateEyes = false)
    {
        using var child = Start(true, calibrateEyes);
        var output = await child.StandardOutput.ReadToEndAsync();
        await child.WaitForExitAsync();
        if (child.ExitCode != 0)
            throw new IOException(output.StartsWith("error ") ? output[6..].Trim() : Localize("Проверьте установку модуля камеры."));
    }

    internal Webcam()
    {
        process = Start(false);
        process.OutputDataReceived += (_, args) =>
        {
            bool good = Input.Accept(args.Data);
            if (args.Data == null) return;
            Interlocked.Exchange(ref received, Stopwatch.GetTimestamp());
            state = good ? Active : args.Data == "centering"
                ? Localize("Смотрите прямо, определяю центр…") : args.Data.StartsWith("error ")
                ? args.Data[6..] : Localize("Лицо не видно");
        };
        process.BeginOutputReadLine();
    }

    public string Poll()
    {
        if (process.HasExited) return Localize("Камера отключена. ") + state;
        if (Input.TakeRecenter())
        {
            try { process.StandardInput.WriteLine("center"); }
            catch (IOException) { return Localize("Нет связи с камерой"); }
        }
        long stamp = Interlocked.Read(ref received);
        if (stamp > 0 && Stopwatch.GetElapsedTime(stamp).TotalSeconds > .5) return Localize("Нет кадров");
        return state == Active ? LookStatus.PluginStatus() : state;
    }

    public void Dispose()
    {
        try
        {
            process.StandardInput.Close();
            if (!process.WaitForExit(1500)) process.Kill();
        }
        catch (InvalidOperationException) { }
        finally { process.Dispose(); }
    }
}
