using static GTA6Wheel.UiLanguage;
using System.Diagnostics;
using SharpGen.Runtime;

namespace GTA6Wheel.Launcher;

internal sealed partial class MainForm : Form
{
    private static readonly Color Ink = Color.FromArgb(21, 40, 40);
    private static readonly Color Accent = Color.FromArgb(12, 103, 80);
    private readonly Button start = new() { Text = Localize("Запустить управление") };
    private readonly Button stop = new() { Text = Localize("Остановить"), Enabled = false };
    private readonly Button toggleForce = new() { Text = Localize("Выключить FFB"), Visible = false };
    private readonly Label forceHint = TextLabel(Localize("F9 отключает активное усилие в игре."));
    private readonly RoadSettings roadSettings = new();
    private FeedbackControls? feedback;
    private bool enableOnClick;
    private readonly Button calibrate = new() { Text = Localize("Калибровать") };
    private readonly Button check = new() { Text = Localize("Проверить руль") };
    private readonly Button select = new() { Text = Localize("Устройства…") };
    private readonly Button bindings = new() { Text = Localize("Кнопки и FFB…") };
    private readonly DeviceStore devices = new(Program.DataDirectory());
    private WheelKit? kit;
    private readonly Button install = new() { Text = Localize("Установить") };
    private readonly Button remove = new() { Text = Localize("Удалить") };
    private readonly Button chooseVodka = new() { Text = Localize("Выбрать папку…") };
    private readonly Button language = new() { Text = UiLanguage.Current == "ru" ? "English" : "Русский" };
    private readonly Label pluginState = TextLabel("");
    private readonly Label pluginFolder = TextLabel("");
    private static string VodkaConfig => Path.Combine(Program.DataDirectory(), "vodka-path.txt");
    private string vodkaRoot = "";
    private readonly Label profile = new() { AutoSize = true, MaximumSize = new Size(565, 0), UseMnemonic = false };
    private readonly Label status = new() { AutoSize = true, MaximumSize = new Size(570, 0) };
    private readonly CheckBox useRoad = new()
    {
        Text = "FFB Road", AutoSize = true, Checked = true, Margin = new Padding(3, 5, 18, 3)
    };
    private readonly NumericUpDown strength = new()
    {
        Minimum = 1, Maximum = ForceFeedback.Ceiling / 100, Value = Program.DefaultLimit / 100,
        Width = 62
    };
    private readonly System.Windows.Forms.Timer updates = new() { Interval = 200 };
    private CancellationTokenSource? driving;
    private string? latestReading;
    private bool busy, closeAfterStop;

    public MainForm()
    {
        Text = $"GTA6Wheel  ·  {typeof(MainForm).Assembly.GetName().Version!.ToString(3)}  ·  Head Look + FOV";
        Font = new Font("Segoe UI", 10);
        ForeColor = Ink;
        BackColor = Color.FromArgb(239, 244, 241);
        AutoScaleMode = AutoScaleMode.Font;
        MinimumSize = new Size(600, 540);
        ClientSize = new Size(680, 760);
        StartPosition = FormStartPosition.CenterScreen;

        var content = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, AutoScroll = true, Padding = new Padding(20, 10, 20, 12), ColumnCount = 1
        };
        content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        content.Controls.Add(Section(Localize("Руль и педали"), profile, Row(select, check, calibrate, bindings)));
        content.Controls.Add(FovPanel());
        content.Controls.Add(LookPanel());
        var effects = RoadPanel();
        content.Controls.Add(Section(Localize("Заезд"), Row(useRoad, TextLabel(Localize("Сила, %")), strength),
            effects, forceHint, Row(start, stop, toggleForce), status));
        pluginFolder.MaximumSize = new Size(480, 0);
        pluginFolder.UseMnemonic = false;
        content.Controls.Add(Section(Localize("Плагин Vodka"), pluginState, pluginFolder,
            Row(install, remove, chooseVodka)));

        var header = new Panel { Dock = DockStyle.Top, Height = 97, BackColor = Ink };
        header.Controls.Add(new Label
        {
            Text = "GTA6Wheel", Font = new Font("Segoe UI", 24, FontStyle.Bold),
            ForeColor = Color.White, AutoSize = true, Location = new Point(22, 10)
        });
        header.Controls.Add(new Label
        {
            Text = Localize("Рули DirectInput  ·  одиночный сюжет офлайн"),
            ForeColor = Color.FromArgb(187, 222, 209), AutoSize = true, Location = new Point(26, 58)
        });
        StyleButton(language);
        language.AccessibleName = Localize("Язык интерфейса");
        language.Location = new Point(header.ClientSize.Width - 128, 24);
        language.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        header.Controls.Add(language);
        language.Click += (_, _) =>
        {
            try { UiLanguage.Save(Program.DataDirectory(), UiLanguage.Current == "ru" ? "en" : "ru"); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                MessageBox.Show(this, ex.Message, Localize("Не удалось сохранить язык"));
                return;
            }
            Close();
        };
        Controls.Add(content);
        Controls.Add(header);

        strength.AccessibleName = Localize("Сила FFB в процентах");
        useRoad.CheckedChanged += (_, _) =>
        {
            strength.Enabled = effects.Visible = forceHint.Visible = useRoad.Checked;
        };
        toggleForce.Click += (_, _) =>
        {
            if (feedback is { Available: true } controls)
            {
                controls.Request(enableOnClick);
                toggleForce.Enabled = false;
            }
        };
        StyleButton(start, primary: true);
        foreach (var button in new[] { select, bindings, check, calibrate, stop, toggleForce, install, remove, chooseVodka }) StyleButton(button);
        chooseVodka.Click += (_, _) => ChooseVodka();
        Activated += (_, _) => { if (!busy) RefreshPlugin(); };
        RefreshPlugin();
        Shown += async (_, _) => await RunOperation(async () =>
        {
            await Detect();
            status.Text = File.Exists(Store.FilePath) ? Localize("Можно запускать управление.") : Localize("Нажмите «Калибровать» для настройки руля и педалей.");
        });
        select.Click += async (_, _) => await RunOperation(SelectDevices);
        bindings.Click += async (_, _) => await RunOperation(EditButtons);
        check.Click += async (_, _) => await RunOperation(CheckWheel);
        calibrate.Click += async (_, _) => await RunOperation(Calibrate);
        start.Click += async (_, _) => await RunOperation(Drive);
        stop.Click += (_, _) => StopDrive();
        install.Click += async (_, _) => await RunOperation(() => ChangePlugin(removePlugin: false));
        remove.Click += async (_, _) => await RunOperation(() => ChangePlugin(removePlugin: true));
        updates.Tick += (_, _) =>
        {
            var reading = Interlocked.Exchange(ref latestReading, null);
            if (reading is not null) status.Text = reading;
            toggleForce.Visible = feedback is { Available: true };
            toggleForce.Enabled = driving is { IsCancellationRequested: false };
            enableOnClick = feedback is { Requested: false };
            toggleForce.Text = enableOnClick ? Localize("Включить FFB") : Localize("Выключить FFB");
            if (camera != null) cameraStatus.Text = camera.Poll();
        };
        RefreshProfile();
        status.Text = Localize("Поиск устройств DirectInput…");
    }

    private ProfileStore Store => ProfileStore.ForKit(Program.DataDirectory(),
        kit ?? throw new InvalidOperationException(Localize("Сначала выберите руль.")));

    private async Task Detect()
    {
        var choice = devices.LoadChoice();
        kit = null;
        kit = choice.Resolve(await Task.Run(WheelDiscovery.Scan));
        if (closeAfterStop) throw new InvalidOperationException(Localize("Закрытие приложения."));
        RefreshProfile();
    }

    private async Task SelectDevices()
    {
        using var form = new DeviceForm(await Task.Run(WheelDiscovery.Scan), devices.LoadChoice());
        if (form.ShowDialog(this) != DialogResult.OK) return;
        devices.SaveChoice(form.Choice);
        await Detect();
        status.Text = File.Exists(Store.FilePath) ? Localize("Профиль найден.") : Localize("Пройдите калибровку нового комплекта.");
    }

    private async Task EditButtons()
    {
        await Detect();
        using var wheel = new DirectInputWheel(TextWriter.Null, Handle, kit);
        using var form = new BindingsForm(wheel, devices.LoadWheel(kit!));
        if (form.ShowDialog(this) != DialogResult.OK) return;
        devices.SaveWheel(wheel.Kit, form.Settings);
        status.Text = Localize("Кнопки и направление FFB сохранены для этого руля.");
    }

    private static string Installer => Path.Combine(AppContext.BaseDirectory, "plugin", "install.ps1");
    private static string PluginBinary => Path.Combine(AppContext.BaseDirectory, "plugin", "bin", "GTA6Wheel.asi");

    private static Label TextLabel(string text) => new() { Text = text, AutoSize = true, Margin = new Padding(3, 5, 6, 3) };

    private TableLayoutPanel RoadPanel()
    {
        var panel = new TableLayoutPanel
        {
            ColumnCount = 3, RowCount = 2, Margin = Padding.Empty,
            AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink
        };
        panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        void AddEffect(char key, string name, Func<int> level)
        {
            var button = new Button { Text = $"{name} {level()}%", AccessibleName = name };
            StyleButton(button);
            button.Dock = DockStyle.Fill;
            button.Click += (_, _) =>
            {
                roadSettings.Change(key);
                button.Text = $"{name} {level()}%";
                if (feedback != null) feedback.Settings = roadSettings.Copy();
            };
            panel.Controls.Add(button);
        }
        AddEffect('M', Localize("Возврат"), () => roadSettings.Main);
        AddEffect('D', Localize("Сопротивление"), () => roadSettings.Damping);
        AddEffect('B', Localize("Слабые силы"), () => roadSettings.Boost);
        AddEffect('S', Localize("Занос"), () => roadSettings.Slide);
        AddEffect('V', Localize("Вибрации"), () => roadSettings.Vibration);
        AddEffect('I', Localize("Удары"), () => roadSettings.Impact);
        return panel;
    }

    private static TableLayoutPanel Section(string title, params Control[] children)
    {
        var section = new TableLayoutPanel
        {
            AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Top,
            ColumnCount = 1, Padding = new Padding(13, 8, 13, 9), Margin = new Padding(0, 0, 0, 9),
            BackColor = Color.White
        };
        var heading = TextLabel(title);
        heading.Font = new Font("Segoe UI Semibold", 12);
        section.Controls.Add(heading);
        foreach (var child in children) section.Controls.Add(child);
        return section;
    }

    private static FlowLayoutPanel Row(params Control[] children)
    {
        var row = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false };
        row.Controls.AddRange(children);
        return row;
    }

    private static void StyleButton(Button button, bool primary = false)
    {
        button.AutoSize = true;
        button.MinimumSize = new Size(0, 34);
        button.Padding = new Padding(8, 0, 8, 0);
        button.FlatStyle = FlatStyle.Flat;
        button.FlatAppearance.BorderColor = Color.FromArgb(181, 201, 191);
        button.BackColor = primary ? Accent : Color.FromArgb(248, 251, 249);
        button.ForeColor = primary ? Color.White : Ink;
    }

    private void RefreshProfile()
    {
        RefreshLook();
        profile.Text = kit?.Summary ?? Localize("Если руль не найден, откройте «Устройства…».");
    }

    private void SetBusy(bool value)
    {
        if (value) StopPreview();
        busy = value;
        language.Enabled = !value;
        start.Enabled = select.Enabled = bindings.Enabled = check.Enabled = calibrate.Enabled = useRoad.Enabled = !value;
        if (value) install.Enabled = remove.Enabled = chooseVodka.Enabled = false;
        else RefreshPlugin();
        strength.Enabled = !value && useRoad.Checked;
        UpdateLookButtons();
    }

    private async Task RunOperation(Func<Task> action)
    {
        SetBusy(true);
        try { await action(); }
        catch (Exception ex) when (IsDeviceError(ex))
        {
            status.Text = ErrorMessage(ex);
        }
        finally
        {
            RefreshProfile();
            SetBusy(false);
            if (closeAfterStop) Close();
        }
    }

    internal static bool IsDeviceError(Exception ex) =>
        ex is SharpGenException or InvalidOperationException or InvalidDataException or IOException
            or UnauthorizedAccessException or System.ComponentModel.Win32Exception;

    internal static string ErrorMessage(Exception ex) => ex switch
    {
        SharpGenException native => LocalizeFormat($"DirectInput недоступен (0x{native.ResultCode.Code:X8}). Проверьте подключение руля."),
        _ => ex.Message
    };

    private async Task CheckWheel()
    {
        status.Text = Localize("Поиск руля и педалей…");
        await Detect();
        nint window = Handle;
        var result = await Task.Run(() =>
        {
            using var report = new StringWriter();
            using var wheel = new DirectInputWheel(report, window, kit);
            var sample = wheel.InitialReading();
            var store = Store;
            try
            {
                var calibration = store.Load(wheel.Configuration);
                var reading = calibration.Map(sample);
                report.WriteLine(LocalizeFormat($"Профиль проверен, {calibration.Profile.Degrees}°"));
                report.WriteLine(LocalizeFormat($"Руль {reading.Steering:P0} · Газ {reading.Gas:P0} · Тормоз {reading.Brake:P0}"));
            }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException or InvalidDataException)
            {
                report.WriteLine(Localize("Для запуска управления пройдите калибровку."));
            }
            return report.ToString();
        });
        status.Text = Localize("Руль и педали обнаружены.");
        MessageBox.Show(this, result, Localize("Проверка руля"), MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    private async Task Calibrate()
    {
        await Detect();
        await CalibrateSelected();
    }

    private async Task CalibrateSelected()
    {
        status.Text = Localize("Подготовка калибровки…");
        nint window = Handle;
        using var wheel = await Task.Run(() =>
        {
            var device = new DirectInputWheel(TextWriter.Null, window, kit);
            try { device.InitialReading(); return device; }
            catch { device.Dispose(); throw; }
        });
        using var wizard = new CalibrationForm(wheel, Store);
        status.Text = wizard.ShowDialog(this) == DialogResult.OK
            ? wheel.Kit.T300 ? Localize("Профиль сохранён. Можно запускать управление.")
                : Localize("Профиль сохранён. Назначьте действия в «Кнопки и FFB…».")
            : Localize("Калибровка завершена без сохранения.");
    }

    private async Task Drive()
    {
        if (useLook.Checked && !UsingOpenTrack && !SaveLook()) return;
        var previous = kit?.Fixed;
        await Detect();
        if (previous != null && previous != kit!.Fixed)
        {
            status.Text = Localize("Комплект изменился. Проверьте устройства и нажмите «Запустить управление» ещё раз.");
            return;
        }
        if (!File.Exists(Store.FilePath))
        {
            await CalibrateSelected();
            if (!File.Exists(Store.FilePath)) return;
        }

        int limit = (int)strength.Value * 100;
        feedback = useRoad.Checked ? new FeedbackControls { Settings = roadSettings.Copy() } : null;
        nint window = Handle;
        using var cancel = new CancellationTokenSource();
        driving = cancel;
        stop.Enabled = true;
        status.Text = Localize("Подключение руля…");
        updates.Start();
        try
        {
            if (useLook.Checked) camera = UsingOpenTrack ? new OpenTrack(TrackSettings()) : new Webcam();
            await Task.Run(() =>
            {
                using var wheel = new DirectInputWheel(TextWriter.Null, window, kit);
                wheel.InitialReading();
                string directory = Program.DataDirectory();
                Calibration calibration;
                try { calibration = Store.Load(wheel.Configuration); }
                catch (InvalidDataException ex) { throw new InvalidDataException(Localize("Проверьте подключение и повторите калибровку. ") + ex.Message, ex); }
                if (cancel.IsCancellationRequested) return;
                using var bridge = new DriveBridge(calibration, drive: true, buttons: () => wheel.Buttons, look: camera?.Input, fov: () => lens);
                var read = wheel.StartPolling();
                void Report(string message) => Interlocked.Exchange(ref latestReading, message);
                Report(Localize("Передатчик запущен. После посадки за руль нажатые педали сработают сразу."));
                if (feedback == null) bridge.Run(read, null, cancel.Token.WaitHandle, Report);
                else Program.RunFeedback(bridge, wheel, calibration.Profile, read, limit, directory,
                    stop: cancel.Token.WaitHandle, report: Report, controls: feedback);
            });
            status.Text = Localize("Управление остановлено.");
        }
        finally
        {
            updates.Stop();
            feedback = null;
            toggleForce.Visible = false;
            camera?.Dispose();
            camera = null;
            latestReading = null;
            driving = null;
            stop.Enabled = false;
        }
    }

    private void StopDrive()
    {
        driving?.Cancel();
        stop.Enabled = false;
        status.Text = Localize("Остановка управления…");
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (busy)
        {
            e.Cancel = true;
            closeAfterStop = true;
            installingLook?.Cancel();
            if (driving is not null) StopDrive();
        }
        base.OnFormClosing(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) updates.Dispose();
        base.Dispose(disposing);
    }

    private static bool IsVodka(string path) => Path.IsPathFullyQualified(path)
        && File.Exists(Path.Combine(path, "vodka.exe"));

    private static string FileHash(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(stream));
    }

    private void RefreshPlugin()
    {
        install.Enabled = remove.Enabled = false;
        chooseVodka.Enabled = !busy;
        install.Text = Localize("Установить");
        try
        {
            vodkaRoot = File.Exists(VodkaConfig) ? File.ReadAllText(VodkaConfig).Trim() : "";
            pluginFolder.Text = vodkaRoot;
            bool valid = IsVodka(vodkaRoot);
            chooseVodka.Text = valid ? Localize("Сменить папку…") : Localize("Выбрать папку…");
            if (!valid)
            {
                pluginState.Text = vodkaRoot.Length == 0 ? Localize("Нажмите «Установить» и выберите папку с vodka.exe.") : Localize("Папка Vodka не найдена. Выберите другую.");
                install.Enabled = !busy;
                return;
            }
            string path = Path.Combine(vodkaRoot, "plugins", "GTA6Wheel.asi");
            string receipt = path + ".sha256";
            var files = new[] { path, path + ".disabled", path + ".off",
                Path.Combine(vodkaRoot, "plugins", ".disabled", "GTA6Wheel.asi") }.Where(File.Exists).ToArray();
            if (files.Length == 0 && !File.Exists(receipt))
            {
                pluginState.Text = Localize("Плагин не установлен.");
                install.Enabled = !busy;
                return;
            }
            if (files.Length != 1 || !File.Exists(receipt) ||
                File.ReadAllText(receipt) != "GTA6Wheel S2 " + FileHash(files[0]))
            {
                pluginState.Text = Localize("Не удалось подтвердить установку. Проверьте GTA6Wheel.asi и файл .sha256 в plugins.");
                return;
            }
            remove.Enabled = !busy;
            if (files[0] != path) { pluginState.Text = Localize("Плагин отключён в Vodka."); return; }
            bool current = FileHash(path) == FileHash(PluginBinary);
            pluginState.Text = current ? Localize("Установлена версия из этой сборки.") : Localize("Установлена другая версия. Можно обновить без удаления.");
            install.Text = current ? Localize("Установлено") : Localize("Обновить");
            install.Enabled = !busy && !current;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            pluginState.Text = Localize("Не удалось прочитать файлы плагина. Проверьте папку Vodka.");
        }
    }

    private bool ChooseVodka()
    {
        using var folder = new FolderBrowserDialog
        {
            SelectedPath = Directory.Exists(vodkaRoot) ? vodkaRoot : "",
            Description = Localize("Выберите папку Vodka, где находится vodka.exe"),
            UseDescriptionForTitle = true,
            ShowNewFolderButton = false
        };
        if (folder.ShowDialog(this) != DialogResult.OK) return false;
        if (!IsVodka(folder.SelectedPath))
        {
            MessageBox.Show(this, Localize("Выберите папку с файлом vodka.exe."));
            return false;
        }
        try
        {
            Directory.CreateDirectory(Program.DataDirectory());
            File.WriteAllText(VodkaConfig, folder.SelectedPath);
            RefreshPlugin();
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, Localize("Не удалось сохранить папку Vodka. ") + ex.Message);
            return false;
        }
    }

    private async Task ChangePlugin(bool removePlugin)
    {
        if (!IsVodka(vodkaRoot) && (removePlugin || !ChooseVodka())) return;
        if (!removePlugin && !File.Exists(PluginBinary))
            throw new FileNotFoundException(Localize("Плагин не собран. Распакуйте релиз целиком или выполните plugin/build.ps1 и перезапустите интерфейс."));
        if (removePlugin && MessageBox.Show(this, LocalizeFormat($"Удалить GTA6Wheel из папки?\n{vodkaRoot}"), Localize("Удаление плагина"),
                MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;

        status.Text = removePlugin ? Localize("Удаление плагина…") : Localize("Установка плагина…");
        var info = new ProcessStartInfo
        {
            FileName = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"),
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true
        };
        foreach (string arg in new[] { "-NoLogo", "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass",
                     "-File", Installer, "-VodkaRoot", vodkaRoot })
            info.ArgumentList.Add(arg);
        if (removePlugin) info.ArgumentList.Add("-Remove");
        using var process = Process.Start(info) ?? throw new IOException(Localize("Не удалось запустить установщик."));
        var output = process.StandardOutput.ReadToEndAsync();
        var errors = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        await Task.WhenAll(output, errors);
        if (process.ExitCode != 0)
        {
            status.Text = errors.Result.Contains("Close the game first") ? Localize("Закройте игру и повторите действие.")
                : errors.Result.Contains("Missing vise_core.dll") ? Localize("Установите VISE в папку Vodka и повторите установку плагина.")
                : Localize("Не удалось изменить плагин. Проверьте папку Vodka и права доступа к plugins.");
            MessageBox.Show(this, status.Text, Localize("Плагин Vodka"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        status.Text = removePlugin ? Localize("Плагин удалён.") : Localize("Плагин установлен. Теперь можно запустить Vodka.");
    }
}
