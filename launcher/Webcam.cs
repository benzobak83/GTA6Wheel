using System.Diagnostics;
using System.IO.MemoryMappedFiles;
using System.Text;

namespace GTA6Wheel.Launcher;

internal sealed class Webcam : IDisposable
{
    // The portable archive keeps the optional tracking files next to the launcher.
    private static readonly string Root = File.Exists(Path.Combine(AppContext.BaseDirectory, "Start-EyeTrack.cmd"))
        ? AppContext.BaseDirectory
        : Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../.."));
    private static readonly string Python = Path.Combine(Root, ".tracking", "Scripts", "python.exe");
    private static readonly string Script = Path.Combine(Root, "tracking", "tracker.py");
    internal static bool Bundled => File.Exists(Script) && File.Exists(Path.Combine(Root, "Start-EyeTrack.cmd"))
        && File.Exists(Path.Combine(Root, "tracking", "setup_ui.py"))
        && File.Exists(Path.Combine(Root, "tracking", "requirements.txt"))
        && File.Exists(Path.Combine(Root, "tracking", "options.json"));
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
        using var child = Process.Start(info) ?? throw new IOException("Не удалось запустить установку.");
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
            throw new IOException("Проверьте Python 3.12 x64 с командой py, доступ к сети и права записи в папку приложения."
                + (details.Length == 0 ? "" : "\n\n" + details[^Math.Min(details.Length, 650)..]));
    }

    private readonly Process process;
    internal readonly LookInput Input = new();
    private const string Active = "Обзор по положению головы активен";
    private volatile string state = "Подключение GENERAL WEBCAM…";
    private long received;

    private static Process Start(bool setup)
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
        if (setup) info.ArgumentList.Add("--setup");
        return Process.Start(info) ?? throw new IOException("Не удалось запустить трекер.");
    }

    internal static async Task Setup()
    {
        using var child = Start(true);
        var output = await child.StandardOutput.ReadToEndAsync();
        await child.WaitForExitAsync();
        if (child.ExitCode != 0)
            throw new IOException(output.StartsWith("error ") ? output[6..].Trim() : "Проверьте установку модуля камеры.");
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
                ? "Смотрите прямо, определяю центр…" : args.Data.StartsWith("error ")
                ? args.Data[6..] : "Лицо не видно";
        };
        process.BeginOutputReadLine();
    }

    internal string Poll()
    {
        if (process.HasExited) return "Камера отключена. " + state;
        if (Input.TakeRecenter())
        {
            try { process.StandardInput.WriteLine("center"); }
            catch (IOException) { return "Нет связи с камерой"; }
        }
        long stamp = Interlocked.Read(ref received);
        if (stamp > 0 && Stopwatch.GetElapsedTime(stamp).TotalSeconds > .5) return "Нет кадров";
        if (state != Active) return state;
        try
        {
            using var map = MemoryMappedFile.OpenExisting(DriveTelemetry.Name, MemoryMappedFileRights.Read);
            using var view = map.CreateViewAccessor(0, 0, MemoryMappedFileAccess.Read);
            if (view.Capacity < 136 || view.ReadUInt32(128) != LookInput.Magic)
                return "В игре старый плагин. Установите GTA6Wheel.asi из сборки Head Look.";
            return view.ReadInt32(132) switch
            {
                1 => Active,
                -1 => "Игра не приняла угол камеры. Проверьте vise.log.",
                _ => "Лицо видно. Обзор включается за рулём в активном окне игры."
            };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return "Лицо видно. Ожидаю подключения плагина Vodka.";
        }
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
