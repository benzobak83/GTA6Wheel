using Vortice.DirectInput;

namespace GTA6Wheel.Launcher;

internal sealed class DeviceForm : Form
{
    private sealed record Option(Guid? Id, string Title)
    {
        public override string ToString() => Title;
    }

    private readonly ComboBox wheel = Selector(T("Wheel", "Руль"));
    private readonly ComboBox pedals = Selector(T("Pedals", "Педали"));
    private readonly Label summary = new() { AutoSize = true, MaximumSize = new Size(495, 0) };
    private readonly Button save = new() { Text = T("Save", "Сохранить"), AutoSize = true };
    private DeviceInstance[] devices;
    internal DeviceChoice Choice => new((wheel.SelectedItem as Option)?.Id, (pedals.SelectedItem as Option)?.Id);

    private static ComboBox Selector(string label) => new()
    {
        AccessibleName = label, DropDownStyle = ComboBoxStyle.DropDownList, Width = 490, DropDownWidth = 640
    };

    internal DeviceForm(DeviceInstance[] devices, DeviceChoice choice)
    {
        this.devices = devices;
        Text = T("Wheel and pedals", "Руль и педали");
        Font = new Font("Segoe UI", 10);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MaximizeBox = MinimizeBox = false;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        var panel = new TableLayoutPanel { ColumnCount = 1, AutoSize = true, Padding = new Padding(16) };
        var refresh = new Button { Text = T("Refresh list", "Обновить список"), AutoSize = true };
        var cancel = new Button { Text = T("Cancel", "Отмена"), AutoSize = true, DialogResult = DialogResult.Cancel };
        var actions = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
        actions.Controls.AddRange([refresh, save, cancel]);
        panel.Controls.Add(new Label { Text = T("Wheel", "Руль"), AutoSize = true });
        panel.Controls.Add(wheel);
        panel.Controls.Add(new Label { Text = T("Pedals", "Педали"), AutoSize = true });
        panel.Controls.Add(pedals);
        panel.Controls.Add(summary);
        panel.Controls.Add(actions);
        Controls.Add(panel);
        CancelButton = cancel;
        AcceptButton = save;
        save.DialogResult = DialogResult.OK;
        Fill(choice);
        wheel.SelectedIndexChanged += (_, _) => Preview();
        pedals.SelectedIndexChanged += (_, _) => Preview();
        refresh.Click += async (_, _) =>
        {
            panel.Enabled = false;
            try
            {
                var found = await Task.Run(WheelDiscovery.Scan);
                if (IsDisposed) return;
                devices = found;
                Fill(Choice);
            }
            catch (Exception ex) when (MainForm.IsDeviceError(ex))
            {
                if (!IsDisposed) { summary.Text = MainForm.ErrorMessage(ex); save.Enabled = false; }
            }
            finally { if (!IsDisposed) panel.Enabled = true; }
        };
    }

    private void Fill(DeviceChoice choice)
    {
        void Populate(ComboBox box, Guid? selected, bool usb)
        {
            box.Items.Clear();
            box.Items.Add(new Option(null, T("Auto-detect", "Автоопределение")));
            if (usb) box.Items.Add(new Option(Guid.Empty, T("Through wheel", "Через руль")));
            foreach (var device in devices)
            {
                var name = WheelDiscovery.Name(device);
                if (devices.Count(d => WheelDiscovery.Name(d) == name) > 1)
                    name += " · " + device.InstanceGuid.ToString("N")[..8];
                box.Items.Add(new Option(device.InstanceGuid, name));
            }
            var item = box.Items.Cast<Option>().FirstOrDefault(o => o.Id == selected);
            if (item == null) box.Items.Add(item = new Option(selected, T("Saved device disconnected", "Сохранённое устройство отключено")));
            box.SelectedItem = item;
        }
        Populate(wheel, choice.Wheel, false);
        Populate(pedals, choice.Pedals, true);
        Preview();
    }

    private void Preview()
    {
        try
        {
            summary.Text = Choice.Resolve(devices).Summary;
            save.Enabled = true;
        }
        catch (InvalidOperationException ex)
        {
            summary.Text = ex.Message;
            save.Enabled = false;
        }
    }
}
