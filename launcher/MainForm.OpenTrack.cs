using System.Text.Json;
using static GTA6Wheel.UiLanguage;

namespace GTA6Wheel.Launcher;

internal sealed partial class MainForm
{
    private readonly ComboBox lookSource = new()
    {
        DropDownStyle = ComboBoxStyle.DropDownList, Width = 190,
        AccessibleName = Localize("Источник обзора"),
        Items = { Localize("Веб-камера"), "OpenTrack (UDP)" }, SelectedIndex = 0
    };
    private readonly NumericUpDown port = new()
    {
        AccessibleName = Localize("Порт UDP"), Width = 78, Minimum = 1, Maximum = 65535, Value = 4242
    };
    private readonly CheckBox invertX = new() { AutoSize = true, Text = Localize("Инверсия X") };
    private readonly CheckBox invertY = new() { AutoSize = true, Text = Localize("Инверсия Y") };
    private readonly CheckBox yawOnly = new() { AutoSize = true, Text = Localize("Только по горизонтали") };
    private readonly Button testSignal = new() { Text = Localize("Проверить сигнал") };
    private readonly System.Windows.Forms.Timer previewTimer = new() { Interval = 200 };
    private OpenTrackReceiver? preview;
    private bool UsingOpenTrack => lookSource.SelectedIndex == 1;
    private static string TrackPath => Path.Combine(Program.DataDirectory(), "opentrack.json");

    private Control[] SourceRows()
    {
        var webcamActions = Row(setupLook, calibrateEyes, editLook);
        var address = Row(TextLabel("127.0.0.1"), TextLabel(Localize("Порт UDP")), port, testSignal);
        var axes = Row(yawOnly, invertX, invertY);
        Vice.StyleButton(testSignal);
        try
        {
            if (File.Exists(TrackPath) &&
                JsonSerializer.Deserialize<OpenTrackSettings>(File.ReadAllText(TrackPath)) is { Port: >= 1 and <= 65535 } saved)
            {
                port.Value = saved.Port;
                invertX.Checked = saved.InvertX;
                invertY.Checked = saved.InvertY;
                yawOnly.Checked = saved.HorizontalOnly;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            status.Text = ex.Message;
        }

        void SwitchSource()
        {
            StopPreview();
            address.Visible = axes.Visible = UsingOpenTrack;
            webcamActions.Visible = !UsingOpenTrack;
            lookFields.Visible = !UsingOpenTrack && editing;
            useLook.Checked = false;
            RefreshLook();
        }
        lookSource.SelectedIndexChanged += (_, _) => SwitchSource();
        port.ValueChanged += (_, _) => RefreshLook();
        yawOnly.CheckedChanged += (_, _) => UpdateLookButtons();
        previewTimer.Tick += (_, _) =>
        {
            if (preview != null) cameraStatus.Text = preview.Status(out _);
        };
        testSignal.Click += (_, _) =>
        {
            if (preview != null)
            {
                StopPreview();
                RefreshLook();
                return;
            }
            try
            {
                preview = new OpenTrackReceiver(TrackSettings());
                testSignal.Text = Localize("Завершить проверку");
                UpdateLookButtons();
                cameraStatus.Text = preview.Status(out _);
                previewTimer.Start();
            }
            catch (IOException ex) { cameraStatus.Text = ex.Message; }
        };
        Disposed += (_, _) => { previewTimer.Dispose(); preview?.Dispose(); };
        SwitchSource();
        return [Row(TextLabel(Localize("Источник обзора")), lookSource), webcamActions, address, axes];
    }

    private void StopPreview()
    {
        if (preview == null) return;
        previewTimer.Stop();
        preview.Dispose();
        preview = null;
        testSignal.Text = Localize("Проверить сигнал");
    }

    private OpenTrackSettings TrackSettings()
    {
        var settings = new OpenTrackSettings((int)port.Value, invertX.Checked, invertY.Checked, yawOnly.Checked);
        try
        {
            Directory.CreateDirectory(Program.DataDirectory());
            File.WriteAllText(TrackPath, JsonSerializer.Serialize(settings));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new IOException(Localize("Не удалось сохранить настройки OpenTrack.") + " " + ex.Message, ex);
        }
        return settings;
    }
}
