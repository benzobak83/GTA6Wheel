using System.Diagnostics;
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
    internal static bool Available => File.Exists(Python) && File.Exists(Script);
    internal static bool Calibrated => File.Exists(Path.Combine(Program.DataDirectory(), "look-v1.json"));
    private readonly Process process;
    internal readonly LookInput Input = new();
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
            state = good ? "Трекинг работает" : args.Data.StartsWith("error ")
                ? args.Data[6..] : "Глаза не видны";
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
        return stamp > 0 && Stopwatch.GetElapsedTime(stamp).TotalSeconds > .5 ? "Нет кадров" : state;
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
