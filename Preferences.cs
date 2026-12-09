using Microsoft.Win32;

internal static class Preferences {
    private const string KeyPath = @"Software\BloxTUNGuard";

    internal static bool Dark {
        get { return Read("DarkTheme", false); }
        set { Write("DarkTheme", value); }
    }

    internal static bool StartWithWindows {
        get { return Read("StartWithWindows", true); }
        set { Write("StartWithWindows", value); }
    }

    private static bool Read(string name, bool fallback) {
        using (RegistryKey key = Registry.CurrentUser.OpenSubKey(KeyPath)) {
            if (key == null) return fallback;
            object value = key.GetValue(name);
            return value is int ? (int)value != 0 : fallback;
        }
    }

    private static void Write(string name, bool value) {
        using (RegistryKey key = Registry.CurrentUser.CreateSubKey(KeyPath))
            key.SetValue(name, value ? 1 : 0, RegistryValueKind.DWord);
    }
}
