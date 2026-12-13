using System.Diagnostics;
using SharpGen.Runtime;

namespace GTA6Wheel.Launcher;

internal sealed partial class MainForm : Form
{
    private static readonly Color Ink = Color.FromArgb(21, 40, 40);
    private static readonly Color Accent = Color.FromArgb(12, 103, 80);
    private readonly Button start = new() { Text = T("Start driving", "Запустить управление") };
    private readonly Button stop = new() { Text = T("Stop", "Остановить"), Enabled = false };
    private readonly Button toggleForce = new() { Text = T("Disable FFB", "Выключить FFB"), Visible = false };
    private readonly Label forceHint = TextLabel(T("Press F9 in the game to disable force feedback.", "F9 отключает активное усилие в игре."));
    private readonly ComboBox language = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 150 };
    private readonly RoadSettings roadSettings = new();
    private FeedbackControls? feedback;
    private bool enableOnClick;
    private readonly Button calibrate = new() { Text = T("Calibrate", "Калибровать") };
    private readonly Button check = new() { Text = T("Check wheel", "Проверить руль") };
    private readonly Button select = new() { Text = T("Devices…", "Устройства…") };
    private readonly Button bindings = new() { Text = T("Buttons and FFB…", "Кнопки и FFB…") };
    private readonly DeviceStore devices = new(Program.DataDirectory());
    private WheelKit? kit;
    private readonly Button install = new() { Text = T("Install plugin…", "Установить плагин…") };
    private readonly Button remove = new() { Text = T("Remove plugin…", "Удалить плагин…") };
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

    internal sealed record SessionView(Rectangle Bounds, FormWindowState WindowState, RoadSettings Road,
        bool RoadEnabled, decimal Strength, bool LookEnabled, bool LookExpanded, Dictionary<string, int>? LookDraft);

    internal (LanguageChoice Language, SessionView View)? LanguageChange { get; private set; }

    internal MainForm(LanguageChoice choice, SessionView? view)
    {
        Text = $"GTA6Wheel  ·  {typeof(MainForm).Assembly.GetName().Version!.ToString(3)}  ·  Head Look";
        Font = new Font("Segoe UI", 10);
        ForeColor = Ink;
        BackColor = Color.FromArgb(239, 244, 241);
        AutoScaleMode = AutoScaleMode.Font;
        MinimumSize = new Size(600, 540);
        ClientSize = new Size(680, 760);
        StartPosition = FormStartPosition.CenterScreen;
        if (view != null)
        {
            StartPosition = FormStartPosition.Manual;
            Bounds = view.Bounds;
            WindowState = view.WindowState;
            roadSettings = view.Road;
            useRoad.Checked = view.RoadEnabled;
            strength.Value = view.Strength;
        }

        var content = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, AutoScroll = true, Padding = new Padding(20, 10, 20, 12), ColumnCount = 1
        };
        content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        content.Controls.Add(Section(T("Wheel and pedals", "Руль и педали"), profile, Row(select, check, calibrate, bindings)));
        content.Controls.Add(LookPanel());
        var effects = RoadPanel();
        content.Controls.Add(Section(T("Driving", "Заезд"), Row(useRoad, TextLabel(T("Strength, %", "Сила, %")), strength),
            effects, forceHint, Row(start, stop, toggleForce), status));
        content.Controls.Add(Section(T("Vodka plugin", "Плагин Vodka"),
            TextLabel(T("Close the game and select the Vodka folder to install or remove the plugin.", "Для установки или удаления закройте игру и выберите папку Vodka.")),
            Row(install, remove)));

        var header = new Panel { Dock = DockStyle.Top, Height = 97, BackColor = Ink };
        header.Controls.Add(new Label
        {
            Text = "GTA6Wheel", Font = new Font("Segoe UI", 24, FontStyle.Bold),
            ForeColor = Color.White, AutoSize = true, Location = new Point(22, 10)
        });
        header.Controls.Add(new Label
        {
            Text = T("DirectInput wheels  ·  Offline story mode", "Рули DirectInput  ·  одиночный сюжет офлайн"),
            ForeColor = Color.FromArgb(187, 222, 209), AutoSize = true, Location = new Point(26, 58)
        });
        language.AccessibleName = T("Language", "Язык");
        language.Items.AddRange([T("System language", "Системный язык"), "Русский", "English"]);
        language.SelectedIndex = (int)choice;
        language.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        header.Width = ClientSize.Width;
        language.Location = new Point(header.ClientSize.Width - language.Width - 22, 22);
        language.SelectionChangeCommitted += (_, _) => ChangeLanguage(choice);
        header.Controls.Add(language);
        Controls.Add(content);
        Controls.Add(header);

        strength.AccessibleName = T("FFB strength in percent", "Сила FFB в процентах");
        strength.Enabled = effects.Visible = forceHint.Visible = useRoad.Checked;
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
        foreach (var button in new[] { select, bindings, check, calibrate, stop, toggleForce, install, remove }) StyleButton(button);
        Shown += async (_, _) => await RunOperation(async () =>
        {
            await Detect();
            status.Text = File.Exists(Store.FilePath) ? T("Ready to drive.", "Можно запускать управление.") : T("Select Calibrate to set up your wheel and pedals.", "Нажмите «Калибровать» для настройки руля и педалей.");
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
            toggleForce.Text = enableOnClick ? T("Enable FFB", "Включить FFB") : T("Disable FFB", "Выключить FFB");
            if (camera != null) cameraStatus.Text = camera.Poll();
        };
        RefreshProfile();
        if (view != null && calibrated)
        {
            useLook.Checked = view.LookEnabled && Webcam.Available;
            ExpandLook(view.LookExpanded);
            if (view.LookDraft != null)
            {
                foreach (var (key, value) in view.LookDraft)
                    if (key == "horizontal") horizontalOnly.Checked = value != 0;
                    else inputs[key].Value = value;
            }
        }
        status.Text = T("Looking for DirectInput devices…", "Поиск устройств DirectInput…");
    }

    private void ChangeLanguage(LanguageChoice previous)
    {
        var choice = (LanguageChoice)language.SelectedIndex;
        if (choice == previous) return;
        try { LanguagePreference.Save(choice); }
        catch (Exception ex) when (IsDeviceError(ex))
        {
            language.SelectedIndex = (int)previous;
            MessageBox.Show(this, ErrorMessage(ex), T("Could not save the language", "Не удалось сохранить язык"),
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        var draft = dirty ? inputs.ToDictionary(p => p.Key, p => (int)p.Value.Value) : null;
        if (draft != null) draft["horizontal"] = horizontalOnly.Checked ? 1 : 0;
        var bounds = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
        LanguageChange = (choice, new SessionView(bounds, WindowState, roadSettings,
            useRoad.Checked, strength.Value, useLook.Checked, editing, draft));
        Close();
    }

    private ProfileStore Store => ProfileStore.ForKit(Program.DataDirectory(),
        kit ?? throw new InvalidOperationException(T("Select a wheel first.", "Сначала выберите руль.")));

    private async Task Detect()
    {
        var choice = devices.LoadChoice();
        kit = null;
        kit = choice.Resolve(await Task.Run(WheelDiscovery.Scan));
        if (closeAfterStop) throw new InvalidOperationException(T("Closing the application.", "Закрытие приложения."));
        RefreshProfile();
    }

    private async Task SelectDevices()
    {
        using var form = new DeviceForm(await Task.Run(WheelDiscovery.Scan), devices.LoadChoice());
        if (form.ShowDialog(this) != DialogResult.OK) return;
        devices.SaveChoice(form.Choice);
        await Detect();
        status.Text = File.Exists(Store.FilePath) ? T("Profile found.", "Профиль найден.") : T("Calibrate the new wheel and pedals.", "Пройдите калибровку нового комплекта.");
    }

    private async Task EditButtons()
    {
        await Detect();
        using var wheel = new DirectInputWheel(TextWriter.Null, Handle, kit);
        using var form = new BindingsForm(wheel, devices.LoadWheel(kit!));
        if (form.ShowDialog(this) != DialogResult.OK) return;
        devices.SaveWheel(wheel.Kit, form.Settings);
        status.Text = T("Button assignments and FFB direction saved for this wheel.", "Кнопки и направление FFB сохранены для этого руля.");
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
        AddEffect('M', T("Self-aligning force", "Возврат"), () => roadSettings.Main);
        AddEffect('D', T("Damping", "Сопротивление"), () => roadSettings.Damping);
        AddEffect('B', T("Low-force boost", "Слабые силы"), () => roadSettings.Boost);
        AddEffect('S', T("Slide", "Занос"), () => roadSettings.Slide);
        AddEffect('V', T("Vibration", "Вибрации"), () => roadSettings.Vibration);
        AddEffect('I', T("Impacts", "Удары"), () => roadSettings.Impact);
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
        profile.Text = kit?.Summary ?? T("If your wheel wasn't detected, open Devices.", "Если руль не найден, откройте «Устройства…».");
    }

    private void SetBusy(bool value)
    {
        busy = value;
        language.Enabled = !value;
        start.Enabled = select.Enabled = bindings.Enabled = check.Enabled = calibrate.Enabled = install.Enabled = remove.Enabled = useRoad.Enabled = !value;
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
        SharpGenException native => (IsRussian ? $"DirectInput недоступен (0x{native.ResultCode.Code:X8}). Проверьте подключение руля." : $"DirectInput is unavailable (0x{native.ResultCode.Code:X8}). Check the wheel connection."),
        _ => ex.Message
    };

    private async Task CheckWheel()
    {
        status.Text = T("Looking for the wheel and pedals…", "Поиск руля и педалей…");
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
                report.WriteLine((IsRussian ? $"Профиль проверен, {calibration.Profile.Degrees}°" : $"Profile verified, {calibration.Profile.Degrees}°"));
                report.WriteLine((IsRussian ? $"Руль {reading.Steering:P0} · Газ {reading.Gas:P0} · Тормоз {reading.Brake:P0}" : $"Steering {reading.Steering:P0} · Throttle {reading.Gas:P0} · Brake {reading.Brake:P0}"));
            }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException or InvalidDataException)
            {
                report.WriteLine(T("Calibrate before driving.", "Для запуска управления пройдите калибровку."));
            }
            return report.ToString();
        });
        status.Text = T("Wheel and pedals detected.", "Руль и педали обнаружены.");
        MessageBox.Show(this, result, T("Wheel check", "Проверка руля"), MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    private async Task Calibrate()
    {
        await Detect();
        await CalibrateSelected();
    }

    private async Task CalibrateSelected()
    {
        status.Text = T("Preparing calibration…", "Подготовка калибровки…");
        nint window = Handle;
        using var wheel = await Task.Run(() =>
        {
            var device = new DirectInputWheel(TextWriter.Null, window, kit);
            try { device.InitialReading(); return device; }
            catch { device.Dispose(); throw; }
        });
        using var wizard = new CalibrationForm(wheel, Store);
        status.Text = wizard.ShowDialog(this) == DialogResult.OK
            ? wheel.Kit.T300 ? T("Profile saved. Ready to drive.", "Профиль сохранён. Можно запускать управление.")
                : T("Profile saved. Assign controls in Buttons and FFB.", "Профиль сохранён. Назначьте действия в «Кнопки и FFB…».")
            : T("Calibration closed without saving.", "Калибровка завершена без сохранения.");
    }

    private async Task Drive()
    {
        if (useLook.Checked && !SaveLook()) return;
        var previous = kit?.Fixed;
        await Detect();
        if (previous != null && previous != kit!.Fixed)
        {
            status.Text = T("The devices changed. Check them and select Start driving again.", "Комплект изменился. Проверьте устройства и нажмите «Запустить управление» ещё раз.");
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
        status.Text = T("Connecting to the wheel…", "Подключение руля…");
        updates.Start();
        try
        {
            if (useLook.Checked) camera = new Webcam();
            await Task.Run(() =>
            {
                using var wheel = new DirectInputWheel(TextWriter.Null, window, kit);
                wheel.InitialReading();
                string directory = Program.DataDirectory();
                Calibration calibration;
                try { calibration = Store.Load(wheel.Configuration); }
                catch (InvalidDataException ex) { throw new InvalidDataException(T("Check the connection and recalibrate. ", "Проверьте подключение и повторите калибровку. ") + ex.Message, ex); }
                if (cancel.IsCancellationRequested) return;
                using var bridge = new DriveBridge(calibration, drive: true, buttons: () => wheel.Buttons, look: camera?.Input);
                var read = wheel.StartPolling();
                void Report(string message) => Interlocked.Exchange(ref latestReading, message);
                Report(T("The bridge is running. Enter story mode and release the pedals once in a car.", "Передатчик запущен. Войдите в сюжет и отпустите педали в машине."));
                if (feedback == null) bridge.Run(read, null, cancel.Token.WaitHandle, Report);
                else Program.RunFeedback(bridge, wheel, calibration.Profile, read, limit, directory,
                    stop: cancel.Token.WaitHandle, report: Report, controls: feedback);
            });
            status.Text = T("Driving controls stopped.", "Управление остановлено.");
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
        status.Text = T("Stopping driving controls…", "Остановка управления…");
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

    private async Task ChangePlugin(bool removePlugin)
    {
        if (!removePlugin && !File.Exists(PluginBinary))
            throw new FileNotFoundException(T("The plugin is missing. Extract the full release or run plugin/build.ps1 and reopen the launcher.", "Плагин не собран. Распакуйте релиз целиком или выполните plugin/build.ps1 и перезапустите интерфейс."));
        using var folder = new FolderBrowserDialog
        {
            Description = T("Select the Vodka folder containing vodka-launcher.exe", "Выберите папку Vodka, где находится vodka-launcher.exe"),
            UseDescriptionForTitle = true,
            ShowNewFolderButton = false
        };
        if (folder.ShowDialog(this) != DialogResult.OK) return;
        if (removePlugin && MessageBox.Show(this, T("Remove GTA6Wheel from the selected Vodka folder?", "Удалить GTA6Wheel из выбранной папки Vodka?"), T("Remove plugin", "Удаление плагина"),
                MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;

        status.Text = removePlugin ? T("Removing the plugin…", "Удаление плагина…") : T("Installing the plugin…", "Установка плагина…");
        var info = new ProcessStartInfo
        {
            FileName = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"),
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true
        };
        foreach (string arg in new[] { "-NoLogo", "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass",
                     "-File", Installer, "-VodkaRoot", folder.SelectedPath })
            info.ArgumentList.Add(arg);
        if (removePlugin) info.ArgumentList.Add("-Remove");
        using var process = Process.Start(info) ?? throw new IOException(T("Could not start the installer.", "Не удалось запустить установщик."));
        var output = process.StandardOutput.ReadToEndAsync();
        var errors = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        await Task.WhenAll(output, errors);
        if (process.ExitCode != 0)
        {
            status.Text = T("Check the Vodka folder and close the game.", "Проверьте папку Vodka и закройте игру.");
            MessageBox.Show(this, errors.Result.Trim(), T("Plugin installer error", "Ошибка установки плагина"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        status.Text = removePlugin ? T("Plugin removed.", "Плагин удалён.") : T("Plugin installed. You can now start Vodka.", "Плагин установлен. Теперь можно запустить Vodka.");
    }
}
