namespace GTA6Wheel.Launcher;

internal sealed partial class MainForm
{
    private readonly CheckBox horizontalOnly = new() { AutoSize = true, Text = LookProfile.Options["horizontal"].DisplayLabel };
    private readonly Button setupLook = new();
    private readonly Button calibrateEyes = new() { Text = T("Calibrate eyes…", "Калибровать глаза…") };
    private readonly Button editLook = new() { Text = T("Settings", "Параметры") };
    private readonly Button saveLook = new() { Text = T("Save", "Сохранить"), Enabled = false };
    private readonly CheckBox useLook = new()
    {
        Text = T("Enable while driving", "Включать при заезде"), AutoSize = true, Margin = new Padding(12, 10, 0, 0)
    };
    private readonly Label cameraStatus = new() { AutoSize = true, MaximumSize = new Size(565, 0) };
    private readonly TableLayoutPanel lookFields = new()
    {
        ColumnCount = 4, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Visible = false
    };
    private readonly Dictionary<string, NumericUpDown> inputs = new();
    private CancellationTokenSource? installingLook;
    private Webcam? camera;
    private bool calibrated, editing, loading, dirty;

    private Control LookPanel()
    {
        var defaults = new Button { Text = T("Defaults", "По умолчанию") };
        var direct = new Button { Text = T("Head 1:1", "Голова 1:1") };
        foreach (var button in new[] { setupLook, calibrateEyes, editLook, defaults, direct, saveLook }) StyleButton(button);
        foreach (var (key, option) in LookProfile.Options)
        {
            if (key == "horizontal") continue;
            var input = new NumericUpDown
            {
                AccessibleName = option.DisplayLabel, Minimum = option.Min, Maximum = option.Max,
                Value = option.Initial, Width = 70, Margin = new Padding(3, 3, 16, 3)
            };
            input.ValueChanged += (_, _) =>
            {
                if (!loading) dirty = saveLook.Enabled = true;
            };
            inputs.Add(key, input);
            lookFields.Controls.Add(TextLabel(option.DisplayLabel));
            lookFields.Controls.Add(input);
        }
        horizontalOnly.CheckedChanged += (_, _) =>
        {
            inputs["pitchGain"].Enabled = inputs["pitch"].Enabled = !horizontalOnly.Checked;
            if (!loading) dirty = saveLook.Enabled = true;
        };
        lookFields.Controls.Add(horizontalOnly);
        lookFields.SetColumnSpan(horizontalOnly, 4);
        var actions = Row(saveLook, direct, defaults);
        lookFields.Controls.Add(actions);
        lookFields.SetColumnSpan(actions, 4);
        editLook.Click += (_, _) =>
        {
            if (!editing || SaveLook()) ExpandLook(!editing);
        };
        defaults.Click += (_, _) =>
        {
            foreach (var (key, input) in inputs) input.Value = LookProfile.Options[key].Initial;
            horizontalOnly.Checked = LookProfile.Options["horizontal"].Initial != 0;
        };
        direct.Click += (_, _) =>
        {
            inputs["head"].Value = 100;
            inputs["pitchGain"].Value = 100;
            inputs["gaze"].Value = 0;
            inputs["dead"].Value = 0;
        };
        saveLook.Click += (_, _) => SaveLook();
        setupLook.Click += async (_, _) =>
        {
            if (installingLook != null) installingLook.Cancel();
            else await RunOperation(PrepareLook);
        };
        calibrateEyes.Click += async (_, _) => await RunOperation(async () =>
        {
            if (!SaveLook()) return;
            cameraStatus.Text = T("Nine-point eye calibration", "Калибровка глаз по 9 точкам");
            await Webcam.Setup(calibrateEyes: true);
        });
        return Section(T("Head Look  ·  GENERAL WEBCAM", "Обзор по положению головы  ·  GENERAL WEBCAM"),
            Row(setupLook, calibrateEyes, editLook), useLook, cameraStatus, lookFields);
    }

    private void ExpandLook(bool expand)
    {
        editing = lookFields.Visible = expand;
        editLook.Text = expand ? T("Collapse", "Свернуть") : T("Settings", "Параметры");
    }

    private void UpdateLookButtons()
    {
        setupLook.Enabled = installingLook != null || (!busy && Webcam.Bundled);
        calibrateEyes.Enabled = !busy && Webcam.Available;
        editLook.Enabled = lookFields.Enabled = !busy && calibrated;
        useLook.Enabled = !busy && calibrated && Webcam.Available;
    }

    private void RefreshLook()
    {
        setupLook.Text = Webcam.Available ? T("Set up Head Look…", "Настроить обзор…") : T("Install tracking", "Установить модуль");
        Dictionary<string, int>? values = null;
        try { values = LookProfile.Load(Webcam.ProfilePath); }
        catch (Exception ex) when (IsDeviceError(ex)) { status.Text = ErrorMessage(ex); }
        calibrated = values != null;
        if (!calibrated || !Webcam.Available) useLook.Checked = false;
        if (!calibrated)
        {
            ExpandLook(false);
            dirty = saveLook.Enabled = false;
        }
        else if (!dirty)
        {
            loading = true;
            foreach (var (key, input) in inputs) input.Value = values![key];
            horizontalOnly.Checked = values!["horizontal"] != 0;
            loading = false;
            saveLook.Enabled = false;
        }
        cameraStatus.Text = !Webcam.Bundled ? T("Tracking files are missing. Check the tracking folder and Start-EyeTrack.cmd.", "Не хватает файлов модуля. Проверьте папку tracking и Start-EyeTrack.cmd.")
            : !Webcam.Available ? T("Installation requires Python 3.12 x64 and an internet connection. The camera is off.", "Для установки нужны Python 3.12 x64 и интернет. Камера пока выключена.")
            : !calibrated ? T("Open Head Look setup and save your settings.", "Откройте настройки обзора и сохраните параметры.")
            : T("Look straight ahead at startup. Hold PS for 0.75 s to recenter.", "При запуске смотрите прямо. Чтобы задать центр заново, удерживайте PS 0,75 с.");
        UpdateLookButtons();
    }

    private bool SaveLook()
    {
        if (!dirty) return true;
        try
        {
            var values = inputs.ToDictionary(p => p.Key, p => (int)p.Value.Value);
            values["horizontal"] = horizontalOnly.Checked ? 1 : 0;
            LookProfile.Save(Webcam.ProfilePath, values);
            dirty = saveLook.Enabled = false;
            cameraStatus.Text = T("Settings saved.", "Параметры сохранены.");
            return true;
        }
        catch (Exception ex) when (IsDeviceError(ex))
        {
            MessageBox.Show(this, ErrorMessage(ex), T("Could not save Head Look settings", "Не удалось сохранить параметры обзора"),
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return false;
        }
    }

    private async Task PrepareLook()
    {
        try
        {
            if (Webcam.Available)
            {
                if (!SaveLook()) return;
                cameraStatus.Text = T("Opening preview…", "Открываю предпросмотр…");
                await Webcam.Setup();
                return;
            }
            using var cancel = new CancellationTokenSource();
            installingLook = cancel;
            setupLook.Text = T("Cancel installation", "Отменить установку");
            UpdateLookButtons();
            cameraStatus.Text = T("Setting up Python and installing dependencies…", "Подготовка Python и установка зависимостей…");
            await Webcam.Install(cancel.Token);
        }
        catch (OperationCanceledException) { status.Text = T("Tracking installation canceled.", "Установка модуля отменена."); }
        catch (Exception ex) when (IsDeviceError(ex))
        {
            MessageBox.Show(this, ErrorMessage(ex), "GENERAL WEBCAM", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        finally { installingLook = null; }
    }
}
