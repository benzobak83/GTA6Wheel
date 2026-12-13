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
        using var child = Process.Start(info) ?? throw new IOException(T("Could not start installation.", "Не удалось запустить установку."));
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
            throw new IOException(T("Check that Python 3.12 x64 and the py command are available, that you have internet access, and that you can write to the application folder.", "Проверьте Python 3.12 x64 с командой py, доступ к сети и права записи в папку приложения.")
                + (details.Length == 0 ? "" : "\n\n" + details[^Math.Min(details.Length, 650)..]));
    }

    private readonly Process process;
    internal readonly LookInput Input = new();
    private static string Active => T("Head Look is active", "Обзор по положению головы активен");
    private static string WaitingForTelemetry => T("Face detected. Waiting for game data. Enter story mode.", "Лицо видно. Ожидаю данные от игры. Зайдите в одиночный сюжет.");
    private volatile string state = T("Connecting to GENERAL WEBCAM…", "Подключение GENERAL WEBCAM…");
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
        info.Environment["GTA6WHEEL_LANGUAGE"] = IsRussian ? "ru" : "en";
        if (setup) info.ArgumentList.Add("--setup");
        if (calibrateEyes) info.ArgumentList.Add("--calibrate-eyes");
        return Process.Start(info) ?? throw new IOException(T("Could not start the tracker.", "Не удалось запустить трекер."));
    }

    internal static async Task Setup(bool calibrateEyes = false)
    {
        using var child = Start(true, calibrateEyes);
        var output = await child.StandardOutput.ReadToEndAsync();
        await child.WaitForExitAsync();
        if (child.ExitCode != 0)
            throw new IOException(output.StartsWith("error ") ? output[6..].Trim() : T("Check the tracking module installation.", "Проверьте установку модуля камеры."));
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
                ? T("Look straight ahead while the tracker finds the center…", "Смотрите прямо, определяю центр…") : args.Data.StartsWith("error ")
                ? args.Data[6..] : T("No face detected", "Лицо не видно");
        };
        process.BeginOutputReadLine();
    }

    internal string Poll()
    {
        if (process.HasExited) return T("Camera disconnected. ", "Камера отключена. ") + state;
        if (Input.TakeRecenter())
        {
            try { process.StandardInput.WriteLine("center"); }
            catch (IOException) { return T("Camera connection lost", "Нет связи с камерой"); }
        }
        long stamp = Interlocked.Read(ref received);
        if (stamp > 0 && Stopwatch.GetElapsedTime(stamp).TotalSeconds > .5) return T("No camera frames", "Нет кадров");
        return state == Active ? PluginStatus(DriveTelemetry.Name) : state;
    }

    private static string PluginStatus(string name)
    {
        const int poseOffset = 128;
        const int poseStatusOffset = poseOffset + sizeof(uint);
        try
        {
            using var map = MemoryMappedFile.OpenExisting(name, MemoryMappedFileRights.Read);
            using var view = map.CreateViewAccessor(0, 0, MemoryMappedFileAccess.Read);
            if (view.Capacity < DriveTelemetry.Size) return WaitingForTelemetry;
            ulong sequence = view.ReadUInt64(0);
            if (sequence == 0 || (sequence & 1) != 0) return WaitingForTelemetry;

            Thread.MemoryBarrier();
            uint protocol = view.ReadUInt32(8);
            uint version = view.ReadUInt32(12);
            uint pose = view.Capacity >= poseStatusOffset + sizeof(int) ? view.ReadUInt32(poseOffset) : 0;
            int poseStatus = pose == LookInput.Magic ? view.ReadInt32(poseStatusOffset) : 0;
            Thread.MemoryBarrier();
            if (sequence != view.ReadUInt64(0) || protocol != DriveTelemetry.Protocol || version != 1)
                return WaitingForTelemetry;
            if (pose != LookInput.Magic)
                return T("The game is using an old plugin. Install GTA6Wheel.asi from the Head Look build.", "В игре старый плагин. Установите GTA6Wheel.asi из сборки Head Look.");
            return poseStatus switch
            {
                1 => Active,
                -1 => T("The game rejected the camera angle. Check vise.log.", "Игра не приняла угол камеры. Проверьте vise.log."),
                _ => T("Face detected. Head Look activates behind the wheel while the game is in focus.", "Лицо видно. Обзор включается за рулём в активном окне игры.")
            };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return T("Face detected. Waiting for the Vodka plugin to connect.", "Лицо видно. Ожидаю подключения плагина Vodka.");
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
