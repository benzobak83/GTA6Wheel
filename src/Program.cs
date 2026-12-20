using static GTA6Wheel.UiLanguage;
using System.Text;
using System.Diagnostics;
using SharpGen.Runtime;

namespace GTA6Wheel;

internal static class Program
{
    private static int Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (!string.IsNullOrEmpty(local)) UiLanguage.Load(Path.Combine(local, "GTA6Wheel"));
        if (args is ["--demo"])
        {
            Demo(Console.Out);
            return 0;
        }
        bool withForce = args is ["--ffb"] or ["--ffb-road"];
        if (!withForce && args is not ([] or ["--devices"] or ["--diagnose"] or ["--calibrate"] or ["--axes"] or ["--bridge"] or ["--drive"]))
        {
            Console.Error.WriteLine(Localize("Запуск без параметров или с одним из --devices, --diagnose, --axes, --calibrate, --demo, --bridge, --drive, --ffb, --ffb-road."));
            return 2;
        }

        try
        {
            if (args is ["--devices"])
            {
                var devices = WheelDiscovery.Scan();
                foreach (var d in devices)
                    Console.WriteLine($"{WheelDiscovery.Name(d)} · {d.Type} · {d.InstanceGuid}");
                var kit = new DeviceStore(DataDirectory()).LoadChoice().Resolve(devices);
                Console.WriteLine(LocalizeFormat($"Выбрано — {kit.Summary}"));
                return 0;
            }
            using var wheel = new DirectInputWheel(Console.Out);
            var current = wheel.Configuration;
            var sample = wheel.InitialReading();
            if (args is ["--axes"])
            {
                Monitor(wheel, values => string.Join("  ", current.Axes.Select((a, i) =>
                    $"{(a.UsbPedal ? Localize("Педали") : Localize("Руль"))}.{a.Name}={values[i],5}")));
                return 0;
            }
            Console.WriteLine(Localize("Оси DirectInput — ") + string.Join(", ",
                current.Axes.Select((a, i) => $"{(a.UsbPedal ? Localize("Педали") : Localize("Руль"))}.{a.Name}={sample[i]} [{a.Minimum}…{a.Maximum}]")));
            if (args is ["--diagnose"]) return 0;

            var store = ProfileStore.ForKit(DataDirectory(), wheel.Kit);
            if (withForce || args is ["--bridge"] or ["--drive"])
            {
                var validated = store.Load(current);
                var lens = FovProfile.Load(DataDirectory());
                using var bridge = new DriveBridge(validated, drive: args[0] != "--bridge", buttons: () => wheel.Buttons, fov: () => lens);
                if (withForce) Console.WriteLine(Localize("FFB Road · двигатель, передачи, заносы, неровности, удары и повреждения."));
                bool interactive = withForce && !Console.IsInputRedirected && !Console.IsOutputRedirected;
                int limit = interactive ? ChooseLimit(Prompt) : 0;
                var read = wheel.StartPolling();
                if (!interactive) bridge.Run(read);
                else RunFeedback(bridge, wheel, validated.Profile, read, limit, DataDirectory());
                return 0;
            }
            Calibration? calibration = null;
            if (args.Length == 0)
            {
                try
                {
                    calibration = store.Load(current);
                    Console.WriteLine(LocalizeFormat($"Загружен профиль {store.FilePath}"));
                }
                catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
                {
                    Console.WriteLine(Localize("Профиль ещё не создан."));
                }
                catch (InvalidDataException ex)
                {
                    Console.WriteLine(LocalizeFormat($"Профиль отклонён. {ex.Message}"));
                }
            }
            if (calibration is null)
            {
                Console.WriteLine(Localize("Калибровка. Для отмены введите Q и нажмите Enter."));
                calibration = Calibrate(current, store, wheel.Read, Prompt);
                Console.WriteLine(LocalizeFormat($"Профиль сохранён и проверен. Файл — {store.FilePath}"));
            }
            Console.WriteLine(LocalizeFormat($"Диапазон руля {calibration.Profile.Degrees}°. Повторная калибровка через --calibrate."));
            Monitor(wheel, values => Format(calibration.Map(values)));
            return 0;
        }
        catch (OperationCanceledException)
        {
            Console.WriteLine(Localize("Калибровка отменена. Профиль не изменён."));
            return 0;
        }
        catch (SharpGenException ex)
        {
            Console.Error.WriteLine(LocalizeFormat($"Данные DirectInput недоступны (0x{ex.ResultCode.Code:X8}). Проверьте подключение и доступ к базе."));
        }
        catch (Exception ex) when (ex is InvalidOperationException or InvalidDataException or IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine(LocalizeFormat($"Работа остановлена. {ex.Message}"));
        }
        if (!Console.IsInputRedirected && !Console.IsOutputRedirected && !Console.IsErrorRedirected)
            Prompt(Localize("Нажмите Enter для выхода."));
        return 1;
    }

    private static string? Prompt(string message)
    {
        Console.Write(message + " ");
        return Console.ReadLine();
    }

    internal const int DefaultLimit = 7500;

    internal static string DataDirectory()
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrEmpty(local))
            throw new IOException(Localize("Недоступен каталог LOCALAPPDATA."));
        return Path.Combine(local, "GTA6Wheel");
    }

    internal static int ChooseLimit(Func<string, string?> prompt)
    {
        const int maxPercent = ForceFeedback.Ceiling / 100;
        var value = prompt(LocalizeFormat($"FFB [ВКЛ]   Enter — ВКЛ {DefaultLimit / 100}%   |   0 — ВЫКЛ   |   1–{maxPercent} — сила в %"))?.Trim().ToLowerInvariant();
        if (value is "" or "вкл" or "on") return DefaultLimit;
        if (value is null or "0" or "выкл" or "off") return 0;
        if (value.EndsWith('%')) value = value[..^1].TrimEnd();
        if (!int.TryParse(value, out int percent) || percent is < 1 or > maxPercent)
        {
            Console.WriteLine(Localize("Неверное значение. FFB выключен."));
            return 0;
        }
        return percent * 100;
    }

    internal static void RunFeedback(DriveBridge bridge, DirectInputWheel wheel, Profile profile,
        Func<int[]> read, int limit, string directory, WaitHandle? stop = null,
        Action<string>? report = null, FeedbackControls? controls = null)
    {
        StreamWriter? log = null;
        ForceFeedback? feedback = null;
        string? feedbackError = null;
        try
        {
            string path = Path.Combine(directory, $"force-road-{DateTime.UtcNow:yyyyMMdd-HHmmss-fffffff}.csv");
            log = new StreamWriter(new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read));
            log.WriteLine("utc,qpc,hz,game,bridge,trip,profile,frame,kmh,steering,centering,damping,command,limit,ageMs,driverCommand" +
                ",motion,forwardMps,sideMps,yawRadSec,lateralG,verticalG,contact,slipRad,target,slide,fx,fy,fz,vx,vy,vz,allWheels,collision,bodyHealth,tyres,hit,surface,flat,pull,detail,rpm,engine,shift,traction,understeer");
            log.Flush();
            int selected = limit == 0 ? DefaultLimit : limit;
            if (stop is null)
            {
                Console.WriteLine(LocalizeFormat($"В терминале без Enter   1 — ВКЛ {selected / 100}%   |   0 — ВЫКЛ   |   F9 — экстренная остановка в игре."));
                Console.WriteLine(Localize("Клавиши Road в терминале · каждое нажатие меняет уровень 100 → 75 → 50 → 25 → 0 → 100%."));
                Console.WriteLine(new RoadSettings());
            }
            Console.WriteLine(LocalizeFormat($"Журнал {path}"));
            feedback = new ForceFeedback(() => wheel.OpenForce(profile), selected, log,
                Stopwatch.Frequency, startEnabled: limit > 0, terminal: stop is null, controls: controls);
        }
        catch (Exception ex) when (ex is SharpGenException or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            feedbackError = LocalizeFormat($"FFB недоступен. Только ввод при исправных осях. {ex.Message}");
            (report ?? Console.Error.WriteLine)(feedbackError);
        }
        using (log)
        using (feedback)
        {
            if (stop is null) bridge.Run(read, feedback);
            else bridge.Run(read, feedback, stop, report!, feedbackError: feedbackError);
        }
    }

    internal static Calibration Calibrate(Configuration current, ProfileStore store,
        Func<int[]> read, Func<string, string?> prompt)
    {
        string Ask(string message)
        {
            string? reply = prompt(message)?.Trim();
            if (reply is null || reply.Equals("q", StringComparison.OrdinalIgnoreCase))
                throw new OperationCanceledException();
            return reply;
        }

        int[] Capture(string position)
        {
            Ask(LocalizeFormat($"{position} Удерживая положение, нажмите Enter."));
            return read();
        }

        int degrees;
        while (!int.TryParse(Ask(Localize("Введите фактический угол из драйвера в градусах (40–2160).")), out degrees)
               || !Calibration.ValidAngle(degrees))
            Console.WriteLine(Localize("Нужно целое число от 40 до 2160."));

        bool replace = File.Exists(store.FilePath);
        Console.WriteLine(replace
            ? Localize("Перед заменой профиля потребуется подтверждение.")
            : Localize("Первый профиль сохранится автоматически после пяти успешных замеров."));
        while (true)
        {
            var samples = CalibrationSteps.Select((step, index) => Capture($"{index + 1}/5 {Localize(step)}")).ToArray();
            var profile = CreateProfile(current, degrees, samples);
            Calibration calibration;
            try
            {
                calibration = new Calibration(profile, current);
            }
            catch (InvalidDataException ex)
            {
                Ask(LocalizeFormat($"Профиль не сохранён. {ex.Message}\nEnter — повторить замеры, Q — выйти."));
                continue;
            }
            if (replace)
            {
                if (Ask(LocalizeFormat($"Заменить профиль на новый ({degrees}°)? Enter для сохранения, Q для отмены.")).Length != 0)
                    throw new OperationCanceledException();
                calibration.Map(read());
            }
            store.Save(profile, current, overwrite: replace);
            return store.Load(current);
        }
    }

    internal static IReadOnlyList<string> CalibrationSteps { get; } =
    [
        "Выставьте руль по центру и отпустите все педали, включая сцепление.",
        "Поверните руль до левого упора. Педали отпущены.",
        "Поверните руль до правого упора. Педали отпущены.",
        "Верните руль в центр и полностью нажмите только газ.",
        "Отпустите газ. Оставьте руль в центре и полностью нажмите только тормоз."
    ];

    internal static Profile CreateProfile(Configuration current, int degrees, IReadOnlyList<int[]> samples) =>
        new(Profile.CurrentVersion, current, degrees, samples[0], samples[1], samples[2], samples[3], samples[4]);

    private static void Monitor(DirectInputWheel wheel, Func<int[], string> format)
    {
        Console.WriteLine(Localize("Монитор осей. Для выхода нажмите Esc или Q."));
        do
        {
            string line = format(wheel.Read());
            if (Console.IsInputRedirected || Console.IsOutputRedirected)
            {
                Console.WriteLine(line);
                return;
            }
            Console.Write("\r" + line);
            Thread.Sleep(50);
        } while (!Console.KeyAvailable || Console.ReadKey(intercept: true).Key is not (ConsoleKey.Escape or ConsoleKey.Q));
        Console.WriteLine();
    }

    private static string Format(Reading value) =>
        LocalizeFormat($"Руль {value.Steering * 100,4:+0;-0;0}%   Газ {value.Gas * 100,3:0}%   Тормоз {value.Brake * 100,3:0}%");

    internal static void Demo(TextWriter output)
    {
        output.WriteLine(Localize("Демонстрация на искусственных замерах. Устройство и файлы профиля не используются."));
        var configuration = new Configuration(Guid.Parse("00000000-0000-0000-0000-000000000001"),
            Guid.Parse("00000000-0000-0000-0000-000000000002"),
            [new("X", 0, 0, 1000), new("Y", 1, 0, 1000), new("RotationZ", 2, 0, 1000)]);
        var profile = new Profile(Profile.CurrentVersion, configuration, 900,
            [480, 0, 1000], [0, 0, 1000], [1000, 0, 1000], [480, 0, 0], [480, 1000, 1000]);
        var calibration = new Calibration(profile, configuration);
        int[][] samples = [profile.Left, profile.Neutral, profile.Right,
            [480, 0, 750], [480, 0, 500], profile.Gas, profile.Neutral,
            [480, 250, 1000], [480, 500, 1000], profile.Brake, profile.Neutral];
        foreach (var sample in samples)
            output.WriteLine(Format(calibration.Map(sample)));
    }
}
