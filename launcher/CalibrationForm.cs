namespace GTA6Wheel.Launcher;

internal sealed class CalibrationForm(DirectInputWheel wheel, ProfileStore store) : Form
{
    private readonly NumericUpDown degrees = new() { Minimum = 40, Maximum = 1080, Width = 100 };
    private readonly Label instruction = new() { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft };
    private readonly Label stage = new() { AutoSize = true, ForeColor = Color.FromArgb(22, 107, 89) };
    private readonly Button next = new() { AutoSize = true };
    private readonly List<int[]> samples = [];
    private readonly bool replace = File.Exists(store.FilePath);
    private int step = -1;

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        Text = "Калибровка руля";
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
        var cancel = new Button { Text = "Отмена", AutoSize = true, DialogResult = DialogResult.Cancel };
        var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, FlowDirection = FlowDirection.RightToLeft };
        actions.Controls.AddRange([next, cancel]);
        layout.Controls.Add(stage, 0, 0);
        layout.Controls.Add(instruction, 0, 1);
        layout.Controls.Add(degrees, 0, 2);
        layout.Controls.Add(actions, 0, 3);
        Controls.Add(layout);

        degrees.AccessibleName = "Угол поворота руля в градусах";
        try { degrees.Value = store.Load(wheel.Configuration).Profile.Degrees; }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            degrees.Value = 900;
        }
        AcceptButton = next;
        CancelButton = cancel;
        next.Click += (_, _) => Advance();
        ShowStep();
    }

    private void ShowStep()
    {
        int count = Program.CalibrationSteps.Count;
        degrees.Visible = step == -1;
        stage.Text = step switch
        {
            -1 => "Угол поворота",
            _ when step == count => "Проверка завершена",
            _ => $"Замер {step + 1} из {count}"
        };
        instruction.Text = step switch
        {
            -1 => "Укажите полный угол поворота в градусах из панели управления Thrustmaster.",
            _ when step == count => replace ? "Заменить существующий профиль?" : "Сохранить профиль руля и педалей?",
            _ => Program.CalibrationSteps[step]
        };
        next.Text = step == count ? "Сохранить" : step == -1 ? "Далее" : "Записать замер";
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
            MessageBox.Show(this, ex.Message + "\nПовторите замеры.", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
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
