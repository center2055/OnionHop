# End-to-end test of the Windows app on a throwaway runner, as Administrator: updates the last release to
# the new installer, connects for real, and checks what is left of the system proxy, the DNS rule and the
# tunnel after a crash, after a power cut and after a normal exit.
#
# In TUN mode the runner's own report to GitHub can get lost, so everything is also written to -Report.
#
# Usage: windows-app-test.ps1 -Setup <new installer> -CliSetup <new CLI installer> -OldSetup <installer of the last release> -Report <file>
param(
    [Parameter(Mandatory = $true)][string]$Setup,
    [Parameter(Mandatory = $true)][string]$CliSetup,
    [Parameter(Mandatory = $true)][string]$OldSetup,
    [Parameter(Mandatory = $true)][string]$Report
)

$ErrorActionPreference = 'Stop'
$app = Join-Path $env:LOCALAPPDATA 'Programs\OnionHop V3\OnionHopV3.exe'
$settings = Join-Path $env:APPDATA 'OnionHop\settings.json'
$cleanupTask = 'OnionHop DNS Cleanup'
$script:failed = 0

function Say([string]$message) {
    Write-Host $message
    Add-Content -Path $Report -Value "$((Get-Date).ToString('HH:mm:ss')) $message"
}
function Ok([string]$message) { Say "ok    $message" }
function Check([bool]$right, [string]$message, [string]$detail = '') {
    if ($right) { Ok $message; return }
    $script:failed++
    Say "::error::NOT: $message $detail"
}

# Waits until the check is true. Says so while it waits, so a stuck run shows where it is.
function Wait-Until([scriptblock]$check, [int]$seconds) {
    $end = (Get-Date).AddSeconds($seconds)
    while ((Get-Date) -lt $end) {
        if (& $check) { return $true }
        Start-Sleep -Seconds 3
    }
    return [bool](& $check)
}

# The app, and Tor and the tunnel, which run from its data folder.
function Our-Processes {
    $folders = "$(Split-Path $app)\", (Join-Path $env:LOCALAPPDATA 'OnionHop\')
    return @(Get-Process | Where-Object { $path = $_.Path; $path -and ($folders | Where-Object { $path.StartsWith($_, [StringComparison]::OrdinalIgnoreCase) }) })
}

# Every program that belongs to a tunnel or to Tor, wherever it was started from.
function Show-Programs([string]$when) {
    $list = @(Get-CimInstance Win32_Process | Where-Object { $_.Name -match '^(OnionHop|sing-box|xray|tor|lyrebird|snowflake|webtunnel|conjure)' } |
        ForEach-Object { "$($_.Name) $($_.ProcessId), parent $($_.ParentProcessId), since $($_.CreationDate.ToString('HH:mm:ss')), $(if ($_.ExecutablePath) { Split-Path $_.ExecutablePath } else { 'folder unknown' })" })
    Say "      programs $when`: $(if ($list) { "`n        " + ($list -join "`n        ") } else { 'none' })"
}

function Install([string]$file) {
    $process = Start-Process -FilePath $file -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART' -PassThru -Wait
    if ($process.ExitCode -ne 0) { throw "$(Split-Path $file -Leaf) ended with $($process.ExitCode)" }
}

function Uninstall([string]$folder) {
    $file = Get-ChildItem $folder -Filter 'unins*.exe' | Select-Object -First 1
    Start-Process -FilePath $file.FullName -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES' -Wait
    # It finishes from a copy of itself, shortly after it returns.
    return (Wait-Until { -not (Get-ChildItem $folder -Filter 'OnionHopV3*.exe' -ErrorAction SilentlyContinue) } 60)
}

function Start-App { Start-Process -FilePath $app -WorkingDirectory (Split-Path $app) }

function Quit-App {
    Start-Process -FilePath $app -ArgumentList '--shutdown-existing' -Wait
    return (Wait-Until { (Our-Processes).Count -eq 0 } 60)
}

# Everything at once and without a word, as when the power goes.
function Cut-Power { Our-Processes | Stop-Process -Force -ErrorAction SilentlyContinue; Start-Sleep -Seconds 2 }

function Change-Settings([hashtable]$values) {
    $json = if (Test-Path $settings) { Get-Content $settings -Raw | ConvertFrom-Json } else { [pscustomobject]@{} }
    foreach ($key in $values.Keys) { $json | Add-Member -NotePropertyName $key -NotePropertyValue $values[$key] -Force }
    New-Item -ItemType Directory -Force (Split-Path $settings) | Out-Null
    [IO.File]::WriteAllText($settings, ($json | ConvertTo-Json -Depth 30))
}

function Setting([string]$name) { return (Get-Content $settings -Raw | ConvertFrom-Json).$name }

function Proxy {
    $key = Get-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Internet Settings'
    if ($key.ProxyEnable -eq 1) { return "$($key.ProxyServer)" }
    return ''
}

function Rules { return (@(Get-DnsClientNrptRule | Where-Object Comment -eq 'OnionHopV3-OnionDnsProxy' | ForEach-Object { $_.Namespace }) | Sort-Object) -join ' ' }
function Has-CleanupTask { return [bool](Get-ScheduledTask -TaskName $cleanupTask -ErrorAction SilentlyContinue) }
function Names-Work { Clear-DnsClientCache; return [bool](Resolve-DnsName 'www.debian.org' -Type A -DnsOnly -QuickTimeout -ErrorAction SilentlyContinue) }

# 'tor', 'direct' or 'nothing'. Windows PowerShell uses the system proxy, as browsers do; curl never does.
function Way-Of([string]$program) {
    if ($program -eq 'system proxy') {
        $out = & powershell.exe -NoProfile -Command "[Net.ServicePointManager]::SecurityProtocol = 'Tls12'; try { (Invoke-WebRequest -UseBasicParsing -TimeoutSec 40 https://check.torproject.org/api/ip).Content } catch { 'failed' }"
    } else {
        $out = & $program --silent --max-time 40 https://check.torproject.org/api/ip 2>&1
    }
    if ("$out" -match '"IsTor":\s*true') { return 'tor' }
    if ("$out" -match '"IsTor":\s*false') { return 'direct' }
    return 'nothing'
}

$curl = Join-Path $env:SystemRoot 'System32\curl.exe'
Check ((Way-Of $curl) -eq 'direct') 'the runner reaches the internet directly before the test'

Say '== Update from the last release'
Install $OldSetup
Start-App
Check (Wait-Until { Get-Process OnionHopV3 -ErrorAction SilentlyContinue | Where-Object MainWindowHandle } 90) 'the last release starts'
Start-Sleep -Seconds 15
Check (Quit-App) 'the last release ends when asked to'
Check (Test-Path $settings) 'the last release saves its settings'
Say "saved by the last release: system proxy '$(Setting 'SystemProxyEnabledByDefault')', DNS leak protection '$(Setting 'DnsLeakProtectionEnabled')'"
Change-Settings @{ SystemProxyEnabledByDefault = $false; DnsLeakProtectionEnabled = $true; AutoConnect = $true }
Start-App
Check (Wait-Until { Get-Process tor -ErrorAction SilentlyContinue } 120) 'the last release connects'
Install $Setup
Check ((Our-Processes).Count -eq 0) 'the installer closes the last release'
Start-App
Check (Wait-Until { Proxy } 300) 'after the update OnionHop connects and sets the system proxy'
Check ((Way-Of 'system proxy') -eq 'tor') 'a program that uses the system proxy goes through Tor'
Check ((Rules) -notmatch '(^| )\.( |$)') 'the update does not send all name lookups to Tor' "(rules: '$(Rules)')"
Check (Names-Work) 'names are found while connected'
Check (Quit-App) 'OnionHop ends when asked to'
Check (-not (Proxy)) 'the system proxy is off after a normal exit' "('$(Proxy)')"
Check ((Setting 'SystemProxyEnabledByDefault') -eq $true) 'the system proxy stays switched on in the settings'
Check ((Setting 'DnsLeakProtectionEnabled') -eq $false) 'DNS leak protection was switched off once'

Say '== New installation, power cut while connected'
Remove-Item (Split-Path $settings) -Recurse -Force
Change-Settings @{ AutoConnect = $true }
Start-App
Check (Wait-Until { (Proxy) -and (Rules) -match '(^| )\.( |$)' } 300) 'a new installation sets the system proxy and the DNS rule' "(proxy '$(Proxy)', rules '$(Rules)')"
Check ((Way-Of 'system proxy') -eq 'tor') 'a program that uses the system proxy goes through Tor'
Check (Wait-Until { Names-Work } 60) 'names are found through Tor'
Check (Has-CleanupTask) 'the task that cleans up after a power cut is there'
Cut-Power
Check ([bool](Rules)) 'the DNS rule is still there right after the power cut (or this test proves nothing)'
Start-ScheduledTask -TaskName $cleanupTask
Check (Wait-Until { -not (Rules) } 90) 'the task removes the DNS rule' "(rules: '$(Rules)')"
Check (Wait-Until { -not (Has-CleanupTask) } 60) 'the task removes itself'
Check (Wait-Until { Names-Work } 60) 'names are found again without OnionHop'
Check ([bool](Proxy)) 'the system proxy is still there right after the power cut (or this test proves nothing)'
Change-Settings @{ AutoConnect = $false }
Start-App
Check (Wait-Until { -not (Proxy) } 90) 'the next start clears the system proxy that was left' "('$(Proxy)')"
Check (Quit-App) 'OnionHop ends when asked to'

Say '== Update while connected'
Change-Settings @{ AutoConnect = $true }
Start-App
Check (Wait-Until { (Proxy) -and (Rules) -match '(^| )\.( |$)' } 300) 'OnionHop connects'
Install $Setup
Check ((Our-Processes).Count -eq 0) 'the installer closes OnionHop'
Check (-not (Proxy) -and -not (Rules) -and -not (Has-CleanupTask)) 'the system proxy and the DNS rule are gone after the update' "(proxy '$(Proxy)', rules '$(Rules)', task $(Has-CleanupTask))"
Check (Names-Work) 'names are found after the update'

Say '== Normal exit with DNS leak protection'
Change-Settings @{ AutoConnect = $true }
Start-App
Check (Wait-Until { (Proxy) -and (Rules) -match '(^| )\.( |$)' } 300) 'OnionHop connects again'
Check (Quit-App) 'OnionHop ends when asked to while connected'
Check (Wait-Until { -not (Rules) -and -not (Has-CleanupTask) } 30) 'the DNS rule and its task are gone' "(rules: '$(Rules)')"
Check (-not (Proxy)) 'the system proxy is off'
Check (Names-Work) 'names are found again'

Say '== TUN mode and split tunneling'
$lab = New-Item -ItemType Directory -Force (Join-Path $env:RUNNER_TEMP 'Lab Apps')
$direct = Join-Path $lab 'Lab Direct App.exe'
Copy-Item $curl $direct
# The runner's own programs go around Tor too, or GitHub loses sight of this computer.
Change-Settings @{
    SelectedConnectionMode = 'TUN/VPN Mode (Admin)'
    UseHybridRouting = $true
    HybridRouteAllWebTraffic = $true
    HybridBypassApps = "lab direct app.exe`nRunner.Listener.exe`nRunner.Worker.exe"
}

function Tunnel-Is-Gone([string]$after) {
    $back = Wait-Until { (Way-Of $curl) -eq 'direct' } 60
    Check $back "the internet works directly $after"
    if ($back) { return }
    Show-Programs $after
    # So that the next check starts with a clean computer.
    Get-Process sing-box, xray -ErrorAction SilentlyContinue | Stop-Process -Force
    Say "      after ending the tunnel by hand: $(Way-Of $curl)"
}

Start-App
Check (Wait-Until { (Way-Of $curl) -eq 'tor' } 300) 'in TUN mode a program that knows no proxy goes through Tor'
Check ((Way-Of $direct) -eq 'direct') 'an app with spaces in its name bypasses Tor when it is chosen' "($(Way-Of $direct))"
Start-Sleep -Seconds 40
Show-Programs 'while connected'
Check (Quit-App) 'OnionHop ends when asked to in TUN mode'
Tunnel-Is-Gone 'after a normal exit in TUN mode'

Start-App
Check (Wait-Until { (Way-Of $curl) -eq 'tor' } 300) 'OnionHop connects again in TUN mode'
Check (Quit-App) 'OnionHop ends when asked to right after the tunnel has started'
Tunnel-Is-Gone 'after an exit right after the tunnel has started'

Start-App
Check (Wait-Until { Get-Process sing-box -ErrorAction SilentlyContinue } 300) 'the tunnel starts'
Check (Quit-App) 'OnionHop ends when asked to while it connects'
Tunnel-Is-Gone 'after an exit while OnionHop connects'

Start-App
Check (Wait-Until { (Way-Of $curl) -eq 'tor' } 300) 'OnionHop connects once more'
Start-Sleep -Seconds 40
Get-Process OnionHopV3 -ErrorAction SilentlyContinue | Stop-Process -Force
Tunnel-Is-Gone 'after a crash of the app in TUN mode'

# The kill switch does not exist with split tunneling, so a value that is still saved must not count.
Change-Settings @{ KillSwitchEnabled = $true }
Start-App
Check (Wait-Until { (Way-Of $curl) -eq 'tor' } 300) 'OnionHop connects with split tunneling and a saved kill switch'
Start-Sleep -Seconds 20
Get-Process OnionHopV3 -ErrorAction SilentlyContinue | Stop-Process -Force
Tunnel-Is-Gone 'after a crash with split tunneling and a saved kill switch'

Say '== Kill switch'
function Has-Block { return [bool](Get-NetFirewallRule -DisplayName 'OnionHop KillSwitch Emergency Block' -ErrorAction SilentlyContinue) }
Change-Settings @{ UseHybridRouting = $false }
Start-App
Check (Wait-Until { (Way-Of $curl) -eq 'tor' } 300) 'OnionHop connects with the kill switch'
Start-Sleep -Seconds 20
Get-Process OnionHopV3 -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Seconds 5
Check ((Way-Of $curl) -eq 'nothing') 'nothing gets out after a crash' "($(Way-Of $curl))"
Change-Settings @{ AutoConnect = $false }
Start-App
Check (Wait-Until { Has-Block } 60) 'OnionHop puts the block of the kill switch in place when it is opened'
Check (Wait-Until { -not (Get-Process sing-box -ErrorAction SilentlyContinue) } 30) 'and ends the tunnel that was left'
Check ((Way-Of $curl) -eq 'nothing') 'still nothing gets out' "($(Way-Of $curl))"
Check (Quit-App) 'OnionHop ends when asked to'
Change-Settings @{ AutoConnect = $true }
Start-App
Check (Wait-Until { (Way-Of $curl) -eq 'tor' } 300) 'connecting again lifts the block'
Check (Quit-App) 'OnionHop ends when asked to'
Check (-not (Has-Block)) 'no block is left'
Tunnel-Is-Gone 'after the kill switch'

Say '== Uninstall after a crash'
Change-Settings @{ AutoConnect = $true; KillSwitchEnabled = $false; SelectedConnectionMode = 'Proxy Mode (Recommended)' }
Start-App
Check (Wait-Until { (Proxy) -and (Rules) -match '(^| )\.( |$)' } 300) 'OnionHop connects in Proxy Mode again'
Cut-Power
Check ((Proxy) -and (Rules)) 'the system proxy and the DNS rule are left after the crash (or this test proves nothing)'
Check (Uninstall (Split-Path $app)) 'the uninstaller removes the app'
Check (-not (Proxy) -and -not (Rules) -and -not (Has-CleanupTask)) 'nothing of OnionHop is left in the settings of Windows' "(proxy '$(Proxy)', rules '$(Rules)', task $(Has-CleanupTask))"
Check (Names-Work) 'names are found after uninstalling'

Say '== Uninstall while connected in TUN mode'
Install $Setup
Change-Settings @{ SelectedConnectionMode = 'TUN/VPN Mode (Admin)'; UseHybridRouting = $true }
Start-App
Check (Wait-Until { (Way-Of $curl) -eq 'tor' } 300) 'OnionHop connects after installing again'
Check (Uninstall (Split-Path $app)) 'the uninstaller closes and removes the app'
Check ((Our-Processes).Count -eq 0) 'Tor and the tunnel have ended'
Tunnel-Is-Gone 'after uninstalling'
Check (-not (Proxy) -and -not (Rules) -and -not (Has-CleanupTask)) 'nothing of OnionHop is left in the settings of Windows' "(proxy '$(Proxy)', rules '$(Rules)', task $(Has-CleanupTask))"

Say '== Uninstall with Tor-only mode on'
$cliFolder = Join-Path $env:LOCALAPPDATA 'Programs\OnionHop CLI'
$cli = Join-Path $cliFolder 'OnionHopV3.Cli.exe'
$runnerGroup = 'CI runner (test only)'
function Outbound { return (Get-NetFirewallProfile -PolicyStore PersistentStore | Sort-Object Name | ForEach-Object { "$($_.Name)=$($_.DefaultOutboundAction)" }) -join ' ' }
function Tor-Only-On {
    & $cli tor-only on | Out-Null
    # The mode turned off the exceptions of all other programs, and the runner's own is one of them.
    foreach ($program in @(Get-Process Runner.Listener, Runner.Worker -ErrorAction SilentlyContinue | ForEach-Object Path | Sort-Object -Unique)) {
        New-NetFirewallRule -Group $runnerGroup -DisplayName "CI runner: $(Split-Path $program -Leaf)" -Direction Outbound -Action Allow -Program $program | Out-Null
    }
    Check ((Outbound) -eq 'Domain=Block Private=Block Public=Block') 'Tor-only mode is on' "($(Outbound))"
}
$before = Outbound
# In this order: the mode is off while they are installed, as for everyone who turns it on later.
Install $Setup
Install $CliSetup
Tor-Only-On
Check (Uninstall (Split-Path $app)) 'the uninstaller removes the app'
Check ((Outbound) -eq $before) 'uninstalling the app turns Tor-only mode off' "($(Outbound))"
Tor-Only-On
Check (Uninstall $cliFolder) 'the uninstaller removes the command line version'
Check ((Outbound) -eq $before) 'uninstalling the command line version turns Tor-only mode off' "($(Outbound))"
Check ((Way-Of $curl) -eq 'direct') 'the internet works directly at the end'
Get-NetFirewallRule -Group $runnerGroup -ErrorAction SilentlyContinue | Remove-NetFirewallRule
Show-Programs 'at the end'

Say "$($script:failed) checks failed"
exit $(if ($script:failed) { 1 } else { 0 })
