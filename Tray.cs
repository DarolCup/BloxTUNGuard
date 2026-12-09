using System;
using System.Drawing;
using System.Threading.Tasks;
using System.IO;
using System.Linq;
using System.Management.Automation;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

internal static class Program {
    private const string OpenEventName = @"Local\RbxGuard-OpenWindow-963bb934";
    [STAThread]
    private static int Main(string[] args) {
        if (args.Length == 1 && args[0] == "--self-test") return WebGate.SelfTest();
        bool autostart = args.Length == 1 && args[0] == StartupRegistration.Argument;
        if (args.Length != 0 && !autostart) return 1;
        if (autostart && !Preferences.StartWithWindows) return 0;
        using (var mutex = new Mutex(false, @"Local\RbxGuard-TrayV3-963bb934")) {
            bool owns;
            try { owns = mutex.WaitOne(0); }
            catch (AbandonedMutexException) { owns = true; }
            if (!owns) {
                if (autostart) return 0;
                for (int attempt = 0; attempt < 20; attempt++) {
                    EventWaitHandle signal;
                    if (EventWaitHandle.TryOpenExisting(OpenEventName, out signal)) {
                        using (signal) signal.Set();
                        return 0;
                    }
                    Thread.Sleep(100);
                }
                MessageBox.Show("BloxTUNGuard ещё запускается. Открой его повторно через несколько секунд.", "BloxTUNGuard");
                return 1;
            }
            try {
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                using (var signal = new EventWaitHandle(false, EventResetMode.AutoReset, OpenEventName))
                using (var tray = new GuardTray(signal, autostart)) Application.Run(tray);
                return 0;
            } catch (Exception error) {
                MessageBox.Show(error.Message, "BloxTUNGuard", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return 1;
            } finally { mutex.ReleaseMutex(); }
        }
    }
}

internal sealed class GuardTray : ApplicationContext {
    private readonly TrayWindow dispatch = new TrayWindow();
    private readonly StatusWindow window = new StatusWindow();
    private readonly ShellTray tray;
    private readonly ContextMenuStrip menu = new ContextMenuStrip();
    private readonly ToolStripMenuItem status = new ToolStripMenuItem("Запуск…");
    private readonly ToolStripMenuItem toggle = new ToolStripMenuItem("Приостановить защиту");
    private readonly ToolStripMenuItem exit = new ToolStripMenuItem("Выйти");
    private readonly AutoResetEvent wake = new AutoResetEvent(false);
    private readonly Icon blocked = ShellTray.Draw(Color.FromArgb(171, 49, 65), 1);
    private readonly Icon allowed = ShellTray.Draw(Color.FromArgb(21, 129, 95), 2);
    private readonly Icon paused = ShellTray.Draw(Color.FromArgb(84, 100, 121), 0);
    private readonly WebGate web = new WebGate();

    private volatile bool enabled = true;
    private volatile bool closing;
    private string detail = "";
    private int visualState = -1;
    private int testRequested;
    private bool testRunning;
    private bool lastTrayState;
    private bool offeredVpn;
    private bool disposed;
    private volatile Task startupWork = Task.FromResult(0);
    private long lastWebNotice;
    private long lastGameNotice;

    private readonly System.Windows.Forms.Timer showTimer = new System.Windows.Forms.Timer { Interval = 200 };

    internal GuardTray(EventWaitHandle showSignal, bool autostart) {
        dispatch.Text = "RbxGuard Tray V3";
        dispatch.ClosingRequested = RequestExit;
        IntPtr handle = dispatch.Handle;
        tray = new ShellTray(handle);
        dispatch.TaskbarRestarted = delegate { tray.Register(); };
        dispatch.ActivatedFromTray = delegate { window.ShowStatus(); };
        dispatch.ShowTrayMenu = delegate {
            ShellTray.SetForegroundWindow(handle);
            menu.Show(Cursor.Position);
        };
        menu.Closed += delegate { StatusWindow.PostMessage(handle, 0, IntPtr.Zero, IntPtr.Zero); };
        window.TestRequested = RequestTest;
        window.StartupRequested = delegate(bool requested) { ConfigureStartup(requested, true); };
        web.Blocked += delegate { ShowBlock(false); };
        window.HideRequested = delegate {
            if (!tray.Registered) tray.Register();
            if (tray.Registered) window.Hide();
            else {
                window.SetReport("Windows пока не приняла значок. Окно свёрнуто на панель задач.");
                window.WindowState = FormWindowState.Minimized;
            }
        };
        window.UpdateStatus("Проверяю подключение…", 0, false, paused);
        status.Enabled = false;
        toggle.Click += delegate {
            enabled = !enabled;
            toggle.Text = enabled ? "Приостановить защиту" : "Включить защиту";
            wake.Set();
        };
        var check = new ToolStripMenuItem("Проверить сейчас");
        check.Click += delegate { wake.Set(); };
        exit.Click += delegate { RequestExit(); };
        var open = new ToolStripMenuItem("Открыть окно");
        open.Click += delegate { window.ShowStatus(); };
        var diagnostics = new ToolStripMenuItem("Проверить защиту");
        diagnostics.Click += delegate { window.ShowStatus(); RequestTest(); };
        menu.Items.AddRange(new ToolStripItem[] { status, new ToolStripSeparator(), open, toggle, check, diagnostics, exit });
        tray.Update(paused, "BloxTUNGuard · запуск");
        var thread = new Thread(Work) { IsBackground = true, Name = "RbxGuard network monitor" };
        showTimer.Tick += delegate {
            if (showSignal.WaitOne(0)) window.ShowStatus();
            if (!tray.Registered) tray.Register();
        };
        showTimer.Start();
        if (autostart) window.SetStartup(true, false, null);
        else {
            window.ShowStatus();
            ConfigureStartup(Preferences.StartWithWindows, false);
        }
        thread.Start();
    }

    private void ConfigureStartup(bool requested, bool userChanged) {
        window.SetStartup(requested, true, null);
        startupWork = Task.Run(delegate {
            bool active = !requested && userChanged;
            string message = null;
            try {
                if (userChanged) Preferences.StartWithWindows = requested;
                active = requested;
                StartupRegistration.Apply(requested);

            } catch (Exception error) {
                message = (requested ? "Не удалось включить автозапуск. " :
                    "Не удалось убрать задание автозапуска из Windows. ") + error.Message;
            }

            try {
                dispatch.BeginInvoke((Action)delegate { window.SetStartup(active, false, message); });
            } catch (InvalidOperationException) { }
        });
    }

    private void RequestExit() {
        closing = true;
        toggle.Enabled = false;
        exit.Enabled = false;
        status.Text = "Восстанавливаю настройки Windows…";
        window.UpdateStatus(status.Text, 0, false, paused);
        wake.Set();
    }

    private void Work() {
        using (var legacy = new Mutex(false, @"Local\RbxGuard-963bb934")) {
            if (WaitForLegacy(legacy)) {
                try { Monitor(); }
                finally { legacy.ReleaseMutex(); }
            }
        }
        startupWork.Wait();
        dispatch.BeginInvoke((Action)ExitThread);
    }

    private bool WaitForLegacy(Mutex legacy) {
        if (TakeLock(legacy, 0)) return true;
        Publish("Останавливаю предыдущую версию BloxTUNGuard…", 0);
        string data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RbxGuard");
        try {
            Directory.CreateDirectory(data);
            File.WriteAllText(Path.Combine(data, "stop"), "");
        } catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        IntPtr oldTray = StatusWindow.FindWindow(IntPtr.Zero, "RbxGuard Tray");
        if (oldTray != IntPtr.Zero) StatusWindow.PostMessage(oldTray, 0x0010, IntPtr.Zero, IntPtr.Zero);
        for (int attempt = 0; !closing; attempt++) {
            if (TakeLock(legacy, 500)) return true;
            if (attempt == 25) Publish("Предыдущая версия ещё работает. Если статус не изменится, перезагрузи компьютер.", 1);
        }
        return false;
    }

    private static bool TakeLock(Mutex mutex, int wait) {
        try { return mutex.WaitOne(wait); }
        catch (AbandonedMutexException) { return true; }
    }

    private void Monitor() {
        string modules = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\Modules");
        Environment.SetEnvironmentVariable("PSModulePath", modules, EnvironmentVariableTarget.Process);
        using (var shell = PowerShell.Create()) {
            bool clean = false;
            bool initialized = false;
            while (true) {
                try {
                    if (!initialized && enabled && !closing) { Initialize(shell); initialized = true; }
                    if (closing || !enabled) {
                        web.SetTunnel(0);
                        if (!clean) {
                            try { SystemProxy.Restore(); }
                            finally { if (initialized) Invoke(shell, "Disable-RbxGuard"); }
                            clean = true;
                        }
                        if (closing) return;
                        Publish("Защита приостановлена", 0);
                        if (Interlocked.Exchange(ref testRequested, 0) != 0)
                            ShowTestResult("Включи защиту и запусти тест ещё раз.");
                    } else {
                        clean = false;
                        bool systemProxy;
                        try { systemProxy = SystemProxy.Install(web.ProxyUrl); }
                        catch (System.ComponentModel.Win32Exception) { systemProxy = false; }
                        PSObject result = Invoke(shell, "Update-RbxGuard");
                        int index = Convert.ToInt32(result.Properties["Index"].Value);
                        web.SetTunnel(index);
                        string name = Convert.ToString(result.Properties["Name"].Value);
                        string message = index == 0 ? "Roblox заблокирован · TUN выключен" : "TUN подключён · " + name;
                        if (!systemProxy) message += " · сайты через DNS Windows";
                        Publish(message, index == 0 ? 1 : 2, index == 0);
                        if (Convert.ToBoolean(result.Properties["GameStopped"].Value)) ShowBlock(true);
                        if (Interlocked.Exchange(ref testRequested, 0) != 0)
                            StartChecks(shell, index, systemProxy);
                    }
                } catch (Exception error) {
                    web.SetTunnel(0);
                    if (enabled && !closing) {
                        try { Invoke(shell, "Protect-RbxGuardDns"); } catch (Exception) { }
                    }
                    Publish("Ошибка защиты · " + error.Message, 1);
                    if (Interlocked.Exchange(ref testRequested, 0) != 0)
                        ShowTestResult("Тест остановлен. " + error.Message);
                    if (closing) {
                        dispatch.BeginInvoke((Action)delegate {
                            closing = false;
                            enabled = false;
                            toggle.Text = "Включить защиту";
                            toggle.Enabled = true;
                            exit.Enabled = true;
                        });
                    }
                }
                wake.WaitOne(1000);
            }
        }
    }

    private static void Initialize(PowerShell shell) {
        using (var reader = new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("RbxGuard.Firewall"))) {
            shell.Commands.Clear();
            shell.AddScript(reader.ReadToEnd(), false).AddParameter("GuardDomains", WebGate.Domains)
                .AddParameter("SystemModules", Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\Modules"));
            ReadResult(shell);
        }
    }

    private static PSObject Invoke(PowerShell shell, string command) {
        shell.Commands.Clear();
        shell.AddCommand(command);
        return ReadResult(shell);
    }

    private static PSObject ReadResult(PowerShell shell) {
        shell.Streams.Error.Clear();
        var results = shell.Invoke();
        var error = shell.Streams.Error.LastOrDefault();
        if (error != null)
            throw new InvalidOperationException(error.ToString());
        return results.LastOrDefault();
    }

    private void RequestTest() {
        if (testRunning || closing) return;
        testRunning = true;
        lastTrayState = tray.IsFoundByShell();
        window.SetTestEnabled(false);
        window.SetReport("Проверяю маршруты и правила Windows…");
        Interlocked.Exchange(ref testRequested, 1);
        wake.Set();
    }

    private void StartChecks(PowerShell shell, int index, bool systemProxy) {
        PSObject checks;
        try { checks = Invoke(shell, "Get-RbxGuardChecks"); }
        catch (Exception error) { ShowTestResult("Не удалось проверить правила Windows. " + error.Message); return; }
        bool dns = Convert.ToBoolean(checks.Properties["Dns"].Value);
        bool firewall = Convert.ToBoolean(checks.Properties["Firewall"].Value);
        int games = Convert.ToInt32(checks.Properties["Games"].Value);
        int rules = Convert.ToInt32(checks.Properties["Rules"].Value);
        bool trayFound = lastTrayState;
        Task.Run(delegate {
            string website = Health.CheckWebsite(web, index != 0);
            string game = !firewall ? "Игра · есть выключенные профили брандмауэра" : games == 0 ?
                "Игра · клиент Roblox не найден" : "Игра · " + rules + " из " + games + " правил блока";
            string result = web.TunnelIndex != index ?
                "Подключение TUN изменилось во время теста. Запусти его снова." :
                (trayFound ? "Трей Windows · значок зарегистрирован" : "Трей Windows · расположение значка не подтверждено") + "\n" +
                (systemProxy ? "Браузер · системный прокси активен" : "Браузер · системный прокси не выбран") + "\n" +
                (dns == (index == 0) ? "DNS · режим соответствует TUN" : "DNS · режим не совпадает с TUN") + "\n" +
                game + "\n" + website;
            ShowTestResult(result);
        });
    }

    private void ShowBlock(bool game) {
        if (!enabled || closing || dispatch.IsDisposed) return;
        if (!(game ? AcceptNotice(ref lastGameNotice) : AcceptNotice(ref lastWebNotice))) return;
        string message = game ? "Игра закрыта. Подключи VPN в режиме TUN и запусти Roblox снова." :
            "Сайт Roblox заблокирован. Подключи VPN в режиме TUN и обнови страницу.";
        try {
            dispatch.BeginInvoke((Action)delegate {
                if (!enabled || closing) return;
                window.SetLastBlock(message);
                tray.NotifyBlocked(message);
            });
        } catch (InvalidOperationException) { }
    }

    private static bool AcceptNotice(ref long last) {
        long now = DateTime.UtcNow.Ticks;
        long before = Interlocked.Read(ref last);
        if (now - before < TimeSpan.FromSeconds(8).Ticks) return false;
        return Interlocked.CompareExchange(ref last, now, before) == before;
    }

    private void ShowTestResult(string message) {
        if (closing || dispatch.IsDisposed) return;
        try {
            dispatch.BeginInvoke((Action)delegate {
                testRunning = false;
                window.SetReport(message);
                window.SetTestEnabled(enabled && !closing);
            });
        } catch (InvalidOperationException) { }
    }

    private void Publish(string message, int state, bool offerVpn = false) {
        if (message == detail && state == visualState && offerVpn == offeredVpn) return;
        detail = message;
        visualState = state;
        offeredVpn = offerVpn;
        dispatch.BeginInvoke((Action)delegate {
            status.Text = message;
            Icon selected = state == 0 ? paused : state == 1 ? blocked : allowed;
            tray.Update(selected, "BloxTUNGuard · " + message);
            if (offerVpn) window.SetClients(VpnClient.Discover());
            window.UpdateStatus(message, state, offerVpn, selected);
            window.SetTestEnabled(enabled && !closing && state != 0 && !testRunning);
        });
    }
    protected override void Dispose(bool disposing) {
        if (disposing && !disposed) {
            disposed = true;
            showTimer.Dispose();
            tray.Dispose();
            menu.Dispose();
            window.Dispose();
            dispatch.Dispose();
            blocked.Dispose();
            allowed.Dispose();
            paused.Dispose();
            web.Dispose();
            wake.Dispose();
        }
        base.Dispose(disposing);
    }
}


internal sealed class TrayWindow : Form {
    internal Action ClosingRequested;
    internal Action TaskbarRestarted;
    internal Action ActivatedFromTray;
    internal Action ShowTrayMenu;
    protected override void WndProc(ref Message message) {
        if (message.Msg == 0x0010 && ClosingRequested != null) {
            ClosingRequested();
            return;
        }
        if ((uint)message.Msg == ShellTray.TaskbarCreated && TaskbarRestarted != null) TaskbarRestarted();
        if (message.Msg == ShellTray.Callback) {
            long callback = message.LParam.ToInt64() & 0xFFFF;
            if ((callback == 0x0400 || callback == 0x0401 || callback == 0x0202 || callback == 0x0405) && ActivatedFromTray != null)
                ActivatedFromTray();
            if ((callback == 0x007B || callback == 0x0205) && ShowTrayMenu != null) ShowTrayMenu();
            return;
        }
        base.WndProc(ref message);
    }
}
