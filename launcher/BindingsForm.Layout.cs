using static GTA6Wheel.UiLanguage;
using static GTA6Wheel.Launcher.Vice;

namespace GTA6Wheel.Launcher;

internal sealed partial class BindingsForm
{
    private readonly Label headline = new() { AutoSize = true, UseMnemonic = false, Font = new Font("Segoe UI", 11, FontStyle.Bold) };
    private readonly Label hint = new() { AutoSize = true, UseMnemonic = false, ForeColor = Muted };
    private readonly Label pending = new() { AutoSize = true, ForeColor = Peach, Anchor = AnchorStyles.Left,
        Text = Localize("Не сохранено"), Margin = new Padding(13, 3, 3, 0) };
    private readonly Label[] actions = new Label[WheelButtons.Actions.Length];
    private readonly Button[] assignments = new Button[WheelButtons.Actions.Length];
    private readonly Button[] clears = new Button[WheelButtons.Actions.Length];
    private readonly SwitchBox invert = new(Localize("Инвертировать усилие FFB"));
    private readonly Button undo = new() { Text = Localize("Отменить шаг") };
    private readonly Button reset = new() { Text = Localize("Сбросить кнопки") };
    private readonly Button save = new() { Text = Localize("Сохранить"), DialogResult = DialogResult.OK };
    private readonly Button cancelCapture = new() { Text = Localize("Отмена") };
    private readonly Button swap = new() { Text = Localize("Обменять") };
    private readonly Button move = new() { Text = Localize("Перенести") };
    private readonly ToolTip tips = new() { InitialDelay = 350, ReshowDelay = 120 };
    private static readonly Color Active = Color.FromArgb(69, 39, 65);

    private void BuildLayout(string device)
    {
        SuspendLayout();
        Text = Localize("Кнопки и FFB");
        Font = new Font("Segoe UI", 10);
        BackColor = Vice.Background;
        ForeColor = Ink;
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        StartPosition = FormStartPosition.CenterParent;
        MinimumSize = new Size(820, 480);
        ClientSize = new Size(984, 640);
        MinimizeBox = false;
        var cancel = new Button { Text = Localize("Закрыть"), DialogResult = DialogResult.Cancel };
        CancelButton = cancel;
        foreach (var button in new[] { undo, reset, cancelCapture, swap, move, save, cancel })
            StyleButton(button, button == save);

        tips.SetToolTip(undo, "Ctrl + Z");
        tips.SetToolTip(save, "Ctrl + S");
        tips.SetToolTip(cancelCapture, "Esc");
        tips.SetToolTip(reset, Localize("Вернуть исходные назначения кнопок. Направление FFB не изменится."));
        tips.SetToolTip(swap, Localize("Поменять кнопки двух действий местами."));
        tips.SetToolTip(move, Localize("Снять кнопку с прежнего действия и назначить новому."));

        var title = new Label { Text = Localize("Кнопки руля"), Font = new Font("Segoe UI", 15, FontStyle.Bold),
            AutoSize = true, ForeColor = Pink, Anchor = AnchorStyles.Left };
        var model = new Label { Text = device, UseMnemonic = false, AutoEllipsis = true,
            Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleRight, ForeColor = Muted };
        var header = new TableLayoutPanel { ColumnCount = 3, Dock = DockStyle.Top, Height = 52,
            Padding = new Padding(18, 0, 18, 0) };
        header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        header.Controls.Add(title, 0, 0);
        header.Controls.Add(pending, 1, 0);
        header.Controls.Add(model, 2, 0);

        var messages = new TableLayoutPanel { ColumnCount = 1, AutoSize = true, Dock = DockStyle.Fill };
        messages.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        messages.Controls.Add(headline);
        messages.Controls.Add(hint);
        var decisions = Row(swap, move, cancelCapture);
        var banner = Bar(messages, decisions);
        banner.Dock = DockStyle.Top;

        var left = Column(Group("Вождение", Pink, 2, 0, 1, 8, 9), Group("Кнопки геймпада", Peach, 5, 4, 3, 7));
        var right = Column(Group("Камера и стики", Pink, 6, 12, 10, 11), Group("Крестовина", Peach, 13, 14, 15, 16));
        var pov = new Label { AutoSize = true, ForeColor = Muted, Margin = new Padding(10, 6, 0, 0),
            Text = Localize("В этом окне усилие на руле выключено."), MaximumSize = new Size(350, 0) };
        right.Controls.Add(pov);
        var columns = new TableLayoutPanel { ColumnCount = 2, Dock = DockStyle.Top, AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(10, 3, 10, 10) };
        columns.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        columns.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        columns.Controls.Add(left);
        columns.Controls.Add(right);
        var scroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
        scroll.Controls.Add(columns);

        var footer = Bar(invert, Row(undo, reset, cancel, save));
        footer.Dock = DockStyle.Bottom;
        Controls.AddRange([scroll, footer, banner, header]);
        ResumeLayout(true);
    }

    private static FlowLayoutPanel Row(params Control[] items)
    {
        var row = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Anchor = AnchorStyles.Right, WrapContents = false, Margin = Padding.Empty };
        row.Controls.AddRange(items);
        return row;
    }

    private static TableLayoutPanel Bar(Control left, Control right)
    {
        var bar = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Padding = new Padding(16, 9, 16, 9),
            BackColor = Surface };
        bar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        bar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        bar.Controls.Add(left);
        bar.Controls.Add(right);
        return bar;
    }

    private static TableLayoutPanel Column(params Control[] groups)
    {
        var column = new TableLayoutPanel { ColumnCount = 1, AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Top, Margin = new Padding(8, 0, 8, 0) };
        column.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        column.Controls.AddRange(groups);
        return column;
    }

    private TableLayoutPanel Group(string name, Color accent, params int[] indices)
    {
        var group = new TableLayoutPanel { AutoSize = true, Dock = DockStyle.Top, ColumnCount = 3,
            AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(9, 4, 6, 5),
            Margin = new Padding(0, 9, 0, 0), BackColor = Surface };
        group.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        group.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 158));
        group.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 34));
        var heading = new Label { Text = Localize(name), ForeColor = accent, AutoSize = true,
            Margin = new Padding(5, 3, 0, 5), Font = new Font("Segoe UI", 10, FontStyle.Bold) };
        group.Controls.Add(heading, 0, 0);
        group.SetColumnSpan(heading, 3);
        int row = 1;
        foreach (int i in indices)
        {
            string text = ActionName(i);
            var label = actions[i] = new Label { Text = text, Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft, Cursor = Cursors.Hand, AutoEllipsis = true,
                Margin = new Padding(5, 1, 1, 1) };
            var bind = assignments[i] = new Button { FlatStyle = FlatStyle.Flat, Height = 35, Dock = DockStyle.Top,
                Cursor = Cursors.Hand, Margin = new Padding(1, 2, 1, 2), UseMnemonic = false };
            bind.FlatAppearance.MouseOverBackColor = Active;
            var clear = clears[i] = new Button { FlatStyle = FlatStyle.Flat, Text = "×",
                Font = new Font("Segoe UI", 13), ForeColor = Muted, Cursor = Cursors.Hand,
                Dock = DockStyle.Fill, Margin = new Padding(2), AccessibleName = LocalizeFormat($"Снять назначение — {text}") };
            clear.FlatAppearance.BorderSize = 0;
            clear.FlatAppearance.MouseOverBackColor = Active;
            tips.SetToolTip(clear, Localize("Снять назначение") + "  ·  Del");
            tips.SetToolTip(label, text);
            label.Click += (_, _) => { bind.Focus(); Choose(i); };
            bind.Click += (_, _) => Choose(i);
            clear.Click += (_, _) =>
            {
                editor.Clear(i);
                Idle(LocalizeFormat($"Назначение снято — {text}"));
                bind.Focus();
            };
            group.Controls.Add(label, 0, row);
            group.Controls.Add(bind, 1, row);
            group.Controls.Add(clear, 2, row);
            row++;
        }
        return group;
    }

    private void Message(string title, string detail, Color accent)
    {
        headline.Text = title;
        headline.ForeColor = accent;
        hint.Text = detail;
    }

    private void RefreshRows()
    {
        bool conflict = editor.Conflict >= 0;
        bool idle = !disconnected && editor.Target < 0;
        pending.Visible = editor.Changed;
        swap.Visible = conflict && editor[editor.Target] != 0;
        move.Visible = conflict;
        cancelCapture.Visible = editor.Target >= 0;
        undo.Enabled = idle && editor.CanUndo;
        reset.Enabled = invert.Enabled = save.Enabled = idle;
        for (int i = 0; i < actions.Length; i++)
        {
            int number = editor[i];
            bool selected = editor.Target == i;
            bool pressed = highlighted == i || (i >= 13 && (arrows & (1 << (i - 13))) != 0);
            Color accent = selected ? Pink : editor.Conflict == i ? Peach : pressed ? Mint : Ink;
            var bind = assignments[i];
            var clear = clears[i];
            bind.Text = selected && !conflict ? Localize("Нажмите кнопку…")
                : number > 0 ? ButtonName(number) : i >= 13 ? "POV  ·  " + Localize("Авто") : Localize("Назначить");
            bind.AccessibleName = $"{ActionName(i)} — {bind.Text}";
            bind.BackColor = selected ? Active : Vice.Background;
            bind.FlatAppearance.BorderColor = accent == Ink ? Line : accent;
            bind.ForeColor = number == 0 && accent == Ink ? Muted : accent;
            actions[i].ForeColor = accent;
            bind.TabStop = !conflict && !disconnected;
            clear.Visible = clear.Enabled = idle && number > 0;
        }
    }
}
