using static GTA6Wheel.UiLanguage;

namespace GTA6Wheel.Launcher;

internal sealed partial class MainForm
{
    private volatile FovProfile lens = FovProfile.Load(Program.DataDirectory());

    private Control FovPanel()
    {
        var enabled = new CheckBox { Text = Localize("Динамический FOV"), AutoSize = true,
            Checked = lens.Enabled, Margin = new Padding(3, 10, 8, 3) };
        var summary = TextLabel("");
        summary.Margin = new Padding(3, 10, 8, 3);
        var edit = new Button { Text = Localize("Настроить…") };
        var reset = new Button { Text = Localize("По умолчанию") };
        var apply = new Button { Text = Localize("Применить") };
        StyleButton(edit);
        StyleButton(reset);
        StyleButton(apply, primary: true);
        var fields = new TableLayoutPanel { ColumnCount = 4, AutoSize = true, Visible = false,
            AutoSizeMode = AutoSizeMode.GrowAndShrink };
        NumericUpDown Field(string title, int min, int max, int step)
        {
            var control = new NumericUpDown { Minimum = min, Maximum = max, Increment = step,
                Width = 70, AccessibleName = title, Margin = new Padding(3, 3, 18, 3) };
            fields.Controls.Add(TextLabel(title));
            fields.Controls.Add(control);
            return control;
        }
        var low = Field(Localize("Базовый угол, °"), FovProfile.MinAngle, 120, 1);
        var high = Field(Localize("На скорости, °"), FovProfile.MinAngle, 120, 1);
        var startAt = Field(Localize("Начало, км/ч"), 0, 399, 5);
        var endAt = Field(Localize("Максимум при, км/ч"), 1, 400, 5);
        var smooth = Field(Localize("Сглаживание, мс"), 50, 2000, 50);
        var actions = Row(apply, reset);
        fields.Controls.Add(actions);
        fields.SetColumnSpan(actions, 4);
        var help = TextLabel(Localize("В салоне удерживайте Share и нажимайте крестовину или стрелки клавиатуры. Также работает Ctrl со стрелками. ↑/↓ меняют угол на 2°, ← возвращает вид Vodka, → восстанавливает профиль. Короткое нажатие Share меняет камеру."));
        help.MaximumSize = new Size(550, 0);
        fields.Controls.Add(help);
        fields.SetColumnSpan(help, 4);
        void Fill(FovProfile value)
        {
            low.Value = value.Base;
            high.Value = value.Peak;
            startAt.Value = value.StartKmh;
            endAt.Value = value.EndKmh;
            smooth.Value = value.SmoothMs;
        }
        var stockHelp = TextLabel(Localize("Камера Vodka использует посадку игры. Угол обзора меняется в игре через F10 → Picture → First-person FOV."));
        stockHelp.MaximumSize = new Size(550, 0);
        void Summary()
        {
            stockHelp.Visible = !lens.Enabled;
            edit.Visible = lens.Enabled;
            if (!lens.Enabled)
            {
                fields.Visible = false;
                edit.Text = Localize("Настроить…");
            }
            summary.Text = lens.Enabled
            ? LocalizeFormat($"{lens.Base}° → {lens.Peak}°  ·  {lens.StartKmh}–{lens.EndKmh} км/ч")
            : Localize("Обзор Vodka");
        }
        bool Save(FovProfile next)
        {
            if (!next.Valid)
            {
                MessageBox.Show(this, Localize("Максимальный угол должен быть не меньше базового, а конечная скорость выше начальной."));
                return false;
            }
            try { next.Save(Program.DataDirectory()); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                MessageBox.Show(this, ex.Message, Localize("Не удалось сохранить FOV"));
                return false;
            }
            lens = next;
            Summary();
            return true;
        }
        enabled.CheckedChanged += (_, _) =>
        {
            if (lens.Enabled != enabled.Checked && !Save(lens with { Enabled = enabled.Checked }))
                enabled.Checked = lens.Enabled;
        };
        edit.Click += (_, _) =>
        {
            if (!fields.Visible) Fill(lens);
            fields.Visible = !fields.Visible;
            edit.Text = fields.Visible ? Localize("Свернуть") : Localize("Настроить…");
        };
        apply.Click += (_, _) =>
        {
            if (Save(new(enabled.Checked, (int)low.Value, (int)high.Value, (int)startAt.Value,
                (int)endAt.Value, (int)smooth.Value)))
                edit.PerformClick();
        };
        reset.Click += (_, _) => Fill(new());
        Summary();
        return Section(Localize("Вид из салона  ·  Vodka 0.7.3"), Row(enabled, summary, edit), stockHelp, fields);
    }
}
