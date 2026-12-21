using static GTA6Wheel.UiLanguage;

namespace GTA6Wheel.Launcher;

// Physical sign, before conversion to a device-specific ConstantForce polarity.
internal sealed class ForceMeter : Control
{
    private int value, limit;

    internal ForceMeter()
    {
        DoubleBuffered = ResizeRedraw = true;
        Dock = DockStyle.Fill;
        Margin = new Padding(6, 4, 6, 2);
        BackColor = Vice.Surface;
        AccessibleName = Localize("Команда FFB");
        AccessibleRole = AccessibleRole.Graphic;
    }

    internal void ShowCommand(int command, int ceiling)
    {
        if (command == value && ceiling == limit) return;
        value = command;
        limit = ceiling;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        int inset = LogicalToDeviceUnits(10), center = Width / 2, span = center - inset;
        if (span <= 0) return;
        int y = Height - LogicalToDeviceUnits(12);
        int Offset(int di) => (int)Math.Round(span * (double)di / ForceFeedback.Ceiling);
        var label = new Rectangle(inset, 0, span * 2, y - LogicalToDeviceUnits(8));
        string caption = TextRenderer.MeasureText(AccessibleName + "  −100,0%", Font).Width <= label.Width
            ? AccessibleName! : "FFB";
        TextRenderer.DrawText(e.Graphics, caption, Font, label, Vice.Ink, TextFormatFlags.VerticalCenter);
        TextRenderer.DrawText(e.Graphics, $"{value / 100.0:+0.0;-0.0;0}%", Font, label, Vice.Mint,
            TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
        using var track = new Pen(Vice.Line, LogicalToDeviceUnits(6));
        using var fill = new Pen(Vice.Mint, track.Width);
        using var tick = new Pen(Vice.Peach, 2);
        e.Graphics.DrawLine(track, inset, y, center + span, y);
        e.Graphics.DrawLine(fill, center, y, center + Offset(value), y);
        int edge = Offset(limit);
        e.Graphics.DrawLine(tick, center - edge, y - 8, center - edge, y + 8);
        e.Graphics.DrawLine(tick, center + edge, y - 8, center + edge, y + 8);
        e.Graphics.DrawLine(Pens.White, center, y - 8, center, y + 8);
    }
}
