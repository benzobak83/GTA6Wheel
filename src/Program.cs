using System.Text;
using System.Diagnostics;
using System.Globalization;
using SharpGen.Runtime;

namespace GTA6Wheel;

internal static class Program
{
    private static int Main(string[] args)
    {
        LanguagePreference.Apply(LanguagePreference.Load(), CultureInfo.CurrentUICulture);
        Console.OutputEncoding = Encoding.UTF8;
        if (args is ["--demo"])
        {
            Demo(Console.Out);
            return 0;
        }
        bool withForce = args is ["--ffb"] or ["--ffb-road"];
        if (!withForce && args is not ([] or ["--devices"] or ["--diagnose"] or ["--calibrate"] or ["--axes"] or ["--bridge"] or ["--drive"]))
        {
            Console.Error.WriteLine(T("Run without arguments or with one of --devices, --diagnose, --axes, --calibrate, --demo, --bridge, --drive, --ffb, --ffb-road.", "Запуск без параметров или с одним из --devices, --diagnose, --axes, --calibrate, --demo, --bridge, --drive, --ffb, --ffb-road."));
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
                Console.WriteLine((IsRussian ? $"Выбрано — {kit.Summary}" : $"Selected — {kit.Summary}"));
                return 0;
            }
            using var wheel = new DirectInputWheel(Console.Out);
            var current = wheel.Configuration;
            var sample = wheel.InitialReading();
            if (args is ["--axes"])
            {
                Monitor(wheel, values => string.Join("  ", current.Axes.Select((a, i) =>
                    $"{(a.UsbPedal ? T("Pedals", "Педали") : T("Wheel", "Руль"))}.{a.Name}={values[i],5}")));
                return 0;
            }
            Console.WriteLine(T("DirectInput axes — ", "Оси DirectInput — ") + string.Join(", ",
                current.Axes.Select((a, i) => $"{(a.UsbPedal ? T("Pedals", "Педали") : T("Wheel", "Руль"))}.{a.Name}={sample[i]} [{a.Minimum}…{a.Maximum}]")));
            if (args is ["--diagnose"]) return 0;

            var store = ProfileStore.ForKit(DataDirectory(), wheel.Kit);
            if (withForce || args is ["--bridge"] or ["--drive"])
            {
                var validated = store.Load(current);
                using var bridge = new DriveBridge(validated, drive: args[0] != "--bridge", buttons: () => wheel.Buttons);
                if (withForce) Console.WriteLine(T("FFB Road · slides, bumps, impacts, and damage.", "FFB Road · заносы, неровности, удары и повреждения."));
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
                    Console.WriteLine((IsRussian ? $"Загружен профиль {store.FilePath}" : $"Loaded profile {store.FilePath}"));
                }
                catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
                {
                    Console.WriteLine(T("No profile has been created yet.", "Профиль ещё не создан."));
                }
                catch (InvalidDataException ex)
                {
                    Console.WriteLine((IsRussian ? $"Профиль отклонён. {ex.Message}" : $"Profile rejected. {ex.Message}"));
                }
            }
            if (calibration is null)
            {
                Console.WriteLine(T("Calibration. Type Q and press Enter to cancel.", "Калибровка. Для отмены введите Q и нажмите Enter."));
                calibration = Calibrate(current, store, wheel.Read, Prompt);
                Console.WriteLine((IsRussian ? $"Профиль сохранён и проверен. Файл — {store.FilePath}" : $"Profile saved and verified. File — {store.FilePath}"));
            }
            Console.WriteLine((IsRussian ? $"Диапазон руля {calibration.Profile.Degrees}°. Повторная калибровка через --calibrate." : $"Wheel range {calibration.Profile.Degrees}°. Use --calibrate to recalibrate."));
            Monitor(wheel, values => Format(calibration.Map(values)));
            return 0;
        }
        catch (OperationCanceledException)
        {
            Console.WriteLine(T("Calibration canceled. The profile was kept.", "Калибровка отменена. Профиль не изменён."));
            return 0;
        }
        catch (SharpGenException ex)
        {
            Console.Error.WriteLine((IsRussian ? $"Данные DirectInput недоступны (0x{ex.ResultCode.Code:X8}). Проверьте подключение и доступ к базе." : $"DirectInput data is unavailable (0x{ex.ResultCode.Code:X8}). Check the wheelbase connection and access."));
        }
        catch (Exception ex) when (ex is InvalidOperationException or InvalidDataException or IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine((IsRussian ? $"Работа остановлена. {ex.Message}" : $"Operation stopped. {ex.Message}"));
        }
        if (!Console.IsInputRedirected && !Console.IsOutputRedirected && !Console.IsErrorRedirected)
            Prompt(T("Press Enter to exit.", "Нажмите Enter для выхода."));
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
            throw new IOException(T("The LOCALAPPDATA folder is unavailable.", "Недоступен каталог LOCALAPPDATA."));
        return Path.Combine(local, "GTA6Wheel");
    }

    internal static int ChooseLimit(Func<string, string?> prompt)
    {
        const int maxPercent = ForceFeedback.Ceiling / 100;
        var value = prompt((IsRussian ? $"FFB [ВКЛ]   Enter — ВКЛ {DefaultLimit / 100}%   |   0 — ВЫКЛ   |   1–{maxPercent} — сила в %" : $"FFB [ON]   Enter — ON at {DefaultLimit / 100}%   |   0 — OFF   |   1–{maxPercent} — strength in %"))?.Trim().ToLowerInvariant();
        if (value is "" or "вкл" or "on") return DefaultLimit;
        if (value is null or "0" or "выкл" or "off") return 0;
        if (value.EndsWith('%')) value = value[..^1].TrimEnd();
        if (!int.TryParse(value, out int percent) || percent is < 1 or > maxPercent)
        {
            Console.WriteLine(T("Invalid value. FFB is off.", "Неверное значение. FFB выключен."));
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
                ",motion,forwardMps,sideMps,yawRadSec,lateralG,verticalG,contact,slipRad,target,slide,fx,fy,fz,vx,vy,vz,allWheels,collision,bodyHealth,tyres,hit,surface,flat,pull,detail");
            log.Flush();
            int selected = limit == 0 ? DefaultLimit : limit;
            if (stop is null)
            {
                Console.WriteLine((IsRussian ? $"В терминале без Enter   1 — ВКЛ {selected / 100}%   |   0 — ВЫКЛ   |   F9 — экстренная остановка в игре." : $"In the terminal, no Enter needed   1 — ON at {selected / 100}%   |   0 — OFF   |   F9 — emergency stop in the game."));
                Console.WriteLine(T("Road keys in the terminal · each press cycles through 100 → 75 → 50 → 25 → 0 → 100%.", "Клавиши Road в терминале · каждое нажатие меняет уровень 100 → 75 → 50 → 25 → 0 → 100%."));
                Console.WriteLine(new RoadSettings());
            }
            Console.WriteLine((IsRussian ? $"Журнал {path}" : $"Log {path}"));
            feedback = new ForceFeedback(() => wheel.OpenForce(profile), selected, log,
                Stopwatch.Frequency, startEnabled: limit > 0, terminal: stop is null, controls: controls);
        }
        catch (Exception ex) when (ex is SharpGenException or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            feedbackError = (IsRussian ? $"FFB недоступен. Только ввод при исправных осях. {ex.Message}" : $"FFB unavailable. Input remains active if the axes are working. {ex.Message}");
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
            Ask((IsRussian ? $"{position} Удерживая положение, нажмите Enter." : $"{position} Hold this position and press Enter."));
            return read();
        }

        int degrees;
        while (!int.TryParse(Ask(T("Enter the actual rotation range from the driver, in degrees (40–2160).", "Введите фактический угол из драйвера в градусах (40–2160).")), out degrees)
               || !Calibration.ValidAngle(degrees))
            Console.WriteLine(T("Enter a whole number from 40 to 2160.", "Нужно целое число от 40 до 2160."));

        bool replace = File.Exists(store.FilePath);
        Console.WriteLine(replace
            ? T("You will be asked to confirm before replacing the profile.", "Перед заменой профиля потребуется подтверждение.")
            : T("The first profile is saved automatically after five successful samples.", "Первый профиль сохранится автоматически после пяти успешных замеров."));
        while (true)
        {
            var samples = CalibrationSteps.Select((step, index) => Capture($"{index + 1}/5 {step}")).ToArray();
            var profile = CreateProfile(current, degrees, samples);
            Calibration calibration;
            try
            {
                calibration = new Calibration(profile, current);
            }
            catch (InvalidDataException ex)
            {
                Ask((IsRussian ? $"Профиль не сохранён. {ex.Message}\nEnter — повторить замеры, Q — выйти." : $"Profile could not be saved. {ex.Message}\nPress Enter to repeat the measurements or Q to exit."));
                continue;
            }
            if (replace)
            {
                if (Ask((IsRussian ? $"Заменить профиль на новый ({degrees}°)? Enter для сохранения, Q для отмены." : $"Replace the existing profile ({degrees}°)? Press Enter to save or Q to cancel.")).Length != 0)
                    throw new OperationCanceledException();
                calibration.Map(read());
            }
            store.Save(profile, current, overwrite: replace);
            return store.Load(current);
        }
    }

    internal static IReadOnlyList<string> CalibrationSteps =>
    [
        T("Center the wheel and release all pedals, including the clutch.", "Выставьте руль по центру и отпустите все педали, включая сцепление."),
        T("Turn the wheel all the way left. Keep the pedals released.", "Поверните руль до левого упора. Педали отпущены."),
        T("Turn the wheel all the way right. Keep the pedals released.", "Поверните руль до правого упора. Педали отпущены."),
        T("Center the wheel and fully press only the throttle.", "Верните руль в центр и полностью нажмите только газ."),
        T("Release the throttle. Keep the wheel centered and fully press only the brake.", "Отпустите газ. Оставьте руль в центре и полностью нажмите только тормоз.")
    ];

    internal static Profile CreateProfile(Configuration current, int degrees, IReadOnlyList<int[]> samples) =>
        new(Profile.CurrentVersion, current, degrees, samples[0], samples[1], samples[2], samples[3], samples[4]);

    private static void Monitor(DirectInputWheel wheel, Func<int[], string> format)
    {
        Console.WriteLine(T("Axis monitor. Press Esc or Q to exit.", "Монитор осей. Для выхода нажмите Esc или Q."));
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
        (IsRussian ? $"Руль {value.Steering * 100,4:+0;-0;0}%   Газ {value.Gas * 100,3:0}%   Тормоз {value.Brake * 100,3:0}%" : $"Steering {value.Steering * 100,4:+0;-0;0}%   Throttle {value.Gas * 100,3:0}%   Brake {value.Brake * 100,3:0}%");

    internal static void Demo(TextWriter output)
    {
        output.WriteLine(T("Demo using simulated samples. No hardware or profile files are used.", "Демонстрация на искусственных замерах. Устройство и файлы профиля не используются."));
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
