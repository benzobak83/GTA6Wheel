using static GTA6Wheel.UiLanguage;
using static GTA6Wheel.Launcher.Vice;

namespace GTA6Wheel.Launcher;

internal sealed partial class MainForm
{
    private readonly Bitmap sunset = Art("Sunset.png");
    private readonly Label connection = TextLabel("");
    private readonly Label model = new() { AutoEllipsis = true, UseMnemonic = false };
    private readonly Label pedals = new() { AutoEllipsis = true, UseMnemonic = false };

    private void BuildShell()
    {
        pluginFolder.MaximumSize = pluginState.MaximumSize = new Size(650, 0);
        pluginFolder.UseMnemonic = false;
        pluginFolder.ForeColor = cameraStatus.ForeColor = Muted;

        var drive = new Panel { AutoScroll = true, Dock = DockStyle.Fill };
        var dashboard = Dashboard();
        drive.Controls.Add(dashboard);
        drive.ClientSizeChanged += (_, _) => dashboard.Height = Math.Max(dashboard.MinimumSize.Height, drive.ClientSize.Height);
        var devicesPage = Page(Section(Localize("Руль и педали"), profile, Row(select, check, calibrate, bindings),
            TextLabel(Localize("Рули DirectInput  ·  одиночный сюжет офлайн"))));
        var cameraPage = Page(FovPanel(), LookPanel());
        var pluginPage = Page(Section(Localize("Плагин Vodka"), pluginState, pluginFolder, Row(install, remove, chooseVodka)));
        Panel[] pages = [drive, devicesPage, cameraPage, pluginPage];
        string[] titles = ["Заезд", "Руль и педали", "Камера", "Плагин Vodka"];
        var navigation = Row();
        navigation.Anchor = AnchorStyles.None;
        void SelectPage(Panel selected)
        {
            SuspendLayout();
            for (int i = 0; i < pages.Length; i++)
            {
                bool current = pages[i] == selected;
                pages[i].Visible = current;
                var item = navigation.Controls[i];
                item.BackColor = current ? Color.FromArgb(61, 37, 59) : Vice.Background;
                item.ForeColor = current ? Pink : Muted;
                item.Font = current ? activeTabFont : Font;
            }
            ResumeLayout(true);
        }

        for (int i = 0; i < pages.Length; i++)
        {
            var page = pages[i];
            var button = new Button { Text = Localize(titles[i]) };
            StyleButton(button);
            button.FlatAppearance.BorderSize = 0;
            button.Padding = new Padding(7, 0, 7, 0);
            button.Click += (_, _) => SelectPage(page);
            navigation.Controls.Add(button);
            Controls.Add(page);
        }
        fovSummary.Click += (_, _) => SelectPage(cameraPage);
        var brand = TextLabel("///  GTA6Wheel");
        brand.Font = new Font("Segoe UI", 15, FontStyle.Bold | FontStyle.Italic);
        brand.ForeColor = Pink;
        brand.Anchor = AnchorStyles.Left;
        var header = new TableLayoutPanel
        {
            ColumnCount = 3, Dock = DockStyle.Top, Height = 60, Padding = new Padding(19, 0, 19, 0)
        };
        header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        language.Anchor = AnchorStyles.Right;
        header.Controls.Add(brand);
        header.Controls.Add(navigation);
        header.Controls.Add(language);
        Controls.Add(header);
        Controls.Add(Footer());
        SelectPage(drive);
        ThemeInputs(this);
    }

    private readonly Font activeTabFont = new("Segoe UI", 10, FontStyle.Bold);

    private static Panel Page(params Control[] sections)
    {
        var page = new Panel { Dock = DockStyle.Fill, AutoScroll = true, Padding = new Padding(20, 10, 20, 10) };
        var stack = new TableLayoutPanel
        {
            Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 1
        };
        stack.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        stack.Controls.AddRange(sections);
        page.Controls.Add(stack);
        return page;
    }

    private Control Footer()
    {
        var bar = new TableLayoutPanel
        {
            ColumnCount = 2, AutoSize = true, Dock = DockStyle.Bottom, Padding = new Padding(20, 10, 20, 10),
            MinimumSize = new Size(0, 82), BackColor = Surface
        };
        bar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        bar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        forceHint.ForeColor = Peach;
        forceHint.Margin = new Padding(3, 2, 3, 2);
        var info = new TableLayoutPanel { ColumnCount = 1, AutoSize = true, Dock = DockStyle.Fill };
        info.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        info.Controls.Add(status);
        info.Controls.Add(forceHint);
        bar.Controls.Add(info);
        foreach (var b in new[] { start, stop })
        {
            b.Font = new Font("Segoe UI", 11, FontStyle.Bold);
            b.MinimumSize = new Size(190, 44);
        }
        toggleForce.Anchor = AnchorStyles.Left;
        var actions = Row(toggleForce, start, stop);
        actions.Anchor = AnchorStyles.Right;
        bar.Controls.Add(actions);
        return bar;
    }

    private Control Banner()
    {
        var panel = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty,
            BackgroundImage = sunset, BackgroundImageLayout = ImageLayout.Stretch };
        connection.Location = new Point(26, 18);
        model.SetBounds(23, 46, 460, 47);
        model.Font = new Font("Segoe UI", 21, FontStyle.Bold);
        pedals.SetBounds(26, 101, 455, 28);
        pedals.ForeColor = Muted;
        foreach (var label in new[] { connection, model, pedals })
        {
            label.BackColor = Color.Transparent;
            panel.Controls.Add(label);
        }
        panel.Resize += (_, _) => model.Width = pedals.Width = (int)(panel.Width * .46);
        return panel;
    }

    private void UpdateBanner()
    {
        connection.Text = "●  " + Localize(kit == null ? "Руль не выбран" : "Руль подключён");
        connection.ForeColor = kit == null ? Peach : Mint;
        string name = kit == null ? Localize("Руль и педали") : WheelDiscovery.Name(kit.Wheel);
        const string suffix = " Racing Wheel";
        model.Text = name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) ? name[..^suffix.Length] : name;
        pedals.Text = kit == null ? Localize("Если руль не найден, откройте «Устройства…».") :
            (kit.Pedals == null ? Localize("педали через руль") : WheelDiscovery.Name(kit.Pedals)) + "   ·   DirectInput";
    }

    private Control Dashboard()
    {
        var grid = new TableLayoutPanel
        {
            Dock = DockStyle.Top, MinimumSize = new Size(0, 535), ColumnCount = 1, RowCount = 3
        };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 145));
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 88));
        grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        grid.Controls.Add(Banner());
        var quick = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, ColumnCount = 4, Margin = new Padding(20, 14, 20, 10),
            Padding = new Padding(12, 6, 12, 6), BackColor = Surface
        };
        quick.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        quick.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        quick.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        quick.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        StyleButton(fovSummary);
        fovSummary.ForeColor = Peach;
        fovSummary.Anchor = AnchorStyles.Right;
        driveFov.Margin = new Padding(16, 0, 8, 0);
        quick.Controls.AddRange([strength, RiseRatePicker(), driveFov, fovSummary]);
        grid.Controls.Add(quick);

        var tuning = new TableLayoutPanel
        {
            ColumnCount = 2, RowCount = 2, Dock = DockStyle.Fill, Margin = new Padding(16, 3, 17, 16)
        };
        tuning.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 24));
        tuning.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 76));
        tuning.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));
        tuning.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var instruments = new TableLayoutPanel
        {
            ColumnCount = 1, RowCount = 2, Dock = DockStyle.Fill, Margin = Padding.Empty
        };
        instruments.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        instruments.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        instruments.RowStyles.Add(new RowStyle(SizeType.Absolute, 56));
        instruments.Controls.Add(wheelView);
        instruments.Controls.Add(forceMeter);
        tuning.Controls.Add(instruments, 0, 0);
        tuning.SetRowSpan(instruments, 2);

        var pages = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty };
        var reset = new Button { Text = Localize("Сброс эффектов"), Anchor = AnchorStyles.Right,
            Margin = new Padding(6, 0, 12, 0) };
        StyleButton(reset);
        Control[] panels = [RoadPanel(reset), VibrationPanel()];
        string[] labels = ["Все эффекты", "Настроить вибрации"];
        var tabs = Row();
        tabs.Margin = new Padding(9, 0, 0, 0);
        var title = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, Margin = Padding.Empty };
        title.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        title.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        title.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        void Tab(int index)
        {
            reset.Visible = index == 0;
            for (int i = 0; i < panels.Length; i++)
            {
                panels[i].Visible = i == index;
                tabs.Controls[i].ForeColor = i == index ? Vice.Background : Muted;
                tabs.Controls[i].BackColor = i == index ? Peach : Surface;
            }
        }
        for (int i = 0; i < panels.Length; i++)
        {
            int index = i;
            var button = new Button { Text = Localize(labels[i]) };
            StyleButton(button);
            button.Click += (_, _) => Tab(index);
            tabs.Controls.Add(button);
            pages.Controls.Add(panels[i]);
        }
        Tab(0);
        rpm.Anchor = AnchorStyles.Right;
        rpm.ForeColor = Mint;
        rpm.Margin = new Padding(4, 0, 12, 0);
        title.Controls.AddRange([tabs, reset, rpm]);
        tuning.Controls.Add(title, 1, 0);
        tuning.Controls.Add(pages, 1, 1);
        grid.Controls.Add(tuning);
        return grid;
    }

    private Control RiseRatePicker()
    {
        var title = TextLabel(Localize("Нарастание FFB"));
        title.Margin = new Padding(0, 0, 0, 2);
        var picker = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = title.Text,
            Width = 165, Margin = new Padding(0, 0, 0, 3), MaxDropDownItems = RoadSettings.RiseRates.Length
        };
        foreach (int rate in RoadSettings.RiseRates)
            picker.Items.Add(rate == 0 ? Localize("Без ограничения") : LocalizeFormat($"{rate}%/с"));
        picker.SelectedIndex = RoadSettings.RiseRates.IndexOf(roadSettings.RiseRate);
        picker.SelectedIndexChanged += (_, _) =>
        {
            if (picker.SelectedIndex < 0) return;
            roadSettings.RiseRate = RoadSettings.RiseRates[picker.SelectedIndex];
            ScheduleSave();
            if (feedback != null) feedback.Settings = roadSettings.Copy();
        };
        var tips = new ToolTip();
        picker.Disposed += (_, _) => tips.Dispose();
        picker.AccessibleDescription = Localize("Скорость роста основного усилия в процентах полной шкалы за секунду. Без ограничения возможны резкие рывки.");
        tips.SetToolTip(picker, picker.AccessibleDescription);
        tips.SetToolTip(title, picker.AccessibleDescription);
        var group = Row(title, picker);
        group.FlowDirection = FlowDirection.TopDown;
        group.Anchor = AnchorStyles.Left;
        group.Margin = new Padding(8, 0, 0, 0);
        return group;
    }

    private TableLayoutPanel RoadPanel(Button reset)
    {
        var panel = new TableLayoutPanel { ColumnCount = 2, RowCount = 5, Dock = DockStyle.Fill, Margin = Padding.Empty };
        for (int i = 0; i < 5; i++) panel.RowStyles.Add(new RowStyle(SizeType.Percent, 20));
        for (int i = 0; i < 2; i++) panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        void Add(int x, int y, string label, int initial, Action<int> set)
        {
            var slider = new EffectSlider(Localize(label), initial, x == 0 ? Pink : Peach);
            slider.ValueChanged += (_, _) =>
            {
                set(slider.Value);
                ScheduleSave();
                if (feedback != null) feedback.Settings = roadSettings.Copy();
            };
            panel.Controls.Add(slider, x, y);
        }
        Add(0, 0, "Возврат", roadSettings.Main, n => roadSettings.Main = n);
        Add(0, 1, "Сопротивление", roadSettings.Damping, n => roadSettings.Damping = n);
        Add(0, 2, "Слабые силы", roadSettings.Boost, n => roadSettings.Boost = n);
        Add(0, 3, "Занос", roadSettings.Slide, n => roadSettings.Slide = n);
        Add(0, 4, "Снос", roadSettings.Understeer, n => roadSettings.Understeer = n);
        Add(1, 0, "Вибрации", roadSettings.Vibration, n => roadSettings.Vibration = n);
        Add(1, 1, "Удары", roadSettings.Impact, n => roadSettings.Impact = n);
        Add(1, 2, "Двигатель", roadSettings.Engine, n => roadSettings.Engine = n);
        Add(1, 3, "Передачи", roadSettings.Shift, n => roadSettings.Shift = n);
        panel.Controls.Add(deadZone, 1, 4);
        var tips = new ToolTip();
        panel.Disposed += (_, _) => tips.Dispose();
        tips.SetToolTip(deadZone, Localize("До заезда можно выбрать 0–15%. Если ось дрожит в центре, попробуйте 1–2%."));
        tips.SetToolTip(reset, Localize("Восстановить девять эффектов. Общая сила и мёртвая зона не изменятся."));
        reset.Click += (_, _) =>
        {
            var defaults = RoadSettings.DrivingDefaults();
            int[] values = [defaults.Main, defaults.Damping, defaults.Boost, defaults.Slide, defaults.Understeer,
                defaults.Vibration, defaults.Impact, defaults.Engine, defaults.Shift];
            for (int i = 0; i < values.Length; i++)
                ((EffectSlider)panel.GetControlFromPosition(i / 5, i % 5)!).Value = values[i];
        };
        return panel;
    }
}
