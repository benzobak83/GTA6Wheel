namespace GTA6Wheel.Launcher;

internal sealed partial class MainForm
{
    private readonly Button setupLook = new();
    private readonly Button editLook = new() { Text = "Параметры" };
    private readonly Button saveLook = new() { Text = "Сохранить", Enabled = false };
    private readonly CheckBox useLook = new()
    {
        Text = "Включать при заезде", AutoSize = true, Margin = new Padding(12, 10, 0, 0)
    };
    private readonly Label cameraStatus = new() { AutoSize = true, MaximumSize = new Size(565, 0) };
    private readonly TableLayoutPanel lookFields = new()
    {
        ColumnCount = 4, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Visible = false
    };
    private readonly CheckBox gazeHorizontal = new() { AutoSize = true, Text = LookProfile.Options["gazeHorizontal"].Label };
    private readonly Dictionary<string, NumericUpDown> inputs = new();
    private CancellationTokenSource? installingLook;
    private Webcam? camera;
    private bool calibrated, editing, loading, dirty;

    private Control LookPanel()
    {
        var defaults = new Button { Text = "По умолчанию" };
        var direct = new Button { Text = "Голова 1:1" };
        foreach (var button in new[] { setupLook, editLook, defaults, direct, saveLook }) StyleButton(button);
        foreach (var (key, option) in LookProfile.Options)
        {
            if (key == "gazeHorizontal") continue;
            var input = new NumericUpDown
            {
                AccessibleName = option.Label, Minimum = option.Min, Maximum = option.Max,
                Value = option.Initial, Width = 70, Margin = new Padding(3, 3, 16, 3)
            };
            input.ValueChanged += (_, _) =>
            {
                if (!loading) dirty = saveLook.Enabled = true;
            };
            inputs.Add(key, input);
            lookFields.Controls.Add(TextLabel(option.Label));
            lookFields.Controls.Add(input);
        }
        gazeHorizontal.CheckedChanged += (_, _) =>
        {
            if (!loading) dirty = saveLook.Enabled = true;
        };
        lookFields.Controls.Add(gazeHorizontal);
        lookFields.SetColumnSpan(gazeHorizontal, 4);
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
        };
        direct.Click += (_, _) =>
        {
            inputs["head"].Value = 100;
            inputs["eyes"].Value = 0;
            inputs["dead"].Value = 0;
        };
        saveLook.Click += (_, _) => SaveLook();
        setupLook.Click += async (_, _) =>
        {
            if (installingLook != null) installingLook.Cancel();
            else await RunOperation(PrepareLook);
        };
        return Section("Обзор по положению головы  ·  GENERAL WEBCAM",
            Row(setupLook, editLook, useLook), cameraStatus, lookFields);
    }

    private void ExpandLook(bool expand)
    {
        editing = lookFields.Visible = expand;
        editLook.Text = expand ? "Свернуть" : "Параметры";
    }

    private void UpdateLookButtons()
    {
        setupLook.Enabled = installingLook != null || (!busy && Webcam.Bundled);
        editLook.Enabled = lookFields.Enabled = !busy && calibrated;
        useLook.Enabled = !busy && calibrated && Webcam.Available;
    }

    private void RefreshLook()
    {
        setupLook.Text = Webcam.Available ? "Настроить взгляд…" : "Установить модуль";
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
            loading = false;
            saveLook.Enabled = false;
        }
        cameraStatus.Text = !Webcam.Bundled ? "Не хватает файлов модуля. Проверьте папку tracking и Start-EyeTrack.cmd."
            : !Webcam.Available ? "Для установки нужны Python 3.12 x64 и интернет. Камера пока выключена."
            : !calibrated ? "Для включения пройдите калибровку по 9 точкам."
            : "При запуске смотрите прямо. Чтобы задать центр заново, удерживайте PS 0,75 с.";
        UpdateLookButtons();
    }

    private bool SaveLook()
    {
        if (!dirty) return true;
        try
        {
            var values = inputs.ToDictionary(p => p.Key, p => (int)p.Value.Value);
            values["gazeHorizontal"] = gazeHorizontal.Checked ? 1 : 0;
            LookProfile.Save(Webcam.ProfilePath, values);
            dirty = saveLook.Enabled = false;
            cameraStatus.Text = "Параметры сохранены. Калибровка осталась прежней.";
            return true;
        }
        catch (Exception ex) when (IsDeviceError(ex))
        {
            MessageBox.Show(this, ErrorMessage(ex), "Не удалось сохранить параметры обзора",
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
                cameraStatus.Text = "Открываю окно калибровки…";
                await Webcam.Setup();
                return;
            }
            using var cancel = new CancellationTokenSource();
            installingLook = cancel;
            setupLook.Text = "Отменить установку";
            UpdateLookButtons();
            cameraStatus.Text = "Подготовка Python и установка зависимостей…";
            await Webcam.Install(cancel.Token);
        }
        catch (OperationCanceledException) { status.Text = "Установка модуля отменена."; }
        catch (Exception ex) when (IsDeviceError(ex))
        {
            MessageBox.Show(this, ErrorMessage(ex), "GENERAL WEBCAM", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        finally { installingLook = null; }
    }
}
