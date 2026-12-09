// Windows Script Host. Start the managed app with trusted search paths.
var fso = new ActiveXObject("Scripting.FileSystemObject");
var shell = new ActiveXObject("WScript.Shell");
var system = fso.GetSpecialFolder(1).Path;
var windows = fso.GetSpecialFolder(0).Path;
var environment = shell.Environment("PROCESS");
var keys = [];
for (var iterator = new Enumerator(environment); !iterator.atEnd(); iterator.moveNext()) {
    var entry = String(iterator.item());
    var separator = entry.indexOf("=");
    var key = separator < 0 ? entry : entry.substring(0, separator);
    if (/^(COR_|CORECLR_|COMPLUS_|DOTNET_|APPDOMAIN_MANAGER_|DEVPATH$|PSMODULEPATH$)/i.test(key))
        keys.push(key);
}
for (var i = 0; i < keys.length; i++) environment.Remove(keys[i]);
environment("Path") = system + ";" + windows + ";" + system + "\\Wbem";
environment("ComSpec") = system + "\\cmd.exe";
environment("PSModulePath") = system + "\\WindowsPowerShell\\v1.0\\Modules";
var executable = WScript.ScriptFullName.replace(/\.js$/i, ".exe");
shell.Run('"' + executable + '" --autostart', 1, false);
