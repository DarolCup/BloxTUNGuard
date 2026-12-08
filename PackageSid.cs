using System;
using System.Runtime.InteropServices;
using System.Security.Principal;

namespace RbxGuard {
    public static class PackageSid {
        [DllImport("userenv.dll", CharSet = CharSet.Unicode)]
        private static extern int DeriveAppContainerSidFromAppContainerName(string name, out IntPtr sid);
        [DllImport("advapi32.dll")]
        private static extern IntPtr FreeSid(IntPtr sid);

        public static string Get(string name) {
            IntPtr sid;
            Marshal.ThrowExceptionForHR(DeriveAppContainerSidFromAppContainerName(name, out sid));
            try { return new SecurityIdentifier(sid).Value; }
            finally { FreeSid(sid); }
        }
    }
}
