using static GTA6Wheel.UiLanguage;
namespace GTA6Wheel.Launcher;

internal sealed class CalibrationForm(DirectInputWheel wheel, ProfileStore store) : Form
{
    private readonly NumericUpDown degrees = new() { Minimum = 40, Maximum = 2160, Width = 100 };
    private readonly Label instruction = new() { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft };
    private readonly Label stage = new() { AutoSize = true, ForeColor = Vice.Mint };
    private readonly Button next = new() { AutoSize = true };
    private readonly List<int[]> samples = [];
    private readonly bool replace = File.Exists(store.FilePath);
    private int step = -1;

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        Text = Localize("Калибровка руля");
        Font = new Font("Segoe UI", 10);
        AutoScaleMode = AutoScaleMode.Font;
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MinimizeBox = MaximizeBox = false;
        ClientSize = new Size(460, 220);

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(20), ColumnCount = 1 };
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var cancel = new Button { Text = Localize("Отмена"), AutoSize = true, DialogResult = DialogResult.Cancel };
        var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, FlowDirection = FlowDirection.RightToLeft };
        actions.Controls.AddRange([next, cancel]);
        layout.Controls.Add(stage, 0, 0);
        layout.Controls.Add(instruction, 0, 1);
        layout.Controls.Add(degrees, 0, 2);
        layout.Controls.Add(actions, 0, 3);
        Controls.Add(layout);

        degrees.AccessibleName = Localize("Угол поворота руля в градусах");
        try { degrees.Value = store.Load(wheel.Configuration).Profile.Degrees; }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            degrees.Value = 900;
        }
        AcceptButton = next;
        CancelButton = cancel;
        Vice.ThemeDialog(this);
        Vice.StyleButton(next, primary: true);
        next.Click += (_, _) => Advance();
        ShowStep();
    }

    private void ShowStep()
    {
        int count = Program.CalibrationSteps.Count;
        degrees.Visible = step == -1;
        stage.Text = step switch
        {
            -1 => Localize("Угол поворота"),
            _ when step == count => Localize("Проверка завершена"),
            _ => LocalizeFormat($"Замер {step + 1} из {count}")
        };
        instruction.Text = step switch
        {
            -1 => Localize("Укажите полный угол поворота в градусах из панели драйвера руля."),
            _ when step == count => replace ? Localize("Заменить существующий профиль?") : Localize("Сохранить профиль руля и педалей?"),
            _ => Localize(Program.CalibrationSteps[step])
        };
        next.Text = step == count ? Localize("Сохранить") : step == -1 ? Localize("Далее") : Localize("Записать замер");
    }

    private void Advance()
    {
        try
        {
            if (step == Program.CalibrationSteps.Count)
            {
                var profile = Program.CreateProfile(wheel.Configuration, (int)degrees.Value, samples);
                if (replace) _ = new Calibration(profile, wheel.Configuration).Map(wheel.Read());
                store.Save(profile, wheel.Configuration, overwrite: replace);
                DialogResult = DialogResult.OK;
                return;
            }
            if (step >= 0)
            {
                samples.Add(wheel.Read());
                if (samples.Count == Program.CalibrationSteps.Count)
                    _ = new Calibration(Program.CreateProfile(wheel.Configuration, (int)degrees.Value, samples),
                        wheel.Configuration);
            }
            step++;
            ShowStep();
        }
        catch (InvalidDataException ex)
        {
            MessageBox.Show(this, ex.Message + Localize("\nПовторите замеры."), Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            samples.Clear();
            step = 0;
            ShowStep();
        }
        catch (Exception ex) when (MainForm.IsDeviceError(ex))
        {
            MessageBox.Show(this, MainForm.ErrorMessage(ex), Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            DialogResult = DialogResult.Cancel;
        }
    }
}
