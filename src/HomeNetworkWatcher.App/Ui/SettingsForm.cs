using HomeNetworkWatcher.Core.Model;

namespace HomeNetworkWatcher.App.Ui;

internal sealed class SettingsForm : Form
{
    private readonly NumericUpDown _interval = new() { Minimum = WatcherSettings.MinScanIntervalMinutes, Maximum = 1440, Width = 70 };
    private readonly NumericUpDown _missed = new() { Minimum = 1, Maximum = 20, Width = 70 };
    private readonly CheckBox _alertNew = new() { Text = "Notify me when a new device joins", AutoSize = true };
    private readonly CheckBox _alertReturn = new() { Text = "Also notify me each time a device I haven't marked as known comes back online", AutoSize = true };
    private readonly CheckBox _names = new() { Text = "Ask devices for their names (Bonjour, UPnP, NetBIOS and the router's DNS)", AutoSize = true };
    private readonly CheckBox _startup = new() { Text = "Start when I sign in to Windows (in the tray)", AutoSize = true };
    private readonly CheckBox _minimized = new() { Text = "Start in the tray when I open it", AutoSize = true };

    public SettingsForm(WatcherSettings settings)
    {
        Text = "Settings";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = false;
        MaximizeBox = false;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(12);
        ShowInTaskbar = false;

        _interval.Value = settings.ScanIntervalMinutes;
        _missed.Value = settings.OfflineAfterMissedScans;
        _alertNew.Checked = settings.AlertOnNewDevice;
        _alertReturn.Checked = settings.AlertWhenUnknownReturns;
        _names.Checked = settings.LookUpNames;
        _startup.Checked = settings.StartWithWindows;
        _minimized.Checked = settings.StartMinimized;
        Result = settings;

        var layout = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Dock = DockStyle.Fill };
        void Row(string label, Control control)
        {
            layout.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 6, 3, 3) });
            layout.Controls.Add(control);
        }

        void Wide(Control control)
        {
            layout.Controls.Add(control);
            layout.SetColumnSpan(control, 2);
        }

        Row("Scan the network every (minutes)", _interval);
        Row("Call a device offline after this many missed scans", _missed);
        Wide(_alertNew);
        Wide(_alertReturn);
        Wide(_names);
        Wide(_startup);
        Wide(_minimized);

        var ok = new Button { Text = "Save", DialogResult = DialogResult.OK, AutoSize = true };
        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, AutoSize = true };
        var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(0, 12, 0, 0) };
        buttons.Controls.Add(cancel);
        buttons.Controls.Add(ok);
        Wide(buttons);
        Controls.Add(layout);
        AcceptButton = ok;
        CancelButton = cancel;

        FormClosing += (_, e) =>
        {
            if (DialogResult == DialogResult.OK)
            {
                Result = new WatcherSettings
                {
                    ScanIntervalMinutes = (int)_interval.Value,
                    OfflineAfterMissedScans = (int)_missed.Value,
                    AlertOnNewDevice = _alertNew.Checked,
                    AlertWhenUnknownReturns = _alertReturn.Checked,
                    LookUpNames = _names.Checked,
                    StartWithWindows = _startup.Checked,
                    StartMinimized = _minimized.Checked,
                    AlertsPausedUntil = settings.AlertsPausedUntil,
                }.Normalized();
            }
        };
    }

    public WatcherSettings Result { get; private set; }
}
