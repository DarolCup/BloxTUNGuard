$ErrorActionPreference = 'Stop'
$csc = Join-Path $env:windir 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
$automation = (Get-ChildItem (Join-Path $env:windir 'Microsoft.NET/assembly/GAC_MSIL/System.Management.Automation') -Filter System.Management.Automation.dll -File -Recurse | Select-Object -First 1).FullName
Push-Location $PSScriptRoot
try {
    $parseErrors = $null
    [void][System.Management.Automation.Language.Parser]::ParseFile((Join-Path $PSScriptRoot 'Firewall.ps1'), [ref]$null, [ref]$parseErrors)
    if ($parseErrors) { throw ($parseErrors.Message -join ' | ') }
    & $csc /nologo /target:winexe /platform:x64 /optimize+ /win32manifest:app.manifest /resource:Firewall.ps1,RbxGuard.Firewall /resource:SafeStartup.js,BloxTUNGuard.SafeStartup /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:Microsoft.CSharp.dll "/r:$automation" /out:BloxTUNGuard.exe Tray.cs StatusWindow.cs Theme.cs Preferences.cs StartupRegistration.cs ShellTray.cs Health.cs WebGate.cs SystemProxy.cs PackageSid.cs
    if ($LASTEXITCODE) { throw 'BloxTUNGuard build failed' }
} finally { Pop-Location }
