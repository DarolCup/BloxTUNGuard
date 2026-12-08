using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32;

internal static class SystemProxy {
    private const int Flags = 1;
    private const int AutoConfigUrl = 4;
    private const int FlagsUi = 10;
    private const int Direct = 1;
    private const int ManualProxy = 2;
    private const int Pac = 4;

    private const string Journal = @"Software\RbxGuard\TrayProxy";

    [StructLayout(LayoutKind.Sequential)]
    private struct Option {
        internal int Id;
        internal IntPtr Value;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct OptionList {
        internal int Size;
        internal IntPtr Connection;
        internal int Count;
        internal int ErrorIndex;
        internal IntPtr Options;
    }

    [DllImport("wininet.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool InternetQueryOption(IntPtr internet, int option, ref OptionList list, ref int length);

    [DllImport("wininet.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool InternetSetOption(IntPtr internet, int option, ref OptionList list, int length);

    [DllImport("wininet.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool InternetSetOption(IntPtr internet, int option, IntPtr list, int length);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GlobalFree(IntPtr pointer);

    private static OptionList NewList(int count) {
        return new OptionList {
            Size = Marshal.SizeOf(typeof(OptionList)), Count = count,
            Options = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(Option)) * count)
        };
    }

    private static void Put(OptionList list, int index, int id, IntPtr value) {
        Marshal.StructureToPtr(new Option { Id = id, Value = value }, At(list, index), false);
    }

    private static IntPtr At(OptionList list, int index) {
        return IntPtr.Add(list.Options, Marshal.SizeOf(typeof(Option)) * index);
    }

    private static Option Read(OptionList list, int index) {
        return (Option)Marshal.PtrToStructure(At(list, index), typeof(Option));
    }

    private static int Query(int flagsId, out string url) {
        OptionList list = NewList(2);
        try {
            Put(list, 0, flagsId, IntPtr.Zero);
            Put(list, 1, AutoConfigUrl, IntPtr.Zero);
            int length = list.Size;
            if (!InternetQueryOption(IntPtr.Zero, 75, ref list, ref length)) {
                if (flagsId == FlagsUi) return Query(Flags, out url);
                throw new Win32Exception();
            }
            IntPtr pointer = Read(list, 1).Value;
            try { url = Marshal.PtrToStringUni(pointer) ?? ""; }
            finally { if (pointer != IntPtr.Zero) GlobalFree(pointer); }
            return Read(list, 0).Value.ToInt32();
        } finally { Marshal.FreeHGlobal(list.Options); }
    }

    private static void Set(int flags, string url) {
        OptionList list = NewList(2);
        IntPtr pointer = Marshal.StringToHGlobalUni(url);
        try {
            Put(list, 0, Flags, new IntPtr(flags));
            Put(list, 1, AutoConfigUrl, pointer);
            if (!InternetSetOption(IntPtr.Zero, 75, ref list, list.Size)) throw new Win32Exception();
        } finally {
            Marshal.FreeHGlobal(pointer);
            Marshal.FreeHGlobal(list.Options);
        }
        InternetSetOption(IntPtr.Zero, 39, IntPtr.Zero, 0);
        InternetSetOption(IntPtr.Zero, 37, IntPtr.Zero, 0);
        InternetSetOption(IntPtr.Zero, 95, IntPtr.Zero, 0);
    }

    internal static bool Install(string proxyUrl) {
        string current;
        int flags = Query(FlagsUi, out current);
        if (current == proxyUrl && (flags & Pac) != 0) return true;
        Restore();
        flags = Query(FlagsUi, out current);
        if ((flags & (ManualProxy | Pac)) != 0) return false;

        using (RegistryKey key = Registry.CurrentUser.CreateSubKey(Journal)) {
            key.SetValue("PreviousFlags", flags, RegistryValueKind.DWord);
            key.SetValue("PreviousUrl", current, RegistryValueKind.String);
            key.SetValue("GuardUrl", proxyUrl, RegistryValueKind.String);
        }
        Set(Direct | Pac, proxyUrl);
        return (Query(FlagsUi, out current) & Pac) != 0 && current == proxyUrl;
    }

    internal static void Restore() {
        using (RegistryKey key = Registry.CurrentUser.OpenSubKey(Journal)) {
            if (key == null) return;
            string current;
            int flags = Query(FlagsUi, out current);
            string guardUrl = (string)key.GetValue("GuardUrl", "");
            if (guardUrl.Length != 0 && current == guardUrl && (flags & Pac) != 0) {
                Set((int)key.GetValue("PreviousFlags", Direct), (string)key.GetValue("PreviousUrl", ""));
            }
        }
        Registry.CurrentUser.DeleteSubKey(Journal, false);
    }
}
