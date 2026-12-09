using System;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

internal sealed class StatusWindow : Form {
    private static readonly Color Ink = Color.FromArgb(25, 42, 63);
    private static readonly Color Muted = Color.FromArgb(73, 91, 115);
    private static readonly Color Brand = Color.FromArgb(27, 74, 145);
    private readonly Label heading = Copy("Проверяю подключение…", Ink, 15, true);
    private readonly Label detail = Copy("BloxTUNGuard запускает защиту Windows.", Muted, 10, false);
    private readonly Label lastBlock = Copy("", Color.FromArgb(145, 43, 62), 10, true);
    private readonly Label report = Copy("Тест проверит значок, настройки Windows и запрос к Roblox.", Muted, 10, false);
    private readonly Label vpnHint = Copy("Открой VPN и подключись в режиме TUN.", Muted, 10, false);
    private readonly ComboBox vpnList = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 160 };
    private readonly Button vpnOpen = ActionButton("Открыть VPN", false);
    private readonly Button test = ActionButton("Проверить защиту", true);
    private readonly TableLayoutPanel vpnBlock = Column(2, new Padding(12, 10, 12, 10));
    private readonly PictureBox shield = new PictureBox { Size = new Size(46, 46), SizeMode = PictureBoxSizeMode.Zoom, Margin = new Padding(0, 0, 10, 0) };
    private readonly ToolTip hint = new ToolTip();
    private readonly CheckBox startup = new CheckBox { Text = "Запускать при входе в Windows", AutoSize = true, Margin = new Padding(0, 7, 0, 0) };
    private readonly Label startupError = Copy("", Color.FromArgb(145, 43, 62), 10, false);
    private bool syncingStartup;
    private bool dark;

    internal Action TestRequested;
    internal Action HideRequested;
    internal Action<bool> StartupRequested;

    internal StatusWindow() {
        Text = "BloxTUNGuard";
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        AutoScaleMode = AutoScaleMode.Font;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        BackColor = Color.FromArgb(244, 247, 252);
        ForeColor = Ink;

        var content = Column(1, new Padding(24));
        content.Dock = DockStyle.Fill;
        var title = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 0, 0, 16) };
        title.Controls.Add(shield);
        var name = Copy("BloxTUNGuard", Ink, 23, true);
        name.Margin = new Padding(0, 3, 0, 0);
        title.Controls.Add(name);
        content.Controls.Add(title);

        var status = Column(1, new Padding(14, 11, 14, 11));
        status.Margin = new Padding(0, 0, 0, 12);
        status.Tag = "panel";
        heading.MinimumSize = new Size(408, 0);
        status.Controls.Add(heading);
        status.Controls.Add(detail);
        content.Controls.Add(status);
        lastBlock.AccessibleName = "Последняя блокировка";
        lastBlock.Margin = new Padding(0, 0, 0, 10);
        content.Controls.Add(lastBlock);
        lastBlock.Visible = false;

        vpnBlock.Margin = new Padding(0, 0, 0, 12);
        vpnBlock.Tag = "tinted";
        vpnBlock.Controls.Add(vpnHint, 0, 0);
        vpnBlock.SetColumnSpan(vpnHint, 2);
        vpnBlock.Controls.Add(vpnList, 0, 1);
        vpnBlock.Controls.Add(vpnOpen, 1, 1);
        vpnOpen.Click += delegate {
            try {
                var selected = vpnList.SelectedItem as VpnClient;
                if (selected == null) Process.Start("ms-settings:network-vpn");
                else {
                    selected.Open();
                    vpnHint.Text = "В " + selected.Name + " выбери режим TUN и подключись.";
                }
            } catch (Exception error) {
                vpnHint.Text = "Не удалось открыть VPN. " + error.Message;
            }
        };
        content.Controls.Add(vpnBlock);
        vpnBlock.Visible = false;

        var diagnostics = Copy("Самопроверка", Ink, 11, true);
        content.Controls.Add(diagnostics);
        report.MinimumSize = new Size(435, 34);
        report.Margin = new Padding(0, 3, 0, 9);
        report.AccessibleName = "Результат самопроверки";
        content.Controls.Add(report);

        var actions = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 0, 0, 8) };
        test.Enabled = false;
        test.Click += delegate { if (TestRequested != null) TestRequested(); };
        var hide = ActionButton("Свернуть в трей", false);
        hide.Click += delegate { HideWindow(); };
        actions.Controls.Add(test);
        actions.Controls.Add(hide);
        content.Controls.Add(actions);
        var settings = new LinkLabel {
            Text = "Настройки значков Windows", AutoSize = true, LinkColor = Brand, Margin = new Padding(0, 3, 0, 0)
        };
        settings.LinkClicked += delegate {
            try { Process.Start("ms-settings:taskbar"); }
            catch (Exception error) { SetReport(error.Message); }
        };
        hint.SetToolTip(settings, "Открой «Другие значки в системном трее» и включи BloxTUNGuard.");
        content.Controls.Add(settings);

        var preferences = Column(2, new Padding(14, 10, 14, 10));
        preferences.Dock = DockStyle.Fill;
        preferences.Tag = "panel";
        preferences.Margin = new Padding(0, 14, 0, 0);
        preferences.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        preferences.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        var themeLabel = Copy("Тема", Ink, 10, true);
        themeLabel.Margin = new Padding(0, 3, 10, 0);
        preferences.Controls.Add(themeLabel, 0, 0);
        var themes = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
        var lightOption = new RadioButton { Text = "Светлая", AutoSize = true };
        var darkOption = new RadioButton { Text = "Тёмная", AutoSize = true };
        themes.Controls.Add(lightOption);
        themes.Controls.Add(darkOption);
        dark = Preferences.Dark;
        darkOption.Checked = dark;
        lightOption.Checked = !dark;
        darkOption.CheckedChanged += delegate {
            dark = darkOption.Checked;
            Preferences.Dark = dark;
            WindowTheme.Apply(this, dark);
        };
        preferences.Controls.Add(themes, 1, 0);

        startup.Checked = Preferences.StartWithWindows;
        startup.Enabled = false;
        startup.CheckedChanged += delegate {
            if (!syncingStartup && StartupRequested != null) StartupRequested(startup.Checked);
        };
        preferences.Controls.Add(startup, 0, 1);
        preferences.SetColumnSpan(startup, 2);
        preferences.Controls.Add(startupError, 0, 2);
        preferences.SetColumnSpan(startupError, 2);
        startupError.Visible = false;
        content.Controls.Add(preferences);
        Controls.Add(content);
        WindowTheme.Apply(this, dark);
    }

    private static TableLayoutPanel Column(int count, Padding padding) {
        return new TableLayoutPanel {
            ColumnCount = count, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = padding
        };
    }

    private static Label Copy(string text, Color color, int size, bool bold) {
        return new Label {
            Text = text, AutoSize = true, ForeColor = color, MaximumSize = new Size(435, 0),
            Tag = color == Ink ? null : color == Muted ? "muted" : "alert",
            Font = new Font("Segoe UI", size, bold ? FontStyle.Bold : FontStyle.Regular),
            Margin = new Padding(0, 2, 0, 4)
        };
    }

    private static Button ActionButton(string text, bool primary) {
        var button = new Button { Text = text, AutoSize = true, Padding = new Padding(9, 4, 9, 4) };
        button.FlatStyle = FlatStyle.Flat;
        if (primary) button.Tag = "primary";
        return button;
    }

    internal void SetStartup(bool isEnabled, bool busy, string error) {
        syncingStartup = true;
        try {
            startup.Checked = isEnabled;
            startup.Enabled = !busy;
            startupError.Text = error ?? "";
            startupError.Visible = error != null;
        } finally { syncingStartup = false; }
    }

    protected override void OnHandleCreated(EventArgs args) {
        base.OnHandleCreated(args);
        WindowTheme.SetTitleBar(Handle, dark);
    }

    internal void SetClients(VpnClient[] clients) {
        vpnList.Items.Clear();
        vpnList.Items.AddRange(clients.Cast<object>().ToArray());
        vpnList.Visible = clients.Length > 0;
        vpnOpen.Text = clients.Length > 0 ? "Открыть VPN" : "Открыть настройки VPN";
        if (clients.Length > 0) vpnList.SelectedIndex = 0;
    }

    internal void UpdateStatus(string message, int state, bool offerVpn, Icon icon) {
        heading.Text = state == 2 ? "Защита активна" : state == 1 ?
            (offerVpn ? "Roblox заблокирован" : "Проверь статус защиты") : "BloxTUNGuard";
        detail.Text = message;
        vpnBlock.Visible = offerVpn;
        Image old = shield.Image;
        shield.Image = icon.ToBitmap();
        if (old != null) old.Dispose();
        Icon = icon;
    }

    internal void SetTestEnabled(bool enabled) {
        test.Enabled = enabled;
    }

    internal void SetLastBlock(string message) {
        lastBlock.Text = message;
        lastBlock.Visible = true;
    }

    internal void SetReport(string message) {
        report.Text = message;
    }

    internal void ShowStatus() {
        if (WindowState != FormWindowState.Normal) WindowState = FormWindowState.Normal;
        Show();
        Activate();
    }

    private void HideWindow() {
        if (HideRequested != null) HideRequested();
        else Hide();
    }

    protected override void WndProc(ref Message message) {
        if (message.Msg == 0x0010) {
            HideWindow();
            return;
        }
        base.WndProc(ref message);
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    internal static extern IntPtr FindWindow(IntPtr windowClass, string title);

    [DllImport("user32.dll")]
    internal static extern bool PostMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

    protected override void Dispose(bool disposing) {
        if (disposing) {
            hint.Dispose();
            if (shield.Image != null) shield.Image.Dispose();
        }
        base.Dispose(disposing);
    }
}
