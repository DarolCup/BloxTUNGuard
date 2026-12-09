using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;

internal static class StartupRegistration {
    internal const string Argument = "--autostart";
    private const int LogonTrigger = 9;
    private const int ExecuteAction = 0;
    private const int InteractiveToken = 3;
    private const int HighestAvailable = 1;
    private const int CreateOrUpdate = 6, DoNotAddPrincipalAce = 16;
    private const int FileNotFound = unchecked((int)0x80070002);

    private static readonly SecurityIdentifier System = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);
    private static readonly SecurityIdentifier Administrators = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
    private static readonly SecurityIdentifier Users = new SecurityIdentifier(WellKnownSidType.AuthenticatedUserSid, null);
    private const AccessControlSections Sections = AccessControlSections.Owner | AccessControlSections.Access;
    private const FileSystemRights WriteRights = FileSystemRights.Write | FileSystemRights.Delete |
        FileSystemRights.DeleteSubdirectoriesAndFiles | FileSystemRights.ChangePermissions | FileSystemRights.TakeOwnership;

    internal static void Apply(bool enabled) {
        string sid;
        using (WindowsIdentity identity = WindowsIdentity.GetCurrent()) sid = identity.User.Value;
        string name = "BloxTUNGuard-" + sid;
        dynamic scheduler = Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("0F87369F-A4E5-4CFC-BD3E-73E6154572DD")));
        scheduler.Connect();
        dynamic folder = scheduler.GetFolder(@"\");
        if (!enabled) {
            try { folder.DeleteTask(name, 0); }
            catch (COMException error) { if (error.ErrorCode != FileNotFound) throw; }
            return;
        }

        string launcher = InstallProtectedCopy(Assembly.GetExecutingAssembly());
        dynamic task = scheduler.NewTask(0);
        task.RegistrationInfo.Description = "Запуск BloxTUNGuard в трее при входе в Windows";
        task.Principal.UserId = sid;
        task.Principal.LogonType = InteractiveToken;
        task.Principal.RunLevel = HighestAvailable;
        task.Settings.ExecutionTimeLimit = "PT0S";
        task.Settings.DisallowStartIfOnBatteries = false;
        task.Settings.StopIfGoingOnBatteries = false;
        dynamic trigger = task.Triggers.Create(LogonTrigger);
        trigger.UserId = sid;
        dynamic action = task.Actions.Create(ExecuteAction);
        action.Path = Path.Combine(Environment.SystemDirectory, "wscript.exe");
        action.WorkingDirectory = Path.GetDirectoryName(launcher);
        action.Arguments = "//B //NoLogo \"" + launcher + "\"";
        folder.RegisterTaskDefinition(name, task, CreateOrUpdate | DoNotAddPrincipalAce, sid, null, InteractiveToken,
            "D:P(A;;GA;;;SY)(A;;GA;;;BA)");
    }

    private static string InstallProtectedCopy(Assembly assembly) {
        string programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolderOption.DoNotVerify);
        if (!Path.IsPathRooted(programFiles) || programFiles.Contains("%")) throw new IOException("Папка Program Files недоступна.");
        string directory = Path.Combine(programFiles, "BloxTUNGuard");
        var directorySecurity = new DirectorySecurity();
        SetPermissions(directorySecurity, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit);
        var installed = Directory.CreateDirectory(directory, directorySecurity);
        CheckProtection(installed.Attributes, installed.GetAccessControl(Sections));

        using (Stream input = File.OpenRead(assembly.Location))
        using (Stream script = assembly.GetManifestResourceStream("BloxTUNGuard.SafeStartup")) {
            string name = "BloxTUNGuard-" + Fingerprint(input);
            string executable = Path.Combine(directory, name + ".exe");
            string launcher = Path.Combine(directory, name + ".js");
            InstallFile(input, executable);
            InstallFile(script, launcher);
            return launcher;
        }
    }

    private static void InstallFile(Stream input, string target) {
        string expected = Fingerprint(input);
        if (!File.Exists(target)) {
            string temporary = Path.Combine(Path.GetDirectoryName(target), Guid.NewGuid().ToString("N") + ".tmp");
            var security = new FileSecurity();
            SetPermissions(security, InheritanceFlags.None);
            try {
                using (var output = new FileStream(temporary, FileMode.CreateNew, FileSystemRights.WriteData,
                       FileShare.None, 4096, FileOptions.None, security))
                    input.CopyTo(output);
                try { File.Move(temporary, target); }
                catch (IOException) { if (!File.Exists(target)) throw; }
            } finally { File.Delete(temporary); }
        }
        var file = new FileInfo(target);
        CheckProtection(file.Attributes, file.GetAccessControl(Sections));
        using (var inputCopy = File.OpenRead(target)) {
            if (Fingerprint(inputCopy) != expected)
                throw new IOException("Файл BloxTUNGuard для автозапуска повреждён.");
        }
    }

    private static string Fingerprint(Stream input) {
        using (SHA256 hash = SHA256.Create()) {
            string fingerprint = BitConverter.ToString(hash.ComputeHash(input)).Replace("-", "");
            input.Position = 0;
            return fingerprint;
        }
    }

    private static void SetPermissions(FileSystemSecurity security, InheritanceFlags inheritance) {
        security.SetOwner(Administrators);
        security.SetAccessRuleProtection(true, false);
        security.AddAccessRule(new FileSystemAccessRule(
            System, FileSystemRights.FullControl, inheritance, PropagationFlags.None, AccessControlType.Allow));
        security.AddAccessRule(new FileSystemAccessRule(
            Administrators, FileSystemRights.FullControl, inheritance, PropagationFlags.None, AccessControlType.Allow));
        security.AddAccessRule(new FileSystemAccessRule(
            Users, FileSystemRights.ReadAndExecute, inheritance, PropagationFlags.None, AccessControlType.Allow));
    }

    private static void CheckProtection(FileAttributes attributes, FileSystemSecurity security) {
        IdentityReference owner = security.GetOwner(typeof(SecurityIdentifier));
        if ((attributes & FileAttributes.ReparsePoint) != 0 || (!Administrators.Equals(owner) && !System.Equals(owner)))
            throw new UnauthorizedAccessException("Расположение файла автозапуска не защищено.");
        foreach (FileSystemAccessRule rule in security.GetAccessRules(true, true, typeof(SecurityIdentifier))) {
            if (rule.AccessControlType == AccessControlType.Allow &&
                (rule.FileSystemRights & WriteRights) != 0 &&
                !Administrators.Equals(rule.IdentityReference) && !System.Equals(rule.IdentityReference))
                throw new UnauthorizedAccessException("Папка автозапуска допускает запись без прав администратора.");
        }
    }
}
