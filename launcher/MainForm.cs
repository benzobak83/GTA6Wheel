using System.Diagnostics;
using SharpGen.Runtime;

namespace GTA6Wheel.Launcher;

internal sealed class MainForm : Form
{
    private static readonly Color Ink = Color.FromArgb(21, 40, 40);
    private static readonly Color Accent = Color.FromArgb(12, 103, 80);
    private readonly Button start = new() { Text = "Запустить управление" };
    private readonly Button stop = new() { Text = "Остановить", Enabled = false };
    private readonly Button toggleForce = new() { Text = "Выключить FFB", Visible = false };
    private readonly Label forceHint = TextLabel("F9 отключает активное усилие в игре.");
    private readonly RoadSettings roadSettings = new();
    private FeedbackControls? feedback;
    private bool enableOnClick;
    private readonly Button calibrate = new() { Text = "Калибровать" };
    private readonly Button check = new() { Text = "Проверить руль" };
    private readonly Button install = new() { Text = "Установить плагин…" };
    private readonly Button remove = new() { Text = "Удалить плагин…" };
    private readonly Button setupLook = new() { Text = "Настроить взгляд…" };
    private readonly CheckBox useLook = new() { Text = "Включать при заезде", AutoSize = true, Margin = new Padding(12, 10, 0, 0) };
    private readonly Label cameraStatus = new() { AutoSize = true, MaximumSize = new Size(550, 0) };
    private Webcam? camera;
    private readonly Label profile = new() { AutoSize = true };
    private readonly Label status = new() { AutoSize = true, MaximumSize = new Size(570, 0) };
    private readonly ComboBox mode = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 195 };
    private readonly NumericUpDown strength = new()
    {
        Minimum = 1, Maximum = ForceFeedback.Ceiling / 100, Value = Program.DefaultLimit / 100,
        Width = 62, Enabled = false
    };
    private readonly System.Windows.Forms.Timer updates = new() { Interval = 200 };
    private CancellationTokenSource? driving;
    private string? latestReading;
    private bool busy, closeAfterStop;

    public MainForm()
    {
        Text = $"GTA6Wheel  ·  {typeof(MainForm).Assembly.GetName().Version!.ToString(3)}";
        Font = new Font("Segoe UI", 10);
        ForeColor = Ink;
        BackColor = Color.FromArgb(239, 244, 241);
        AutoScaleMode = AutoScaleMode.Font;
        MinimumSize = new Size(600, 540);
        ClientSize = new Size(660, Webcam.Available ? 760 : 645);
        StartPosition = FormStartPosition.CenterScreen;

        var content = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, AutoScroll = true, Padding = new Padding(20, 10, 20, 12), ColumnCount = 1
        };
        content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        content.Controls.Add(Section("Руль и педали", profile, Row(check, calibrate)));
        if (Webcam.Available)
        {
            StyleButton(setupLook);
            content.Controls.Add(Section("Обзор  ·  GENERAL WEBCAM", Row(setupLook, useLook), cameraStatus));
            setupLook.Click += async (_, _) => await RunOperation(async () =>
            {
                cameraStatus.Text = "Открываю окно калибровки…";
                await Webcam.Setup();
            });
        }
        var effects = RoadPanel();
        content.Controls.Add(Section("Заезд", Row(TextLabel("Режим"), mode, TextLabel("Сила, %"), strength),
            effects, forceHint, Row(start, stop, toggleForce), status));
        content.Controls.Add(Section("Плагин Vodka",
            TextLabel("Для установки или удаления закройте игру и выберите папку Vodka."),
            Row(install, remove)));

        var header = new Panel { Dock = DockStyle.Top, Height = 97, BackColor = Ink };
        header.Controls.Add(new Label
        {
            Text = "GTA6Wheel", Font = new Font("Segoe UI", 24, FontStyle.Bold),
            ForeColor = Color.White, AutoSize = true, Location = new Point(22, 10)
        });
        header.Controls.Add(new Label
        {
            Text = "Thrustmaster T300RS  ·  одиночный сюжет офлайн",
            ForeColor = Color.FromArgb(187, 222, 209), AutoSize = true, Location = new Point(26, 58)
        });
        Controls.Add(content);
        Controls.Add(header);

        mode.AccessibleName = "Режим заезда";
        strength.AccessibleName = "Сила FFB в процентах";
        mode.Items.AddRange(["Без усилия", "FFB Classic", "FFB Road"]);
        mode.SelectedIndexChanged += (_, _) =>
        {
            strength.Enabled = mode.SelectedIndex > 0;
            effects.Visible = mode.SelectedIndex == 2;
            forceHint.Visible = mode.SelectedIndex > 0;
        };
        mode.SelectedIndex = 0;
        toggleForce.Click += (_, _) =>
        {
            if (feedback is { Available: true } controls)
            {
                controls.Request(enableOnClick);
                toggleForce.Enabled = false;
            }
        };
        StyleButton(start, primary: true);
        foreach (var button in new[] { check, calibrate, stop, toggleForce, install, remove }) StyleButton(button);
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
            toggleForce.Text = enableOnClick ? "Включить FFB" : "Выключить FFB";
            if (camera != null) cameraStatus.Text = camera.Poll();
        };
        RefreshProfile();
        status.Text = File.Exists(ProfilePath)
            ? "Профиль готов к проверке. Можно запускать управление."
            : "Подключите руль и пройдите калибровку.";
    }

    private static string ProfilePath => Path.Combine(Program.DataDirectory(), "profile.json");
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
        AddEffect('M', "Возврат", () => roadSettings.Main);
        AddEffect('D', "Сопротивление", () => roadSettings.Damping);
        AddEffect('B', "Слабые силы", () => roadSettings.Boost);
        AddEffect('S', "Занос", () => roadSettings.Slide);
        AddEffect('V', "Вибрации", () => roadSettings.Vibration);
        AddEffect('I', "Удары", () => roadSettings.Impact);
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
        useLook.Enabled = Webcam.Calibrated;
        if (!useLook.Enabled) useLook.Checked = false;
        cameraStatus.Text = useLook.Enabled ? "Профиль готов. Удерживайте PS 0,75 с для сброса центра взгляда."
            : "Для включения пройдите калибровку по 9 точкам.";
        profile.Text = File.Exists(ProfilePath) ? "На диске есть профиль калибровки." : "Профиль калибровки ещё не создан.";
    }

    private void SetBusy(bool value)
    {
        busy = value;
        start.Enabled = check.Enabled = calibrate.Enabled = install.Enabled = remove.Enabled = mode.Enabled = !value;
        strength.Enabled = !value && mode.SelectedIndex > 0;
        setupLook.Enabled = !value;
        useLook.Enabled = !value && Webcam.Calibrated;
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
        SharpGenException native => $"DirectInput недоступен (0x{native.ResultCode.Code:X8}). Проверьте подключение руля.",
        _ => ex.Message
    };

    private async Task CheckWheel()
    {
        status.Text = "Поиск руля и педалей…";
        nint window = Handle;
        var result = await Task.Run(() =>
        {
            using var report = new StringWriter();
            using var wheel = new DirectInputWheel(report, window);
            var sample = wheel.InitialReading();
            var store = new ProfileStore(Program.DataDirectory());
            try
            {
                var calibration = store.Load(wheel.Configuration);
                var reading = calibration.Map(sample);
                report.WriteLine($"Профиль проверен, {calibration.Profile.Degrees}°");
                report.WriteLine($"Руль {reading.Steering:P0} · Газ {reading.Gas:P0} · Тормоз {reading.Brake:P0}");
            }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException or InvalidDataException)
            {
                report.WriteLine("Для запуска управления пройдите калибровку.");
            }
            return report.ToString();
        });
        status.Text = "Руль и педали обнаружены.";
        MessageBox.Show(this, result, "Проверка руля", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    private async Task Calibrate()
    {
        status.Text = "Подготовка калибровки…";
        nint window = Handle;
        using var wheel = await Task.Run(() =>
        {
            var device = new DirectInputWheel(TextWriter.Null, window);
            try { device.InitialReading(); return device; }
            catch { device.Dispose(); throw; }
        });
        using var wizard = new CalibrationForm(wheel, new ProfileStore(Program.DataDirectory()));
        status.Text = wizard.ShowDialog(this) == DialogResult.OK
            ? "Профиль сохранён. Можно запускать управление."
            : "Калибровка завершена без сохранения.";
    }

    private async Task Drive()
    {
        if (!File.Exists(ProfilePath))
        {
            await Calibrate();
            if (!File.Exists(ProfilePath)) return;
        }

        int selectedMode = mode.SelectedIndex;
        int limit = (int)strength.Value * 100;
        feedback = selectedMode == 0 ? null : new FeedbackControls { Settings = roadSettings.Copy() };
        nint window = Handle;
        using var cancel = new CancellationTokenSource();
        driving = cancel;
        stop.Enabled = true;
        status.Text = "Подключение руля…";
        updates.Start();
        try
        {
            if (useLook.Checked) camera = new Webcam();
            await Task.Run(() =>
            {
                using var wheel = new DirectInputWheel(TextWriter.Null, window);
                wheel.InitialReading();
                string directory = Program.DataDirectory();
                Calibration calibration;
                try { calibration = new ProfileStore(directory).Load(wheel.Configuration); }
                catch (InvalidDataException ex) { throw new InvalidDataException("Проверьте подключение и повторите калибровку. " + ex.Message, ex); }
                if (cancel.IsCancellationRequested) return;
                using var bridge = new DriveBridge(calibration, drive: true, buttons: () => wheel.Buttons, look: camera?.Input);
                var read = wheel.StartPolling();
                void Report(string message) => Interlocked.Exchange(ref latestReading, message);
                Report("Передатчик запущен. Войдите в сюжет и отпустите педали в машине.");
                if (selectedMode == 0) bridge.Run(read, null, cancel.Token.WaitHandle, Report);
                else Program.RunFeedback(bridge, wheel, calibration.Profile, read, limit, directory,
                    road: selectedMode == 2, stop: cancel.Token.WaitHandle, report: Report, controls: feedback);
            });
            status.Text = "Управление остановлено.";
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
        status.Text = "Остановка управления…";
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (busy)
        {
            e.Cancel = true;
            if (driving is not null)
            {
                closeAfterStop = true;
                StopDrive();
            }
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
            throw new FileNotFoundException("Плагин не собран. Распакуйте релиз целиком или выполните plugin/build.ps1 и перезапустите интерфейс.");
        using var folder = new FolderBrowserDialog
        {
            Description = "Выберите папку Vodka, где находится vodka-launcher.exe",
            UseDescriptionForTitle = true,
            ShowNewFolderButton = false
        };
        if (folder.ShowDialog(this) != DialogResult.OK) return;
        if (removePlugin && MessageBox.Show(this, "Удалить GTA6Wheel из выбранной папки Vodka?", "Удаление плагина",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;

        status.Text = removePlugin ? "Удаление плагина…" : "Установка плагина…";
        var info = new ProcessStartInfo
        {
            FileName = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"),
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true
        };
        foreach (string arg in new[] { "-NoLogo", "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass",
                     "-File", Installer, "-VodkaRoot", folder.SelectedPath })
            info.ArgumentList.Add(arg);
        if (removePlugin) info.ArgumentList.Add("-Remove");
        using var process = Process.Start(info) ?? throw new IOException("Не удалось запустить установщик.");
        var output = process.StandardOutput.ReadToEndAsync();
        var errors = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        await Task.WhenAll(output, errors);
        if (process.ExitCode != 0)
        {
            status.Text = "Проверьте папку Vodka и закройте игру.";
            MessageBox.Show(this, errors.Result.Trim(), "Ошибка установки плагина", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        status.Text = removePlugin ? "Плагин удалён." : "Плагин установлен. Теперь можно запустить Vodka.";
    }
}
