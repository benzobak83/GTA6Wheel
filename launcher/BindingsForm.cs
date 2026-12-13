namespace GTA6Wheel.Launcher;

internal sealed class BindingsForm : Form
{
    private readonly ListBox actions = new() { Dock = DockStyle.Fill, IntegralHeight = false, AccessibleName = T("Actions", "Действия") };
    private readonly Label hint = new() { Dock = DockStyle.Fill };
    private readonly CheckBox invert = new() { Text = T("Invert FFB force", "Инвертировать усилие FFB"), AutoSize = true };
    private readonly System.Windows.Forms.Timer scan = new() { Interval = 35 };
    private readonly int[] mapping;
    internal WheelSettings Settings => new(mapping, invert.Checked);

    internal BindingsForm(DirectInputWheel wheel, WheelSettings settings)
    {
        mapping = (int[])settings.Mapping.Clone();
        invert.Checked = settings.InvertForce;
        Text = T("Buttons and FFB", "Кнопки и FFB");
        Font = new Font("Segoe UI", 10);
        StartPosition = FormStartPosition.CenterParent;
        MinimumSize = new Size(480, 420);
        ClientSize = new Size(500, 568);
        var panel = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Padding = new Padding(14) };
        panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        panel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 51));
        panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var clear = new Button { Text = T("Clear", "Снять"), AutoSize = true };
        var reset = new Button { Text = T("Reset", "Сбросить"), AutoSize = true };
        var save = new Button { Text = T("Save", "Сохранить"), AutoSize = true, DialogResult = DialogResult.OK };
        var cancel = new Button { Text = T("Cancel", "Отмена"), AutoSize = true, DialogResult = DialogResult.Cancel };
        var row = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill };
        row.Controls.AddRange([clear, reset, save, cancel]);
        panel.Controls.Add(new Label { AutoSize = true, MaximumSize = new Size(440, 0),
            Text = T("Select an action and press a wheel button. Assigning a button again moves it to the new action. The POV pad works automatically.", "Выберите действие и нажмите кнопку на руле. Повторное назначение переносит кнопку. Крестовина POV работает автоматически.") });
        panel.Controls.Add(actions);
        panel.Controls.Add(hint);
        panel.Controls.Add(invert);
        panel.Controls.Add(row);
        Controls.Add(panel);
        CancelButton = cancel;
        RefreshList(0);
        clear.Click += (_, _) =>
        {
            int index = actions.SelectedIndex;
            if (index >= 0)
            {
                mapping[index] = 0;
                RefreshList(index);
            }
        };
        reset.Click += (_, _) =>
        {
            WheelButtons.Defaults(wheel.Kit.T300).CopyTo(mapping, 0);
            invert.Checked = false;
            RefreshList(0);
        };

        // Observe rising edges only. A held button never overwrites the next row.
        var read = wheel.StartPolling();
        var last = (bool[])wheel.RawButtons.Clone();
        hint.Text = T("Waiting for a button press. Force feedback is off in this window.", "Ожидание нажатия. В этом окне усилие выключено.");
        scan.Tick += (_, _) =>
        {
            try
            {
                read();
                var current = wheel.RawButtons;
                for (int i = 0; i < Math.Min(last.Length, current.Length); i++)
                {
                    if (!current[i] || last[i] || actions.SelectedIndex < 0) continue;
                    int action = actions.SelectedIndex;
                    int old = Array.IndexOf(mapping, i + 1);
                    if (old >= 0) mapping[old] = 0;
                    mapping[action] = i + 1;
                    hint.Text = $"{T("Button", "Кнопка")} {i + 1} → {WheelButtons.ActionName(action)}";
                    RefreshList(action);
                    break;
                }
                last = (bool[])current.Clone();
            }
            catch (Exception ex) when (MainForm.IsDeviceError(ex))
            {
                scan.Stop();
                save.Enabled = false;
                hint.Text = MainForm.ErrorMessage(ex);
            }
        };
        Shown += (_, _) => scan.Start();
    }

    private void RefreshList(int selected)
    {
        actions.BeginUpdate();
        int top = actions.TopIndex;
        actions.Items.Clear();
        for (int i = 0; i < mapping.Length; i++)
        {
            string assignment = mapping[i] == 0 ? T("Unassigned", "не назначено") :
                $"{T("Button", "кнопка")} {mapping[i]}";
            actions.Items.Add($"{WheelButtons.ActionName(i)}    —    {assignment}");
        }
        actions.SelectedIndex = selected;
        if (top >= 0) actions.TopIndex = top;
        actions.EndUpdate();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) scan.Dispose();
        base.Dispose(disposing);
    }
}
