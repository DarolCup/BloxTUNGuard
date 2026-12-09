param([string[]]$GuardDomains, [string]$SystemModules)
$ErrorActionPreference = 'Stop'
foreach ($module in @('NetAdapter', 'NetTCPIP', 'NetSecurity', 'DnsClient', 'Appx')) {
    Import-Module -Name (Join-Path $SystemModules "$module/$module.psd1") -ErrorAction Stop
}
$ruleGroup = 'RbxGuard-963bb934'
$gamePattern = '^(RobloxPlayer(Beta|Launcher|Installer)?|RobloxStudio(Beta|LauncherBeta|Installer)?|RobloxCrashHandler|Roblox|Windows10Universal)\.exe$'
$script:signature = $null

function Test-TunnelDriver([string]$driver) {
    $driver -match '^(wintun|wireguard(nt)?|ovpn-dco|tap0901|tap-windows6)\.sys$'
}

function Test-RobloxExecutable([string]$name) {
    $name -match $gamePattern
}

function Get-TunnelAdapter($adapters = (Get-NetAdapter), [string]$preferred = '') {
    try {
        $route = Find-NetRoute -RemoteIPAddress '1.1.1.1' |
            Where-Object DestinationPrefix | Select-Object -First 1
    } catch { return }
    $adapters | Where-Object {
        $_.Status -eq 'Up' -and $_.ifIndex -eq $route.InterfaceIndex -and
        (($_.Name -eq $preferred -and $preferred -and !$_.HardwareInterface) -or (!$preferred -and (Test-TunnelDriver $_.DriverFileName)))
    } | Select-Object -First 1
}

function Get-RobloxProcesses {
    foreach ($process in @(Get-Process -Name Roblox*,Windows10Universal -ErrorAction Ignore)) {
        if ($process.ProcessName -eq 'Windows10Universal' -and $process.Path -notmatch 'Roblox') { continue }
        if (Test-RobloxExecutable ($process.ProcessName + '.exe')) { $process }
    }
}

function Get-RobloxPrograms($processes) {
    $paths = @(
        (Join-Path $env:LOCALAPPDATA 'Roblox'),
        (Join-Path ([Environment]::GetFolderPath('ProgramFilesX86')) 'Roblox'),
        (Join-Path $env:ProgramFiles 'Roblox')
    )
    $found = foreach ($path in $paths) {
        if (Test-Path -LiteralPath $path) {
            Get-ChildItem -LiteralPath $path -Filter '*.exe' -File -Recurse -ErrorAction Ignore |
                Where-Object { Test-RobloxExecutable $_.Name } | Select-Object -ExpandProperty FullName
        }
    }
    @($found; foreach ($process in $processes) { $process.Path }) |
        Where-Object { $_ -and (Test-Path -LiteralPath $_ -PathType Leaf) } | Sort-Object -Unique
}

function Get-RobloxPackages {
    foreach ($package in @(Get-AppxPackage -Name '*Roblox*')) {
        [RbxGuard.PackageSid]::Get($package.PackageFamilyName)
    }
}

function Get-RuleId([string]$value) {
    $hash = [Security.Cryptography.SHA256]::Create()
    try {
        $bytes = [Text.Encoding]::UTF8.GetBytes($value.ToLowerInvariant())
        'RbxGuard-' + ([BitConverter]::ToString($hash.ComputeHash($bytes))).Replace('-', '')
    } finally { $hash.Dispose() }
}

function Sync-GameRules($programs, $packages, $interfaces, [bool]$connected) {
    $existing = @{}
    Get-NetFirewallRule -Group $ruleGroup -ErrorAction Ignore | ForEach-Object {
        $existing[$_.Name] = $_
    }
    $wanted = @{}
    $scope = @{}
    if ($connected -and $interfaces) { $scope.InterfaceAlias = $interfaces }
    foreach ($kind in @('Program', 'Package')) {
        $values = if ($kind -eq 'Program') { $programs } else { $packages }
        foreach ($value in $values) {
            $id = Get-RuleId ($kind + '|' + $value + '|' + ($interfaces -join '|') + '|' + $connected)
            $wanted[$id] = $true
            if (!$existing.ContainsKey($id)) {
                $subject = @{ $kind = $value }
                New-NetFirewallRule -Name $id -DisplayName 'BloxTUNGuard — Roblox' -Group $ruleGroup -Direction Outbound -Action Block -Profile Any @scope @subject | Out-Null
            }
        }
    }
    foreach ($name in $existing.Keys) {
        if (!$wanted.ContainsKey($name)) { Remove-NetFirewallRule -InputObject $existing[$name] }
    }
}

function Set-DnsBlock([bool]$blocked) {
    $rules = @(Get-DnsClientNrptRule | Where-Object DisplayName -eq $ruleGroup)
    if ($blocked -and !$rules) {
        $namespaces = @($GuardDomains | ForEach-Object { $_; ".$_" })
        Add-DnsClientNrptRule -DisplayName $ruleGroup -Namespace $namespaces -NameServers '127.0.0.1' -Comment 'Created by BloxTUNGuard'
        Clear-DnsClientCache
    }
    if (!$blocked -and $rules) {
        foreach ($rule in $rules) { Remove-DnsClientNrptRule -Name $rule.Name -Force }
        Clear-DnsClientCache
    }
}

function Protect-RbxGuardDns { Set-DnsBlock $true }

function Disable-RbxGuard {
    $script:signature = $null
    try { Set-DnsBlock $false }
    finally {
        Get-NetFirewallRule -Group $ruleGroup -ErrorAction Ignore | Remove-NetFirewallRule
    }
}

function Update-RbxGuard {
    $adapters = @(Get-NetAdapter)
    $tunnel = Get-TunnelAdapter $adapters ''
    $processes = @(Get-RobloxProcesses)
    $gameStopped = $false
    if (!$tunnel) {
        $stopped = @($processes | Stop-Process -Force -PassThru -ErrorAction Ignore)
        $gameStopped = $stopped.Count -gt 0
        Set-DnsBlock $true
    }
    $programs = @(Get-RobloxPrograms $processes)
    $packages = @(Get-RobloxPackages)
    $interfaces = @()
    if ($tunnel) {
        $interfaces = @($adapters | Where-Object ifIndex -ne $tunnel.ifIndex |
            Select-Object -ExpandProperty Name | Sort-Object -Unique)
    }
    $next = "$($tunnel.Name)|$($programs -join '|')|$($packages -join '|')|$($interfaces -join '|')"
    if ($next -ne $script:signature) {
        Sync-GameRules $programs $packages $interfaces ([bool]$tunnel)
        if ($tunnel) { Set-DnsBlock $false }
        $script:signature = $next
    }
    [pscustomobject]@{ Index = [int]$tunnel.ifIndex; Name = [string]$tunnel.Name; GameStopped = $gameStopped }
}


function Get-RbxGuardChecks {
    $dns = @(Get-DnsClientNrptRule | Where-Object DisplayName -eq $ruleGroup).Count -gt 0
    $games = @(Get-RobloxPrograms @(Get-RobloxProcesses)).Count + @(Get-RobloxPackages).Count
    $rules = @(Get-NetFirewallRule -PolicyStore ActiveStore -Group $ruleGroup -ErrorAction Ignore |
        Where-Object { $_.Enabled -eq 'True' -and $_.Action -eq 'Block' }).Count
    $firewall = @(Get-NetFirewallProfile -PolicyStore ActiveStore | Where-Object Enabled -eq 'False').Count -eq 0
    [pscustomobject]@{ Dns = $dns; Games = $games; Rules = $rules; Firewall = $firewall }
}
