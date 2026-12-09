using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

internal sealed class WindowTheme {
    private readonly Color background, panel, tinted, ink, muted, accent, alert, border;

    private WindowTheme(bool dark) {
        background = dark ? Color.FromArgb(22, 24, 28) : Color.FromArgb(244, 247, 252);
        panel = dark ? Color.FromArgb(34, 38, 45) : Color.White;
        tinted = dark ? Color.FromArgb(36, 47, 64) : Color.FromArgb(227, 236, 250);
        ink = dark ? Color.FromArgb(243, 246, 251) : Color.FromArgb(25, 42, 63);
        muted = dark ? Color.FromArgb(188, 199, 215) : Color.FromArgb(73, 91, 115);
        accent = dark ? Color.FromArgb(140, 188, 255) : Color.FromArgb(27, 74, 145);
        alert = dark ? Color.FromArgb(255, 164, 174) : Color.FromArgb(145, 43, 62);
        border = dark ? Color.FromArgb(115, 129, 151) : Color.FromArgb(132, 150, 174);
    }

    internal static void Apply(Form form, bool dark) {
        new WindowTheme(dark).ApplyControl(form, Color.Empty);
        SetTitleBar(form.Handle, dark);
        form.Invalidate(true);
    }

    internal static void SetTitleBar(IntPtr window, bool dark) {
        int value = dark ? 1 : 0;
        if (DwmSetWindowAttribute(window, 20, ref value, sizeof(int)) != 0)
            DwmSetWindowAttribute(window, 19, ref value, sizeof(int));
    }

    private void ApplyControl(Control control, Color inheritedBackground) {
        string role = control.Tag as string;
        Color surface = control is Form ? background :
            role == "panel" ? panel : role == "tinted" ? tinted : inheritedBackground;
        control.BackColor = surface;
        control.ForeColor = role == "muted" ? muted : role == "alert" ? alert : ink;

        var link = control as LinkLabel;
        if (link != null) {
            link.LinkColor = accent;
            link.VisitedLinkColor = accent;
            link.ActiveLinkColor = accent;
        }
        var combo = control as ComboBox;
        if (combo != null) {
            combo.BackColor = panel;
            combo.ForeColor = ink;
        }
        var button = control as Button;
        if (button != null) {
            bool primary = role == "primary";
            button.UseVisualStyleBackColor = false;
            button.BackColor = primary ? accent : panel;
            button.ForeColor = primary ? (accent.GetBrightness() > 0.6 ? Color.FromArgb(15, 25, 42) : Color.White) : ink;
            button.FlatAppearance.BorderColor = primary ? accent : border;
            button.FlatAppearance.MouseOverBackColor = primary ? accent : tinted;
            button.FlatAppearance.MouseDownBackColor = primary ? accent : tinted;
        }
        foreach (Control child in control.Controls) ApplyControl(child, surface);
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
}
