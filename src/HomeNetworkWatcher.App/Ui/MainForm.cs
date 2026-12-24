using System.Net;
using System.Net.NetworkInformation;
using HomeNetworkWatcher.App.Windows;
using HomeNetworkWatcher.Core.Bandwidth;
using HomeNetworkWatcher.Core.Discovery;
using HomeNetworkWatcher.Core.Inventory;
using HomeNetworkWatcher.Core.Model;
using HomeNetworkWatcher.Core.Net;

namespace HomeNetworkWatcher.App.Ui;

internal sealed class MainForm : Form
{
    private const string TimeFormat = "yyyy-MM-dd HH:mm";

    private readonly AppServices _services;
    private readonly NetworkWatcher _watcher;
    private readonly NotifyIcon _tray = new() { Text = "Home Network Watcher" };
    private readonly ToolStripMenuItem _pauseItem = new("Pause notifications for 1 hour");
    private readonly System.Windows.Forms.Timer _scanTimer = new();
    private readonly System.Windows.Forms.Timer _uiTimer = new() { Interval = 1000 };
    private readonly System.Windows.Forms.Timer _networkChangedTimer = new() { Interval = 10_000 };
    private readonly System.Threading.Timer _bandwidthTimer;
    private readonly EventWaitHandle _showEvent;
    private readonly RegisteredWaitHandle _showWait;
    private readonly CancellationTokenSource _closing = new();

    private readonly TabControl _tabs = new() { Dock = DockStyle.Fill };
    private readonly ComboBox _networkPicker = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 280 };
    private readonly Button _scanButton = new() { Text = "Scan now", AutoSize = true };
    private readonly CheckBox _showOffline = new() { Text = "Show offline devices", AutoSize = true, Checked = true };
    private readonly CheckBox _onlyUnknown = new() { Text = "Only devices not marked as known", AutoSize = true };
    private readonly ListView _devices = NewList();
    private readonly Label _detailTitle = new() { AutoSize = true, Font = new Font(SystemFonts.MessageBoxFont!.FontFamily, 12f, FontStyle.Bold), MaximumSize = new Size(340, 0) };
    private readonly TextBox _nameBox = new() { Width = 220 };
    private readonly CheckBox _knownBox = new() { Text = "I know this device", AutoSize = true };
    private readonly Label _detailInfo = new() { AutoSize = true, MaximumSize = new Size(340, 0) };
    private readonly TextBox _notesBox = new() { Multiline = true, Height = 70, Width = 330, ScrollBars = ScrollBars.Vertical };
    private readonly Button _forgetButton = new() { Text = "Forget this device", AutoSize = true };
    private readonly Panel _detailPanel = new() { Dock = DockStyle.Fill, AutoScroll = true, Padding = new Padding(10), Visible = false };

    private readonly Label _appsBanner = new() { AutoSize = true, MaximumSize = new Size(900, 0), Padding = new Padding(0, 4, 0, 4) };
    private readonly Button _adminButton = new() { Text = "Restart as administrator", AutoSize = true };
    private readonly Label _appsTotals = new() { AutoSize = true, Font = new Font(SystemFonts.MessageBoxFont!.FontFamily, 11f), Padding = new Padding(0, 4, 0, 4) };
    private readonly ListView _apps = NewList();
    private readonly TrafficChart _trafficChart = new() { Dock = DockStyle.Bottom, Height = 220 };

    private readonly PresenceChart _presenceChart = new() { Dock = DockStyle.Top, Height = 220 };
    private readonly ComboBox _historySpan = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 140 };
    private readonly ListView _events = NewList();

    private readonly ToolStripStatusLabel _status = new() { Spring = true, TextAlign = ContentAlignment.MiddleLeft };
    private readonly ToolStripProgressBar _progress = new() { Visible = false, Width = 160 };

    private string? _networkId;
    private string? _selectedMac;
    private string? _alertMac;
    private int _sortColumn = -1;
    private bool _sortDescending;
    private bool _exiting;
    private bool _startHidden;
    private bool _toldAboutTray;
    private bool _refreshingDetails;
    private DateTimeOffset? _nextScan;

    public MainForm(AppServices services, bool startMinimized)
    {
        _services = services;
        _watcher = services.Watcher;
        _startHidden = startMinimized;

        Text = "Home Network Watcher";
        Size = new Size(1180, 720);
        MinimumSize = new Size(820, 480);
        StartPosition = FormStartPosition.CenterScreen;
        using (var stream = typeof(MainForm).Assembly.GetManifestResourceStream("app.ico"))
        {
            if (stream is not null)
            {
                Icon = new Icon(stream);
            }
        }

        BuildDevicesTab();
        BuildAppsTab();
        BuildHistoryTab();
        var statusStrip = new StatusStrip();
        statusStrip.Items.Add(_status);
        statusStrip.Items.Add(_progress);
        Controls.Add(_tabs);
        Controls.Add(statusStrip);
        BuildTray();

        _scanTimer.Interval = _watcher.Settings.ScanIntervalMinutes * 60_000;
        _scanTimer.Tick += async (_, _) => await ScanAsync(userAsked: false);
        _uiTimer.Tick += (_, _) => OnUiTick();
        _networkChangedTimer.Tick += async (_, _) =>
        {
            _networkChangedTimer.Stop();
            await ScanAsync(userAsked: false);
        };
        NetworkChange.NetworkAddressChanged += OnNetworkAddressChanged;
        _bandwidthTimer = new System.Threading.Timer(_ => SafeBandwidthTick(), null, 1000, 1000);

        _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, Program.ShowEventName);
        _showWait = ThreadPool.RegisterWaitForSingleObject(_showEvent, (_, _) => BeginInvokeSafe(ShowFromTray), null, -1, false);

        _networkId = _watcher.CurrentNetwork?.Id;
        RefreshNetworks();
        RefreshDevices();
        RefreshHistory();
    }

    protected override void SetVisibleCore(bool value)
    {
        if (_startHidden)
        {
            _startHidden = false;
            if (!IsHandleCreated)
            {
                CreateHandle();
            }

            base.SetVisibleCore(false);
            OnStarted();
            return;
        }

        base.SetVisibleCore(value);
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        OnStarted();
    }

    private bool _started;

    private void OnStarted()
    {
        if (_started)
        {
            return;
        }

        _started = true;
        _uiTimer.Start();
        _scanTimer.Start();
        _nextScan = DateTimeOffset.Now.AddSeconds(2);
        BeginInvoke(async () =>
        {
            await Task.Delay(2000);
            await ScanAsync(userAsked: false);
        });
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!_exiting && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            Hide();
            if (!_toldAboutTray)
            {
                _toldAboutTray = true;
                _alertMac = null;
                _tray.ShowBalloonTip(4000, "Still watching", "Home Network Watcher keeps running in the tray. Right-click its icon to exit.", ToolTipIcon.Info);
            }

            return;
        }

        base.OnFormClosing(e);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _closing.Cancel();
        NetworkChange.NetworkAddressChanged -= OnNetworkAddressChanged;
        _bandwidthTimer.Dispose();
        _showWait.Unregister(null);
        _showEvent.Dispose();
        _tray.Visible = false;
        _tray.Dispose();
        base.OnFormClosed(e);
    }

    // ---------- Devices tab ----------

    private void BuildDevicesTab()
    {
        var page = new TabPage("Devices");
        var top = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(6), WrapContents = true };
        var renameNetwork = new LinkLabel { Text = "Rename network", AutoSize = true, Margin = new Padding(3, 8, 12, 3) };
        top.Controls.Add(new Label { Text = "Network:", AutoSize = true, Margin = new Padding(3, 8, 3, 3) });
        top.Controls.Add(_networkPicker);
        top.Controls.Add(renameNetwork);
        top.Controls.Add(_scanButton);
        _showOffline.Margin = new Padding(16, 7, 3, 3);
        _onlyUnknown.Margin = new Padding(8, 7, 3, 3);
        top.Controls.Add(_showOffline);
        top.Controls.Add(_onlyUnknown);

        _devices.Columns.Add("Name", 220);
        _devices.Columns.Add("Type", 110);
        _devices.Columns.Add("IP address", 110);
        _devices.Columns.Add("Maker", 170);
        _devices.Columns.Add("Status", 150);
        _devices.Columns.Add("First seen", 120);
        _devices.Columns.Add("Hardware address", 130);
        _devices.ColumnClick += (_, e) =>
        {
            _sortDescending = _sortColumn == e.Column && !_sortDescending;
            _sortColumn = e.Column;
            RefreshDevices();
        };
        _devices.SelectedIndexChanged += (_, _) =>
        {
            if (_devices.SelectedItems.Count == 1)
            {
                _selectedMac = (string)_devices.SelectedItems[0].Tag!;
            }

            RefreshDetails();
        };

        var details = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false, Dock = DockStyle.Top };
        var saveName = new Button { Text = "Save name", AutoSize = true };
        var nameRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
        nameRow.Controls.Add(_nameBox);
        nameRow.Controls.Add(saveName);
        var saveNotes = new Button { Text = "Save notes", AutoSize = true };
        details.Controls.Add(_detailTitle);
        details.Controls.Add(new Label { Text = "Your name for it", AutoSize = true, Margin = new Padding(3, 10, 3, 0) });
        details.Controls.Add(nameRow);
        details.Controls.Add(_knownBox);
        details.Controls.Add(_detailInfo);
        details.Controls.Add(new Label { Text = "Notes", AutoSize = true, Margin = new Padding(3, 10, 3, 0) });
        details.Controls.Add(_notesBox);
        details.Controls.Add(saveNotes);
        details.Controls.Add(_forgetButton);
        _forgetButton.Margin = new Padding(3, 16, 3, 3);
        _detailPanel.Controls.Add(details);

        var split = new SplitContainer { Dock = DockStyle.Fill, FixedPanel = FixedPanel.Panel2 };
        split.Panel1.Controls.Add(_devices);
        split.Panel2.Controls.Add(_detailPanel);
        page.Controls.Add(split);
        page.Controls.Add(top);
        _tabs.TabPages.Add(page);
        page.Layout += (_, _) =>
        {
            if (split.Width > 700 && split.SplitterDistance != split.Width - 380)
            {
                split.SplitterDistance = split.Width - 380;
            }
        };

        _scanButton.Click += async (_, _) => await ScanAsync(userAsked: true);
        _showOffline.CheckedChanged += (_, _) => RefreshDevices();
        _onlyUnknown.CheckedChanged += (_, _) => RefreshDevices();
        _networkPicker.SelectedIndexChanged += (_, _) =>
        {
            if (_networkPicker.SelectedItem is NetworkChoice choice && choice.Id != _networkId)
            {
                _networkId = choice.Id;
                _selectedMac = null;
                RefreshDevices();
                RefreshHistory();
            }
        };
        renameNetwork.LinkClicked += (_, _) =>
        {
            if (_networkId is null)
            {
                return;
            }

            var current = _watcher.Read(i => i.Find(_networkId)?.Name) ?? "";
            if (Prompt.Ask(this, "Rename network", "Name for this network, e.g. Home Wi-Fi:", current) is { Length: > 0 } name)
            {
                _watcher.EditNetwork(_networkId, n => n.Name = name);
                RefreshNetworks();
            }
        };
        saveName.Click += (_, _) => EditSelected(d => d.CustomName = string.IsNullOrWhiteSpace(_nameBox.Text) ? null : _nameBox.Text.Trim());
        _nameBox.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                saveName.PerformClick();
            }
        };
        _knownBox.CheckedChanged += (_, _) =>
        {
            if (!_refreshingDetails)
            {
                EditSelected(d => d.IsKnown = _knownBox.Checked);
            }
        };
        saveNotes.Click += (_, _) => EditSelected(d => d.Notes = string.IsNullOrWhiteSpace(_notesBox.Text) ? null : _notesBox.Text.Trim());
        _forgetButton.Click += (_, _) =>
        {
            if (_networkId is null || _selectedMac is null)
            {
                return;
            }

            if (MessageBox.Show(this, "Remove this device from the list? If it's still on the network, the next scan finds it again as a new device.", "Forget device", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) == DialogResult.OK)
            {
                _watcher.Forget(_networkId, _selectedMac);
                _selectedMac = null;
                RefreshDevices();
            }
        };

        var menu = new ContextMenuStrip();
        menu.Items.Add("Mark as known", null, (_, _) => EditSelected(d => d.IsKnown = true));
        menu.Items.Add("Mark as not known", null, (_, _) => EditSelected(d => d.IsKnown = false));
        menu.Items.Add("Rename…", null, (_, _) => _nameBox.Focus());
        menu.Items.Add("Copy IP address", null, (_, _) => CopySelected(d => d.IpAddress));
        menu.Items.Add("Copy hardware address", null, (_, _) => CopySelected(d => d.Mac));
        _devices.ContextMenuStrip = menu;
    }

    private void EditSelected(Action<Device> change)
    {
        if (_networkId is null || _selectedMac is null)
        {
            return;
        }

        _watcher.Edit(_networkId, _selectedMac, change);
        RefreshDevices();
    }

    private void CopySelected(Func<Device, string?> pick)
    {
        if (_networkId is not null && _selectedMac is not null
            && _watcher.Read(i => i.Find(_networkId)?.Find(_selectedMac) is { } d ? pick(d) : null) is { Length: > 0 } text)
        {
            Clipboard.SetText(text);
        }
    }

    private sealed record NetworkChoice(string Id, string Label)
    {
        public override string ToString() => Label;
    }

    private void RefreshNetworks()
    {
        var choices = _watcher.Read(i => i.Networks
            .OrderByDescending(n => n.LastScan)
            .Select(n => new NetworkChoice(n.Id, $"{n.Name} ({n.Devices.Count} devices)"))
            .ToList());
        _networkPicker.BeginUpdate();
        _networkPicker.Items.Clear();
        foreach (var choice in choices)
        {
            _networkPicker.Items.Add(choice);
        }

        _networkPicker.SelectedItem = choices.FirstOrDefault(c => c.Id == _networkId);
        _networkPicker.EndUpdate();
    }

    private sealed record DeviceRow(Device Copy, string Kind, string Status, long SortIp);

    private void RefreshDevices()
    {
        var rows = _networkId is null
            ? []
            : _watcher.Read(i => (i.Find(_networkId)?.Devices ?? []).Select(d => ToRow(Clone(d))).ToList());

        IEnumerable<DeviceRow> shown = rows;
        if (!_showOffline.Checked)
        {
            shown = shown.Where(r => r.Copy.IsOnline);
        }

        if (_onlyUnknown.Checked)
        {
            shown = shown.Where(r => !r.Copy.IsKnown);
        }

        shown = _sortColumn switch
        {
            0 => Order(shown, r => r.Copy.DisplayName),
            1 => Order(shown, r => r.Kind),
            2 => Order(shown, r => r.SortIp),
            3 => Order(shown, r => r.Copy.Vendor ?? "~"),
            4 => Order(shown, r => r.Copy.IsOnline ? DateTimeOffset.MaxValue : r.Copy.LastSeen),
            5 => Order(shown, r => r.Copy.FirstSeen),
            6 => Order(shown, r => r.Copy.Mac),
            _ => shown.OrderByDescending(r => r.Copy.IsOnline).ThenBy(r => r.SortIp),
        };

        var top = _devices.TopItem?.Index ?? 0;
        _devices.BeginUpdate();
        _devices.Items.Clear();
        var bold = new Font(_devices.Font, FontStyle.Bold);
        foreach (var row in shown)
        {
            var d = row.Copy;
            var item = new ListViewItem(d.DisplayName) { Tag = d.Mac };
            item.SubItems.Add(row.Kind);
            item.SubItems.Add(d.IpAddress ?? "");
            item.SubItems.Add(d.Vendor ?? (d.IsRandomizedMac ? "Private address" : ""));
            item.SubItems.Add(row.Status);
            item.SubItems.Add(d.FirstSeen.ToLocalTime().ToString(TimeFormat));
            item.SubItems.Add(d.Mac.ToUpperInvariant());
            if (!d.IsOnline)
            {
                item.ForeColor = SystemColors.GrayText;
            }

            if (!d.IsKnown)
            {
                item.Font = bold;
                item.BackColor = Color.FromArgb(255, 246, 228);
                item.ToolTipText = "Not marked as known yet";
            }

            item.Selected = d.Mac == _selectedMac;
            _devices.Items.Add(item);
        }

        if (_devices.Items.Count > 0)
        {
            _devices.TopItem = _devices.Items[Math.Min(top, _devices.Items.Count - 1)];
        }

        _devices.EndUpdate();
        RefreshDetails();
        UpdateStatusText();
    }

    private IEnumerable<DeviceRow> Order<T>(IEnumerable<DeviceRow> rows, Func<DeviceRow, T> key) =>
        _sortDescending ? rows.OrderByDescending(key) : rows.OrderBy(key);

    private static DeviceRow ToRow(Device d)
    {
        var kind = DeviceClassifier.Describe(d.Kind);
        var status = d.IsOnline ? "Online" : $"Last seen {d.LastSeen.ToLocalTime().ToString(TimeFormat)}";
        var ip = d.IpAddress is not null && IPAddress.TryParse(d.IpAddress, out var a) ? Ipv4Subnet.ToUInt(a) : long.MaxValue;
        return new DeviceRow(d, kind, status, ip);
    }

    private static Device Clone(Device d) => new()
    {
        Mac = d.Mac,
        IpAddress = d.IpAddress,
        CustomName = d.CustomName,
        IsKnown = d.IsKnown,
        Notes = d.Notes,
        Vendor = d.Vendor,
        IsRandomizedMac = d.IsRandomizedMac,
        IsThisPc = d.IsThisPc,
        IsGateway = d.IsGateway,
        DiscoveredNames = new Dictionary<NameSource, string>(d.DiscoveredNames),
        Model = d.Model,
        Kind = d.Kind,
        FirstSeen = d.FirstSeen,
        LastSeen = d.LastSeen,
        IsOnline = d.IsOnline,
        MissedScans = d.MissedScans,
    };

    private void RefreshDetails()
    {
        var device = _networkId is null || _selectedMac is null
            ? null
            : _watcher.Read(i => i.Find(_networkId)?.Find(_selectedMac) is { } d ? Clone(d) : null);
        _detailPanel.Visible = device is not null;
        if (device is null)
        {
            return;
        }

        _refreshingDetails = true;
        _detailTitle.Text = device.DisplayName;
        if (!_nameBox.Focused)
        {
            _nameBox.Text = device.CustomName ?? "";
        }

        _knownBox.Checked = device.IsKnown;
        if (!_notesBox.Focused)
        {
            _notesBox.Text = device.Notes ?? "";
        }

        var lines = new List<string>();
        if (DeviceClassifier.Describe(device.Kind) is { Length: > 0 } kind)
        {
            lines.Add($"Type (best guess): {kind}");
        }

        lines.Add($"IP address: {device.IpAddress ?? "unknown"}");
        lines.Add($"Hardware address: {device.Mac.ToUpperInvariant()}");
        if (device.IsRandomizedMac)
        {
            lines.Add("This is a private (randomized) address, which phones, tablets and laptops use for Wi-Fi privacy, so the maker can't be looked up.");
        }
        else
        {
            lines.Add($"Maker: {device.Vendor ?? "not in the vendor list"}");
        }

        if (device.Model is not null)
        {
            lines.Add($"Model: {device.Model}");
        }

        foreach (var (source, name) in device.DiscoveredNames.OrderBy(p => p.Key))
        {
            lines.Add($"Name from {SourceLabel(source)}: {name}");
        }

        lines.Add($"First seen: {device.FirstSeen.ToLocalTime().ToString(TimeFormat)}");
        lines.Add(device.IsOnline ? "Online now" : $"Offline, last seen {device.LastSeen.ToLocalTime().ToString(TimeFormat)}");
        if (device.IsThisPc)
        {
            lines.Add("This is the PC the watcher runs on.");
        }

        if (device.IsGateway)
        {
            lines.Add("This is your router (the network's gateway).");
        }

        _detailInfo.Text = string.Join(Environment.NewLine, lines);
        _forgetButton.Enabled = !device.IsThisPc;
        _refreshingDetails = false;
    }

    private static string SourceLabel(NameSource source) => source switch
    {
        NameSource.Upnp => "UPnP",
        NameSource.Mdns => "Bonjour",
        NameSource.NetBios => "Windows sharing",
        NameSource.Dns => "router's DNS",
        _ => source.ToString(),
    };

    // ---------- Scanning ----------

    private async Task ScanAsync(bool userAsked)
    {
        if (_watcher.IsScanning)
        {
            return;
        }

        _scanButton.Enabled = false;
        _progress.Value = 0;
        _progress.Visible = true;
        _status.Text = "Scanning your network…";
        var progress = new Progress<ScanProgress>(p =>
        {
            _progress.Maximum = Math.Max(1, p.Total);
            _progress.Value = Math.Min(p.Done, _progress.Maximum);
        });

        try
        {
            var report = await Task.Run(() => _watcher.ScanAsync(progress, _closing.Token));
            if (report is null)
            {
                return;
            }

            if (report.Outcome is { } outcome)
            {
                if (_networkId != outcome.Network.Id)
                {
                    _networkId = outcome.Network.Id;
                    _selectedMac = null;
                }

                foreach (var alert in report.Alerts.Take(4))
                {
                    _alertMac = alert.Mac;
                    _tray.ShowBalloonTip(8000, alert.Title, alert.Text, ToolTipIcon.Info);
                }
            }
            else if (userAsked)
            {
                MessageBox.Show(this, report.Scan.Note ?? "The scan found nothing.", "Scan", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }

            _lastNote = report.Scan.Note;
            RefreshNetworks();
            RefreshDevices();
            RefreshHistory();
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Net.Sockets.SocketException or InvalidOperationException)
        {
            _lastNote = $"The last scan failed: {ex.Message}";
        }
        finally
        {
            _scanButton.Enabled = true;
            _progress.Visible = false;
            _scanTimer.Stop();
            _scanTimer.Start();
            _nextScan = DateTimeOffset.Now.AddMilliseconds(_scanTimer.Interval);
            UpdateStatusText();
        }
    }

    private string? _lastNote;

    private void UpdateStatusText()
    {
        if (_watcher.IsScanning)
        {
            return;
        }

        var summary = _networkId is null
            ? null
            : _watcher.Read(i => i.Find(_networkId) is { } n
                ? (n.LastScan, Online: n.Devices.Count(d => d.IsOnline), Unknown: n.Devices.Count(d => d.IsOnline && !d.IsKnown))
                : default((DateTimeOffset? LastScan, int Online, int Unknown)?));
        var parts = new List<string>();
        if (summary is { } s)
        {
            parts.Add(s.LastScan is { } at ? $"Last scan {at.ToLocalTime():HH:mm}" : "Not scanned yet");
            parts.Add($"{s.Online} online");
            if (s.Unknown > 0)
            {
                parts.Add($"{s.Unknown} not marked as known");
            }
        }

        if (_nextScan is { } next)
        {
            parts.Add($"next scan {next.ToLocalTime():HH:mm}");
        }

        if (_watcher.Settings.AlertsPausedUntil is { } paused && paused > DateTimeOffset.Now)
        {
            parts.Add($"notifications paused until {paused.ToLocalTime():HH:mm}");
        }

        if (_lastNote is not null)
        {
            parts.Add(_lastNote);
        }

        _status.Text = string.Join(" · ", parts);
    }

    private void OnNetworkAddressChanged(object? sender, EventArgs e) =>
        BeginInvokeSafe(() =>
        {
            _networkChangedTimer.Stop();
            _networkChangedTimer.Start();
        });

    // ---------- Apps tab ----------

    private void BuildAppsTab()
    {
        var page = new TabPage("Apps");
        var top = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, FlowDirection = FlowDirection.TopDown, Padding = new Padding(6), WrapContents = false };
        top.Controls.Add(_appsTotals);
        var banner = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
        banner.Controls.Add(_appsBanner);
        banner.Controls.Add(_adminButton);
        top.Controls.Add(banner);

        _apps.Columns.Add("App", 260);
        _apps.Columns.Add("Download now", 110, HorizontalAlignment.Right);
        _apps.Columns.Add("Upload now", 110, HorizontalAlignment.Right);
        _apps.Columns.Add("Downloaded today", 130, HorizontalAlignment.Right);
        _apps.Columns.Add("Uploaded today", 120, HorizontalAlignment.Right);
        _apps.Columns.Add("Connections", 90, HorizontalAlignment.Right);
        _apps.Columns.Add("Program", 300);

        page.Controls.Add(_apps);
        page.Controls.Add(_trafficChart);
        page.Controls.Add(top);
        _tabs.TabPages.Add(page);

        _adminButton.Click += (_, _) =>
        {
            if (WindowsSystem.RestartAsAdministrator())
            {
                ExitApp();
            }
        };
    }

    private void SafeBandwidthTick()
    {
        try
        {
            _services.Bandwidth.Tick();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // Try again next second.
        }
    }

    private void OnUiTick()
    {
        if (!Visible || WindowState == FormWindowState.Minimized)
        {
            return;
        }

        if (_tabs.SelectedIndex == 1)
        {
            RefreshApps();
        }

        UpdateStatusText();
    }

    private void RefreshApps()
    {
        var snapshot = _services.Bandwidth.Snapshot();
        _appsTotals.Text = $"Whole PC now:  ↓ {Units.Speed(snapshot.TotalDownloadPerSecond)}   ↑ {Units.Speed(snapshot.TotalUploadPerSecond)}";
        var perApp = snapshot.Mode == TrafficMode.PerApp;
        _appsBanner.Text = perApp
            ? "Per-app numbers come from Windows' own network counters. \"Today\" starts at midnight, or when the app started if that was later."
            : snapshot.Problem ?? "Per-app numbers aren't available.";
        _adminButton.Visible = !perApp && !_services.IsAdministrator;
        _apps.Columns[1].Width = perApp ? 110 : 0;
        _apps.Columns[2].Width = perApp ? 110 : 0;
        _apps.Columns[3].Width = perApp ? 130 : 0;
        _apps.Columns[4].Width = perApp ? 120 : 0;

        var selected = _apps.SelectedItems.Count == 1 ? _apps.SelectedItems[0].Tag as string : null;
        var top = _apps.TopItem?.Index ?? 0;
        _apps.BeginUpdate();
        _apps.Items.Clear();
        foreach (var app in snapshot.Apps.Take(300))
        {
            var item = new ListViewItem(app.Name) { Tag = app.Key };
            item.SubItems.Add(perApp ? Units.Speed(app.DownloadPerSecond) : "");
            item.SubItems.Add(perApp ? Units.Speed(app.UploadPerSecond) : "");
            item.SubItems.Add(perApp ? Units.Bytes(app.TodayDownloaded) : "");
            item.SubItems.Add(perApp ? Units.Bytes(app.TodayUploaded) : "");
            item.SubItems.Add(app.Connections.ToString());
            item.SubItems.Add(app.Path ?? "");
            item.Selected = app.Key == selected;
            if (app.DownloadPerSecond + app.UploadPerSecond <= 0 && perApp)
            {
                item.ForeColor = SystemColors.GrayText;
            }

            _apps.Items.Add(item);
        }

        if (_apps.Items.Count > 0)
        {
            _apps.TopItem = _apps.Items[Math.Min(top, _apps.Items.Count - 1)];
        }

        _apps.EndUpdate();
        _trafficChart.SetData(snapshot.LastHour);
    }

    // ---------- History tab ----------

    private void BuildHistoryTab()
    {
        var page = new TabPage("History");
        var top = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(6) };
        top.Controls.Add(new Label { Text = "Show:", AutoSize = true, Margin = new Padding(3, 7, 3, 3) });
        _historySpan.Items.AddRange(["Last 24 hours", "Last 7 days", "Last 14 days"]);
        _historySpan.SelectedIndex = 0;
        _historySpan.SelectedIndexChanged += (_, _) => RefreshHistory();
        top.Controls.Add(_historySpan);

        _events.Columns.Add("When", 140);
        _events.Columns.Add("What happened", 700);
        page.Controls.Add(_events);
        page.Controls.Add(_presenceChart);
        page.Controls.Add(top);
        _tabs.TabPages.Add(page);
        _events.DoubleClick += (_, _) =>
        {
            if (_events.SelectedItems.Count == 1 && _events.SelectedItems[0].Tag is string { Length: > 0 } mac)
            {
                SelectDevice(mac);
            }
        };
    }

    private void RefreshHistory()
    {
        var span = _historySpan.SelectedIndex switch
        {
            1 => TimeSpan.FromDays(7),
            2 => TimeSpan.FromDays(14),
            _ => TimeSpan.FromHours(24),
        };
        var data = _networkId is null
            ? null
            : _watcher.Read(i => i.Find(_networkId) is { } n ? (History: n.History.ToList(), Events: n.Events.TakeLast(500).Reverse().ToList()) : default((List<PresencePoint> History, List<DeviceEvent> Events)?));
        _presenceChart.SetData(data?.History ?? [], span);
        _events.BeginUpdate();
        _events.Items.Clear();
        foreach (var ev in data?.Events ?? [])
        {
            var item = new ListViewItem(ev.Time.ToLocalTime().ToString(TimeFormat)) { Tag = ev.Mac };
            item.SubItems.Add(ev.Text);
            if (ev.Kind == DeviceEventKind.NewDevice)
            {
                item.Font = new Font(_events.Font, FontStyle.Bold);
            }

            _events.Items.Add(item);
        }

        _events.EndUpdate();
    }

    // ---------- Tray ----------

    private void BuildTray()
    {
        _tray.Icon = Icon ?? SystemIcons.Application;
        var menu = new ContextMenuStrip();
        menu.Items.Add("Open", null, (_, _) => ShowFromTray());
        menu.Items.Add("Scan now", null, async (_, _) => await ScanAsync(userAsked: true));
        menu.Items.Add(_pauseItem);
        menu.Items.Add("Settings…", null, (_, _) => OpenSettings());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Exit", null, (_, _) => ExitApp());
        menu.Opening += (_, _) => _pauseItem.Text = _watcher.Settings.AlertsPausedUntil is { } until && until > DateTimeOffset.Now
            ? $"Resume notifications (paused until {until.ToLocalTime():HH:mm})"
            : "Pause notifications for 1 hour";
        _pauseItem.Click += (_, _) =>
        {
            var settings = Copy(_watcher.Settings);
            settings.AlertsPausedUntil = settings.AlertsPausedUntil is { } until && until > DateTimeOffset.Now ? null : DateTimeOffset.Now.AddHours(1);
            _watcher.UpdateSettings(settings);
            UpdateStatusText();
        };
        _tray.ContextMenuStrip = menu;
        _tray.DoubleClick += (_, _) => ShowFromTray();
        _tray.BalloonTipClicked += (_, _) =>
        {
            ShowFromTray();
            if (_alertMac is not null)
            {
                SelectDevice(_alertMac);
            }
        };
        _tray.Visible = true;

        var mainMenu = new MenuStrip();
        var file = new ToolStripMenuItem("&Watcher");
        file.DropDownItems.Add("Scan now", null, async (_, _) => await ScanAsync(userAsked: true));
        file.DropDownItems.Add("Settings…", null, (_, _) => OpenSettings());
        file.DropDownItems.Add("Open data folder", null, (_, _) => System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(_services.Store.Root) { UseShellExecute = true }));
        file.DropDownItems.Add(new ToolStripSeparator());
        file.DropDownItems.Add("Exit", null, (_, _) => ExitApp());
        mainMenu.Items.Add(file);
        Controls.Add(mainMenu);
        MainMenuStrip = mainMenu;
    }

    private static WatcherSettings Copy(WatcherSettings s) => new()
    {
        ScanIntervalMinutes = s.ScanIntervalMinutes,
        OfflineAfterMissedScans = s.OfflineAfterMissedScans,
        AlertOnNewDevice = s.AlertOnNewDevice,
        AlertWhenUnknownReturns = s.AlertWhenUnknownReturns,
        LookUpNames = s.LookUpNames,
        StartWithWindows = s.StartWithWindows,
        StartMinimized = s.StartMinimized,
        AlertsPausedUntil = s.AlertsPausedUntil,
    };

    private void OpenSettings()
    {
        using var form = new SettingsForm(Copy(_watcher.Settings));
        if (form.ShowDialog(Visible ? this : null) != DialogResult.OK)
        {
            return;
        }

        var settings = form.Result;
        try
        {
            WindowsSystem.SetStartWithWindows(settings.StartWithWindows);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            MessageBox.Show(this, $"Windows wouldn't change the sign-in setting: {ex.Message}", "Settings", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            settings.StartWithWindows = !settings.StartWithWindows;
        }

        _watcher.UpdateSettings(settings);
        _scanTimer.Interval = settings.ScanIntervalMinutes * 60_000;
        _scanTimer.Stop();
        _scanTimer.Start();
        _nextScan = DateTimeOffset.Now.AddMilliseconds(_scanTimer.Interval);
        UpdateStatusText();
    }

    private void ShowFromTray()
    {
        Show();
        if (WindowState == FormWindowState.Minimized)
        {
            WindowState = FormWindowState.Normal;
        }

        Activate();
        RefreshDevices();
    }

    private void SelectDevice(string mac)
    {
        _tabs.SelectedIndex = 0;
        if (_watcher.CurrentNetwork?.Id is { } id && id != _networkId)
        {
            _networkId = id;
            RefreshNetworks();
        }

        _selectedMac = mac;
        _showOffline.Checked = true;
        _onlyUnknown.Checked = false;
        RefreshDevices();
        foreach (ListViewItem item in _devices.Items)
        {
            if ((string)item.Tag! == mac)
            {
                item.Selected = true;
                item.EnsureVisible();
            }
        }
    }

    private void ExitApp()
    {
        _exiting = true;
        Close();
    }

    private void BeginInvokeSafe(Action action)
    {
        if (IsHandleCreated && !IsDisposed)
        {
            try
            {
                BeginInvoke(action);
            }
            catch (InvalidOperationException)
            {
            }
        }
    }

    private static ListView NewList() => new()
    {
        Dock = DockStyle.Fill,
        View = View.Details,
        FullRowSelect = true,
        HideSelection = false,
        MultiSelect = false,
        ShowItemToolTips = true,
    };
}
