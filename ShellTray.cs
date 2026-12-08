using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Forms;

internal sealed class ShellTray : IDisposable {
    internal const uint Callback = 0x8051;
    internal static readonly uint TaskbarCreated = RegisterWindowMessage("TaskbarCreated");
    private readonly IntPtr window;
    private readonly Guid id = IconId();
    private Icon icon;
    private string tooltip = "BloxTunLatch";

    internal bool Registered { get; private set; }

    internal ShellTray(IntPtr window) {
        this.window = window;
        ChangeWindowMessageFilterEx(window, Callback, 1, IntPtr.Zero);
        if (TaskbarCreated != 0) ChangeWindowMessageFilterEx(window, TaskbarCreated, 1, IntPtr.Zero);
    }

    internal void Update(Icon image, string tip) {
        icon = image;
        tooltip = tip.Length <= 127 ? tip : tip.Substring(0, 124) + "…";
        NotifyData data = CreateData();
        if (Registered && Shell_NotifyIcon(1, ref data)) return;
        Register();
    }

    internal void Register() {
        if (icon == null) return;
        NotifyData data = CreateData();
        Registered = Shell_NotifyIcon(0, ref data) || Shell_NotifyIcon(1, ref data);
        if (Registered) {
            data.Version = 4;
            Shell_NotifyIcon(4, ref data);
        }
    }

    internal void NotifyBlocked(string message) {
        if (!Registered) Register();
        if (!Registered) return;
        NotifyData data = CreateData();
        data.Flags = 0x30;
        data.InfoTitle = "BloxTunLatch · Roblox заблокирован";
        data.Info = message;
        data.InfoFlags = 0x93;
        Shell_NotifyIcon(1, ref data);
    }

    internal bool IsFoundByShell() {
        var query = new IconIdentifier {
            Size = Marshal.SizeOf(typeof(IconIdentifier)), Window = window, Id = id, IconId = 1
        };
        Rect position;
        return Shell_NotifyIconGetRect(ref query, out position) == 0;
    }

    private NotifyData CreateData() {
        return new NotifyData {
            Size = Marshal.SizeOf(typeof(NotifyData)), Window = window, Id = 1,
            Flags = 0xA7, CallbackMessage = Callback, Icon = icon.Handle, Tip = tooltip,
            Info = "", InfoTitle = "", Guid = id
        };
    }

    private static Guid IconId() {
        using (SHA256 hash = SHA256.Create()) {
            string path = Assembly.GetExecutingAssembly().Location.ToUpperInvariant();
            byte[] fingerprint = hash.ComputeHash(Encoding.Unicode.GetBytes("RbxGuard tray|" + path));
            byte[] bytes = new byte[16];
            Array.Copy(fingerprint, bytes, 16);
            return new Guid(bytes);
        }
    }

    internal static Icon Draw(Color badge, int state) {
        using (var bitmap = new Bitmap(32, 32))
        using (var graphics = Graphics.FromImage(bitmap))
        using (var outline = new Pen(Color.FromArgb(26, 43, 62), 2f))
        using (var plate = new SolidBrush(Color.FromArgb(240, 246, 254)))
        using (var accent = new SolidBrush(badge))
        using (var ink = new Pen(Color.White, 2.2f)) {
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            ink.StartCap = LineCap.Round;
            ink.EndCap = LineCap.Round;
            ink.LineJoin = LineJoin.Round;
            var shield = new[] {
                new Point(16, 2), new Point(28, 7), new Point(26, 20),
                new Point(22, 25), new Point(16, 30), new Point(10, 25),
                new Point(6, 20), new Point(4, 7)
            };
            graphics.FillPolygon(plate, shield);
            graphics.DrawPolygon(outline, shield);
            graphics.FillEllipse(accent, 8, 8, 16, 16);
            if (state == 2) graphics.DrawLines(ink, new[] { new Point(11, 16), new Point(15, 20), new Point(21, 12) });
            else if (state == 1) {
                graphics.DrawLine(ink, 16, 12, 16, 16);
                graphics.DrawLine(ink, 16, 20, 16, 20);
            } else graphics.DrawLine(ink, 12, 16, 20, 16);
            IntPtr raw = bitmap.GetHicon();
            try { using (var borrowed = Icon.FromHandle(raw)) return (Icon)borrowed.Clone(); }
            finally { DestroyIcon(raw); }
        }
    }

    public void Dispose() {
        if (icon != null) {
            NotifyData data = CreateData();
            Shell_NotifyIcon(2, ref data);
            icon = null;
        }
        Registered = false;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NotifyData {
        internal int Size;
        internal IntPtr Window;
        internal uint Id, Flags, CallbackMessage;
        internal IntPtr Icon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] internal string Tip;
        internal uint State, StateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] internal string Info;
        internal uint Version;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] internal string InfoTitle;
        internal uint InfoFlags;
        internal Guid Guid;
        internal IntPtr BalloonIcon;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IconIdentifier {
        internal int Size;
        internal IntPtr Window;
        internal uint IconId;
        internal Guid Id;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect { internal int Left, Top, Right, Bottom; }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern bool Shell_NotifyIcon(uint operation, ref NotifyData data);

    [DllImport("shell32.dll")]
    private static extern int Shell_NotifyIconGetRect(ref IconIdentifier id, out Rect position);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint RegisterWindowMessage(string message);

    [DllImport("user32.dll")]
    private static extern bool ChangeWindowMessageFilterEx(IntPtr window, uint message, uint action, IntPtr change);
    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr icon);
    [DllImport("user32.dll")]
    internal static extern bool SetForegroundWindow(IntPtr window);
}
