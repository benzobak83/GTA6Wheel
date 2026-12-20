using static GTA6Wheel.UiLanguage;

namespace GTA6Wheel.Launcher;

internal sealed partial class BindingsForm : Form
{
    private readonly System.Windows.Forms.Timer scan = new() { Interval = 35 };
    private readonly BindingEditor editor;
    private readonly Func<(bool[] Buttons, int Pov)> poll;
    private readonly bool t300;
    private readonly bool showSymbols;
    private bool disconnected;
    private int lastButton, lastHat;
    private int highlighted = -1, arrows;
    internal WheelSettings Settings => editor.Snapshot();

    internal BindingsForm(DirectInputWheel wheel, WheelSettings settings)
        : this(wheel.Kit, settings, Reader(wheel)) { }

    private static Func<(bool[], int)> Reader(DirectInputWheel wheel)
    {
        var read = wheel.StartPolling();
        return () => { read(); return (wheel.RawButtons, wheel.RawPov); };
    }

    internal BindingsForm(WheelKit kit, WheelSettings settings, Func<(bool[], int)> poll)
    {
        this.poll = poll;
        t300 = kit.T300;
        showSymbols = t300 && WheelDiscovery.Name(kit.Wheel).Contains("T300RS", StringComparison.OrdinalIgnoreCase);
        editor = new BindingEditor(settings);
        BuildLayout(WheelDiscovery.Name(kit.Wheel));
        invert.Checked = editor.Inverted;
        invert.CheckedChanged += (_, _) =>
        {
            if (editor.Inverted == invert.Checked) return;
            editor.Invert(invert.Checked);
            Idle();
        };
        undo.Click += (_, _) => Undo();
        reset.Click += (_, _) =>
        {
            editor.Reset(t300);
            Idle(Localize("Назначения сброшены. Инверсия FFB сохранена."));
        };
        cancelCapture.Click += (_, _) => Idle();
        swap.Click += (_, _) => Resolve(true);
        move.Click += (_, _) => Resolve(false);
        scan.Tick += (_, _) => ReadWheel();
        Shown += (_, _) => scan.Start();
        Deactivate += (_, _) =>
        {
            if (editor.Listening && !disconnected) Idle();
        };
        Idle();
    }

    private static string ActionName(int action) => action is 3 or 4 or 5
        ? LocalizeFormat($"Кнопка {WheelButtons.Actions[action]}") : Localize(WheelButtons.Actions[action]);

    private string ButtonName(int button)
    {
        // DirectInput numbers remain visible even with the stock T300RS rim legends.
        if (!showSymbols || button > 13) return LocalizeFormat($"Кнопка {button}");
        string name = button switch
        {
            1 => Localize("Лепесток L"), 2 => Localize("Лепесток R"),
            3 => "△", 4 => "□", 5 => "○", 6 => "×", 7 => "Share", 8 => "Options",
            9 => "R2", 10 => "L2", 11 => "L3", 12 => "R3", _ => "PS"
        };
        return $"{name}   ·   №{button}";
    }

    private void Choose(int action)
    {
        if (disconnected || editor.Conflict >= 0) return;
        if (editor.Target == action) { Idle(); return; }
        // Sample now so pressing a button just before the click cannot assign it.
        ReadWheel(action);
    }

    private void ReadWheel(int? start = null)
    {
        bool[] buttons;
        int pov;
        try { (buttons, pov) = poll(); }
        catch (Exception ex) when (MainForm.IsDeviceError(ex))
        {
            scan.Stop();
            disconnected = true;
            editor.Cancel();
            Message(Localize("Нет связи с рулём"), MainForm.ErrorMessage(ex), Vice.Peach);
            RefreshRows();
            return;
        }

        int button = Array.IndexOf(buttons, true) + 1;
        int hat = (int)(WheelButtons.Map([], pov) >> 11) & 15;
        if (start.HasValue)
        {
            editor.Begin(start.Value, buttons);
            highlighted = -1;
            arrows = 0;
            Message(ActionName(start.Value), Localize("Отпустите кнопки и нажмите одну кнопку на руле. Esc — отмена."), Vice.Pink);
            RefreshRows();
        }
        else if (editor.Listening)
        {
            int target = editor.Target;
            if (editor.Capture(buttons))
            {
                if (editor.Conflict >= 0)
                {
                    Message(LocalizeFormat($"{ButtonName(button)} уже назначена"),
                        LocalizeFormat($"Сейчас — {ActionName(editor.Conflict)}. Новое действие — {ActionName(target)}."), Vice.Peach);
                    RefreshRows();
                    cancelCapture.Focus();
                }
                else Assigned(target);
            }
            else if (hat != 0 && hat != lastHat)
                hint.Text = Localize("Крестовина работает автоматически. Нажмите отдельную кнопку или Esc.");
            else if (button > 0 && button != lastButton)
                hint.Text = Localize("Отпустите кнопки и нажмите одну кнопку на руле. Esc — отмена.");
        }
        else if (editor.Conflict < 0 && (button != lastButton || hat != lastHat) && (button != 0 || hat != 0))
        {
            // A test press only previews the current assignment, even when a row has focus.
            highlighted = editor.Find(button);
            arrows = hat;
            string input = button > 0 ? ButtonName(button) : "POV";
            string target = button > 0
                ? highlighted >= 0 ? ActionName(highlighted) : Localize("не назначено")
                : string.Join(" + ", Enumerable.Range(0, 4).Where(i => (hat & (1 << i)) != 0).Select(i => ActionName(i + 13)));
            Message($"{input}  →  {target}", Localize("Для переназначения выберите действие ниже."), Vice.Mint);
            RefreshRows();
        }
        lastButton = button;
        lastHat = hat;
    }

    private void Resolve(bool exchange)
    {
        int target = editor.Target;
        editor.Resolve(exchange);
        Assigned(target);
        assignments[target].Focus();
    }

    private void Assigned(int target)
    {
        highlighted = target;
        arrows = 0;
        Message($"{ButtonName(editor[target])}  →  {ActionName(target)}",
            Localize("Для переназначения выберите действие ниже."), Vice.Mint);
        RefreshRows();
    }

    private void Idle(string? note = null)
    {
        editor.Cancel();
        highlighted = -1;
        arrows = 0;
        Message(note ?? Localize("Нажмите кнопку на руле для проверки"),
            Localize("Чтобы назначить кнопку, выберите действие ниже. Крестовина POV работает автоматически."), Vice.Mint);
        RefreshRows();
    }

    private void Undo()
    {
        editor.Undo();
        invert.Checked = editor.Inverted;
        Idle(Localize("Последнее изменение отменено"));
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Escape && editor.Target >= 0)
        {
            int target = editor.Target;
            Idle();
            assignments[target].Focus();
            return true;
        }
        if (keyData == (Keys.Control | Keys.Z) && undo.Enabled) { Undo(); return true; }
        if (keyData == (Keys.Control | Keys.S) && save.Enabled) { save.PerformClick(); return true; }
        if (keyData == Keys.Delete)
        {
            int i = Array.FindIndex(assignments, b => b.Focused);
            if (i >= 0 && clears[i].Enabled) { clears[i].PerformClick(); return true; }
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        scan.Stop();
        if (e.CloseReason == CloseReason.UserClosing && DialogResult != DialogResult.OK &&
            !disconnected && editor.Changed)
        {
            editor.Cancel();
            if (MessageBox.Show(this, Localize("Закрыть без сохранения изменений?"), Text,
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
            {
                e.Cancel = true;
                DialogResult = DialogResult.None;
                Idle();
                scan.Start();
            }
        }
        base.OnFormClosing(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            scan.Dispose();
            tips.Dispose();
        }
        base.Dispose(disposing);
    }
}
