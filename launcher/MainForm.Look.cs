using static GTA6Wheel.UiLanguage;
namespace GTA6Wheel.Launcher;

internal sealed partial class MainForm
{
    private readonly CheckBox gazeHorizontal = new() { AutoSize = true, Text = Localize(LookProfile.Options["gazeHorizontal"].Label) };
    private readonly CheckBox horizontalOnly = new() { AutoSize = true, Text = Localize(LookProfile.Options["horizontal"].Label) };
    private readonly Button setupLook = new();
    private readonly Button calibrateEyes = new() { Text = Localize("Калибровать глаза…") };
    private readonly Button editLook = new() { Text = Localize("Параметры") };
    private readonly Button saveLook = new() { Text = Localize("Сохранить"), Enabled = false };
    private readonly CheckBox useLook = new()
    {
        Text = Localize("Включать при заезде"), AutoSize = true, Margin = new Padding(12, 10, 0, 0)
    };
    private readonly Label cameraStatus = new() { AutoSize = true, MaximumSize = new Size(565, 0) };
    private readonly TableLayoutPanel lookFields = new()
    {
        ColumnCount = 4, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Visible = false
    };
    private readonly Dictionary<string, NumericUpDown> inputs = new();
    private CancellationTokenSource? installingLook;
    private ILookSource? camera;
    private bool calibrated, editing, loading, dirty;

    private Control LookPanel()
    {
        var defaults = new Button { Text = Localize("По умолчанию") };
        var direct = new Button { Text = Localize("Голова 1:1") };
        foreach (var button in new[] { setupLook, calibrateEyes, editLook, defaults, direct, saveLook }) StyleButton(button);
        foreach (var (key, option) in LookProfile.Options)
        {
            if (key is "horizontal" or "gazeHorizontal") continue;
            var input = new NumericUpDown
            {
                AccessibleName = Localize(option.Label), Minimum = option.Min, Maximum = option.Max,
                Value = option.Initial, Width = 70, Margin = new Padding(3, 3, 16, 3)
            };
            input.ValueChanged += (_, _) =>
            {
                if (!loading) dirty = saveLook.Enabled = true;
            };
            inputs.Add(key, input);
            lookFields.Controls.Add(TextLabel(Localize(option.Label)));
            lookFields.Controls.Add(input);
        }
        horizontalOnly.CheckedChanged += (_, _) =>
        {
            inputs["pitchGain"].Enabled = inputs["pitch"].Enabled = !horizontalOnly.Checked;
            if (!loading) dirty = saveLook.Enabled = true;
        };
        gazeHorizontal.CheckedChanged += (_, _) =>
        {
            if (!loading) dirty = saveLook.Enabled = true;
        };
        lookFields.Controls.Add(gazeHorizontal);
        lookFields.SetColumnSpan(gazeHorizontal, 2);
        lookFields.Controls.Add(horizontalOnly);
        lookFields.SetColumnSpan(horizontalOnly, 2);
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
            gazeHorizontal.Checked = LookProfile.Options["gazeHorizontal"].Initial != 0;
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
            cameraStatus.Text = Localize("Калибровка глаз по 9 точкам");
            await Webcam.Setup(calibrateEyes: true);
        });
        return Section(Localize("Обзор по положению головы"),
            [.. SourceRows(), useLook, cameraStatus, lookFields]);
    }

    private void ExpandLook(bool expand)
    {
        editing = lookFields.Visible = expand;
        editLook.Text = expand ? Localize("Свернуть") : Localize("Параметры");
    }

    private void UpdateLookButtons()
    {
        setupLook.Enabled = installingLook != null || (!busy && Webcam.Bundled);
        calibrateEyes.Enabled = !busy && Webcam.Available;
        editLook.Enabled = lookFields.Enabled = !busy && calibrated;
        lookSource.Enabled = testSignal.Enabled = !busy;
        port.Enabled = invertX.Enabled = yawOnly.Enabled = !busy && preview == null;
        invertY.Enabled = yawOnly.Enabled && !yawOnly.Checked;
        useLook.Enabled = !busy && (UsingOpenTrack || calibrated && Webcam.Available);
    }

    private void RefreshLook()
    {
        if (UsingOpenTrack)
        {
            cameraStatus.Text = LocalizeFormat($"В OpenTrack выберите UDP over network → 127.0.0.1:{port.Value}. Для центрирования удерживайте PS 0,75 с.");
            UpdateLookButtons();
            return;
        }
        setupLook.Text = Webcam.Available ? Localize("Настроить обзор…") : Localize("Установить модуль");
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
            gazeHorizontal.Checked = values!["gazeHorizontal"] != 0;
            horizontalOnly.Checked = values!["horizontal"] != 0;
            loading = false;
            saveLook.Enabled = false;
        }
        cameraStatus.Text = !Webcam.Bundled ? Localize("Не хватает файлов модуля. Проверьте папку tracking и Start-EyeTrack.cmd.")
            : !Webcam.Available ? Localize("Для установки нужны Python 3.12 x64 и интернет. Камера пока выключена.")
            : !calibrated ? Localize("Откройте настройки обзора и сохраните параметры.")
            : Localize("При запуске смотрите прямо. Чтобы задать центр заново, удерживайте PS 0,75 с.");
        UpdateLookButtons();
    }

    private bool SaveLook()
    {
        if (!dirty) return true;
        try
        {
            var values = inputs.ToDictionary(p => p.Key, p => (int)p.Value.Value);
            values["gazeHorizontal"] = gazeHorizontal.Checked ? 1 : 0;
            values["horizontal"] = horizontalOnly.Checked ? 1 : 0;
            LookProfile.Save(Webcam.ProfilePath, values);
            dirty = saveLook.Enabled = false;
            cameraStatus.Text = Localize("Параметры сохранены.");
            return true;
        }
        catch (Exception ex) when (IsDeviceError(ex))
        {
            MessageBox.Show(this, ErrorMessage(ex), Localize("Не удалось сохранить параметры обзора"),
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
                cameraStatus.Text = Localize("Открываю предпросмотр…");
                await Webcam.Setup();
                return;
            }
            using var cancel = new CancellationTokenSource();
            installingLook = cancel;
            setupLook.Text = Localize("Отменить установку");
            UpdateLookButtons();
            cameraStatus.Text = Localize("Подготовка Python и установка зависимостей…");
            await Webcam.Install(cancel.Token);
        }
        catch (OperationCanceledException) { status.Text = Localize("Установка модуля отменена."); }
        catch (Exception ex) when (IsDeviceError(ex))
        {
            MessageBox.Show(this, ErrorMessage(ex), Localize("Камера"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        finally { installingLook = null; }
    }
}
