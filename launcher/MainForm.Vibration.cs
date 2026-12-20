using static GTA6Wheel.UiLanguage;
using static GTA6Wheel.Launcher.Vice;

namespace GTA6Wheel.Launcher;

internal sealed partial class MainForm
{
    private Control VibrationPanel()
    {
        var panel = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 5, Margin = Padding.Empty
        };
        for (int i = 0; i < 2; i++) panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        for (int i = 0; i < 3; i++) panel.RowStyles.Add(new RowStyle(SizeType.Percent, 100f / 3));
        panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));

        var saved = TextLabel(Localize("Автосохранение"));
        saved.Anchor = AnchorStyles.Left;
        saved.Margin = new Padding(12, 0, 0, 0);
        saved.ForeColor = Muted;
        var timer = new System.Windows.Forms.Timer { Interval = 400 };
        void Save()
        {
            timer.Stop();
            try
            {
                roadSettings.Tuning.Save(Program.DataDirectory());
                saved.Text = Localize("Параметры сохранены.");
                saved.ForeColor = Mint;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                saved.Text = Localize("Не удалось сохранить вибрации");
                saved.ForeColor = Peach;
            }
        }
        timer.Tick += (_, _) => Save();
        FormClosed += (_, _) => { if (timer.Enabled) Save(); };
        panel.Disposed += (_, _) => timer.Dispose();

        static string Strength(int n) => $"{n / 10.0:F1}%";
        static string Frequency(int n) => LocalizeFormat($"{n} Гц");
        static string Threshold(int n) => $"{n / 1000.0:F3} g";
        EffectSlider Add(int x, int y, string name, int value, int min, int max, Func<int, string> format)
        {
            var slider = new EffectSlider(Localize(name), value, x == 0 ? Pink : Peach, min, max, 1, format);
            panel.Controls.Add(slider, x, y);
            return slider;
        }

        var current = roadSettings.Tuning;
        var idle = Add(0, 0, "Сила на холостых", current.Idle, 0, VibrationProfile.MaxAmplitude, Strength);
        var idleHz = Add(1, 0, "Частота на холостых", current.IdleHz, VibrationProfile.MinHz, VibrationProfile.MaxHz, Frequency);
        var peak = Add(0, 1, "Сила при 7000 об/мин", current.Peak, 0, VibrationProfile.MaxAmplitude, Strength);
        var peakHz = Add(1, 1, "Частота при 7000 об/мин", current.PeakHz, VibrationProfile.MinHz, VibrationProfile.MaxHz, Frequency);
        var bump = Add(0, 2, "Сила неровностей", current.Bump, 0, VibrationProfile.MaxAmplitude, Strength);
        var threshold = Add(1, 2, "Порог неровностей", current.Threshold,
            VibrationProfile.MinThreshold, VibrationProfile.MaxThreshold, Threshold);

        void Apply()
        {
            roadSettings.Tuning = new(idle.Value, peak.Value, idleHz.Value, peakHz.Value, threshold.Value, bump.Value);
            if (feedback != null) feedback.Settings = roadSettings.Copy();
            saved.Text = Localize("Сохранение…");
            saved.ForeColor = Muted;
            timer.Stop();
            timer.Start();
        }
        bool resetting = false;
        foreach (var slider in panel.Controls.OfType<EffectSlider>())
            slider.ValueChanged += (_, _) => { if (!resetting) Apply(); };

        var help = TextLabel(Localize("Сила указана в процентах от общей силы FFB. Снизьте порог, чтобы чувствовать мелкие неровности."));
        help.ForeColor = Muted;
        help.Margin = new Padding(12, 6, 12, 6);
        panel.SizeChanged += (_, _) => help.MaximumSize = new Size(Math.Max(1, panel.ClientSize.Width - help.Margin.Horizontal), 0);
        panel.Controls.Add(help, 0, 3);
        panel.SetColumnSpan(help, 2);
        var reset = new Button { Text = Localize("По умолчанию"), Anchor = AnchorStyles.Right, Margin = new Padding(0, 0, 12, 0) };
        StyleButton(reset);
        reset.Click += (_, _) =>
        {
            var defaults = new VibrationProfile();
            resetting = true;
            idle.Value = defaults.Idle;
            peak.Value = defaults.Peak;
            idleHz.Value = defaults.IdleHz;
            peakHz.Value = defaults.PeakHz;
            bump.Value = defaults.Bump;
            threshold.Value = defaults.Threshold;
            resetting = false;
            Apply();
        };
        panel.Controls.Add(saved, 0, 4);
        panel.Controls.Add(reset, 1, 4);
        return panel;
    }
}
