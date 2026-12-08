param([string]$Executable = (Join-Path $PSScriptRoot 'BloxTUNGuard.exe'))
$ErrorActionPreference = 'Stop'
if (!(Test-Path -LiteralPath $Executable -PathType Leaf)) { throw 'Expected one executable' }
$check = Start-Process -FilePath $Executable -ArgumentList '--self-test' -Wait -PassThru -WindowStyle Hidden
if ($check.ExitCode -ne 0) { throw "Proxy self-test failed ($($check.ExitCode))" }
'Proxy self-test passed.'
