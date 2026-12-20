using System.Drawing.Drawing2D;
using static GTA6Wheel.UiLanguage;

namespace GTA6Wheel.Launcher;

internal static class Vice
{
    internal static readonly Color Background = Color.FromArgb(21, 19, 32);
    internal static readonly Color Surface = Color.FromArgb(34, 30, 49);
    internal static readonly Color Line = Color.FromArgb(74, 67, 91);
    internal static readonly Color Ink = Color.FromArgb(249, 246, 255);
    internal static readonly Color Muted = Color.FromArgb(198, 190, 216);
    internal static readonly Color Pink = Color.FromArgb(255, 123, 182);
    internal static readonly Color Peach = Color.FromArgb(255, 178, 131);
    internal static readonly Color Mint = Color.FromArgb(108, 231, 197);

    internal static Bitmap Art(string file)
    {
        using var stream = typeof(Vice).Assembly.GetManifestResourceStream(typeof(Vice), file)!;
        using var source = new Bitmap(stream);
        return new Bitmap(source);
    }

    internal static void StyleButton(Button button, bool primary = false)
    {
        button.AutoSize = true;
        button.AutoSizeMode = AutoSizeMode.GrowAndShrink;
        button.MinimumSize = new Size(0, 34);
        button.Padding = new Padding(10, 1, 10, 1);
        button.FlatStyle = FlatStyle.Flat;
        button.FlatAppearance.BorderSize = primary ? 0 : 1;
        button.FlatAppearance.BorderColor = Line;
        button.FlatAppearance.MouseOverBackColor = primary ? Peach : Color.FromArgb(61, 49, 73);
        button.BackColor = primary ? Pink : Surface;
        button.ForeColor = primary ? Background : Ink;
        button.Cursor = Cursors.Hand;
        button.Paint -= DrawDisabledText;
        button.Paint += DrawDisabledText;
    }

    private static void DrawDisabledText(object? sender, PaintEventArgs e)
    {
        if (sender is not Button { Enabled: false } button) return;
        var inside = Rectangle.Inflate(button.ClientRectangle, -1, -1);
        using var background = new SolidBrush(Surface);
        e.Graphics.FillRectangle(background, inside);
        TextRenderer.DrawText(e.Graphics, button.Text, button.Font, inside, Color.FromArgb(158, 150, 175),
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
    }

    internal static void ThemeInputs(Control parent, bool dialog = false)
    {
        foreach (Control child in parent.Controls)
        {
            switch (child)
            {
                case NumericUpDown number:
                    number.BorderStyle = BorderStyle.FixedSingle;
                    number.BackColor = Background;
                    number.ForeColor = Ink;
                    break;
                case ComboBox combo:
                    combo.FlatStyle = FlatStyle.Flat;
                    combo.BackColor = Background;
                    combo.ForeColor = Ink;
                    break;
                case ListBox list:
                    list.BackColor = Surface;
                    list.ForeColor = Ink;
                    list.BorderStyle = BorderStyle.None;
                    break;
                case Button button when dialog:
                    StyleButton(button, button.DialogResult == DialogResult.OK);
                    break;
                default:
                    ThemeInputs(child, dialog);
                    break;
            }
        }
    }

    internal static void ThemeDialog(Form dialog)
    {
        dialog.BackColor = Background;
        dialog.ForeColor = Ink;
        ThemeInputs(dialog, dialog: true);
    }
}

internal sealed class WheelView : Control
{
    private readonly Bitmap rim = Vice.Art("Rim.png");
    private int? angle;

    internal WheelView()
    {
        DoubleBuffered = true;
        ResizeRedraw = true;
        Dock = DockStyle.Fill;
        AccessibleName = Localize("Поворот руля");
        AccessibleRole = AccessibleRole.Graphic;
    }

    internal void ShowAngle(int? degrees)
    {
        if (angle == degrees) return;
        angle = degrees;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        int height = Font.Height + 8;
        int size = Math.Min(Width, Height - height);
        if (size <= 0) return;
        var saved = g.Save();
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.TranslateTransform(Width / 2f, (Height - height) / 2f);
        g.RotateTransform(angle ?? 0);
        g.DrawImage(rim, -size / 2, -size / 2, size, size);
        g.Restore(saved);
        var value = angle.HasValue ? $"{angle}°" : "—";
        TextRenderer.DrawText(g, $"{AccessibleName}   {value}", Font,
            new Rectangle(0, Height - height, Width, height), Vice.Muted,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) rim.Dispose();
        base.Dispose(disposing);
    }
}

// Keep the native checkbox's keyboard and accessibility behavior.
internal sealed class SwitchBox : CheckBox
{
    internal SwitchBox(string label)
    {
        Text = label;
        AutoSize = true;
        Cursor = Cursors.Hand;
        DoubleBuffered = true;
        FlatStyle = FlatStyle.Flat;
        ResizeRedraw = true;
        Anchor = AnchorStyles.Left;
    }

    public override Size GetPreferredSize(Size proposedSize) =>
        TextRenderer.MeasureText(Text, Font) + new Size(LogicalToDeviceUnits(47), LogicalToDeviceUnits(10));

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        // Flat CheckBox skips background painting. The shared buffer may still contain another control.
        g.Clear(BackColor);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        int d = LogicalToDeviceUnits(16), y = (Height - d) / 2;
        using var track = new Pen(!Enabled ? Vice.Line : Checked ? Vice.Pink : Vice.Line, d)
            { StartCap = LineCap.Round, EndCap = LineCap.Round };
        g.DrawLine(track, d / 2 + 1, Height / 2, d * 3 / 2 + 1, Height / 2);
        g.FillEllipse(Enabled ? Brushes.White : Brushes.Silver,
            (Checked ? d : 0) + 3, y + 2, d - 4, d - 4);
        int left = LogicalToDeviceUnits(40);
        TextRenderer.DrawText(g, Text, Font, new Rectangle(left, 0, Math.Max(0, Width - left), Height),
            Enabled ? ForeColor : Vice.Muted, TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
        if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g, ClientRectangle, ForeColor, BackColor);
    }
}

internal sealed class EffectSlider : Control
{
    private readonly int step;
    private readonly int minimum;
    private readonly int maximum;
    private readonly Func<int, string> format;
    private int value;
    internal event EventHandler? ValueChanged;
    internal int Value
    {
        get => value;
        set
        {
            int next = Math.Clamp((int)Math.Round((double)value / step) * step, minimum, maximum);
            if (this.value == next) return;
            this.value = next;
            Invalidate();
            AccessibilityNotifyClients(AccessibleEvents.ValueChange, -1);
            ValueChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    internal EffectSlider(string label, int initial, Color color, bool fine = false)
        : this(label, initial, color, fine ? 1 : 0, fine ? ForceFeedback.Ceiling / 100 : 100,
            fine ? 1 : 25, n => $"{n}%") { }

    internal EffectSlider(string label, int initial, Color color, int minimum, int maximum,
        int step, Func<int, string> format)
    {
        Text = AccessibleName = label;
        AccessibleRole = AccessibleRole.Slider;
        this.step = step;
        this.minimum = minimum;
        this.maximum = maximum;
        this.format = format;
        value = Math.Clamp(initial, minimum, maximum);
        ForeColor = color;
        Cursor = Cursors.Hand;
        DoubleBuffered = ResizeRedraw = true;
        Dock = DockStyle.Fill;
        TabStop = true;
        Margin = new Padding(12, 1, 12, 1);
    }

    private int Radius => LogicalToDeviceUnits(6);

    protected override void OnPaint(PaintEventArgs e)
    {
        int r = Radius, y = Height - r - 4, w = Width - 2 * r - 4;
        if (w <= 0) return;
        int x = r + 2 + (value - minimum) * w / (maximum - minimum);
        var label = new Rectangle(0, 0, Width, y - r);
        var color = Enabled ? ForeColor : Vice.Muted;
        var g = e.Graphics;
        TextRenderer.DrawText(g, Text, Font, label, Enabled ? Vice.Ink : Vice.Muted, TextFormatFlags.VerticalCenter);
        TextRenderer.DrawText(g, format(value), Font, label, color, TextFormatFlags.VerticalCenter | TextFormatFlags.Right);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var track = new Pen(Vice.Line, LogicalToDeviceUnits(4));
        using var fill = new Pen(Enabled ? color : Color.Gray, track.Width);
        g.DrawLine(track, r + 2, y, Width - r - 2, y);
        g.DrawLine(fill, r + 2, y, x, y);
        g.FillEllipse(Enabled ? Brushes.White : Brushes.Silver, x - r, y - r, r * 2, r * 2);
        if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g, ClientRectangle, ForeColor, BackColor);
    }

    private void Drag(int x) => Value = minimum + (int)Math.Round((x - Radius - 2) * (double)(maximum - minimum) /
        Math.Max(1, Width - 2 * Radius - 4));

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        Focus();
        if (e.Y >= Height - 2 * Radius - LogicalToDeviceUnits(9)) { Capture = true; Drag(e.X); }
        else Capture = false;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (Capture && e.Button == MouseButtons.Left) Drag(e.X);
    }

    protected override bool IsInputKey(Keys keyData) =>
        keyData is Keys.Left or Keys.Right or Keys.Up or Keys.Down or Keys.Home or Keys.End || base.IsInputKey(keyData);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        switch (e.KeyCode)
        {
            case Keys.Left or Keys.Down: Value -= step; break;
            case Keys.Right or Keys.Up: Value += step; break;
            case Keys.Home: Value = minimum; break;
            case Keys.End: Value = maximum; break;
            default: return;
        }
        e.Handled = true;
    }

    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

    protected override AccessibleObject CreateAccessibilityInstance() => new SliderAccessibility(this);
    private sealed class SliderAccessibility(EffectSlider owner) : ControlAccessibleObject(owner)
    {
        public override string? Value { get => owner.format(owner.Value); set { } }
    }
}
