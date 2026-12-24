# End-to-end test of the Windows app on a throwaway runner, as Administrator: updates the last release to
# the new installer, connects for real, and checks what is left of the system proxy, the DNS rule and the
# tunnel after a crash, after a power cut and after a normal exit.
#
# Usage: windows-app-test.ps1 -Setup <new installer> -OldSetup <installer of the last release>
param(
    [Parameter(Mandatory = $true)][string]$Setup,
    [Parameter(Mandatory = $true)][string]$OldSetup
)

$ErrorActionPreference = 'Stop'
$app = Join-Path $env:LOCALAPPDATA 'Programs\OnionHop V3\OnionHopV3.exe'
$settings = Join-Path $env:APPDATA 'OnionHop\settings.json'
$cleanupTask = 'OnionHop DNS Cleanup'
$script:failed = 0

function Ok([string]$message) { Write-Host "ok    $message" }
function Check([bool]$right, [string]$message, [string]$detail = '') {
    if ($right) { Ok $message; return }
    $script:failed++
    Write-Host "::error::NOT: $message $detail"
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

function Our-Processes {
    $folder = Split-Path $app
    return @(Get-Process | Where-Object { $_.Path -and $_.Path.StartsWith($folder, [StringComparison]::OrdinalIgnoreCase) })
}

function Install([string]$file) {
    $process = Start-Process -FilePath $file -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART' -PassThru -Wait
    if ($process.ExitCode -ne 0) { throw "$(Split-Path $file -Leaf) ended with $($process.ExitCode)" }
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

Write-Host '== Update from the last release'
Install $OldSetup
Start-App
Check (Wait-Until { Test-Path $settings } 90) 'the last release starts and saves its settings'
Start-Sleep -Seconds 10
Check (Quit-App) 'the last release ends when asked to'
Write-Host "saved by the last release: system proxy '$(Setting 'SystemProxyEnabledByDefault')', DNS leak protection '$(Setting 'DnsLeakProtectionEnabled')'"
Change-Settings @{ SystemProxyEnabledByDefault = $false; DnsLeakProtectionEnabled = $true; AutoConnect = $true }
Install $Setup
Start-App
Check (Wait-Until { Proxy } 300) 'after the update OnionHop connects and sets the system proxy'
Check ((Way-Of 'system proxy') -eq 'tor') 'a program that uses the system proxy goes through Tor'
Check ((Rules) -notmatch '(^| )\.( |$)') 'the update does not send all name lookups to Tor' "(rules: '$(Rules)')"
Check (Names-Work) 'names are found while connected'
Check (Quit-App) 'OnionHop ends when asked to'
Check (-not (Proxy)) 'the system proxy is off after a normal exit' "('$(Proxy)')"
Check ((Setting 'SystemProxyEnabledByDefault') -eq $true) 'the system proxy stays switched on in the settings'
Check ((Setting 'DnsLeakProtectionEnabled') -eq $false) 'DNS leak protection was switched off once'

Write-Host '== New installation, power cut while connected'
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

Write-Host '== Normal exit with DNS leak protection'
Change-Settings @{ AutoConnect = $true }
Start-App
Check (Wait-Until { (Proxy) -and (Rules) -match '(^| )\.( |$)' } 300) 'OnionHop connects again'
Check (Quit-App) 'OnionHop ends when asked to while connected'
Check (Wait-Until { -not (Rules) -and -not (Has-CleanupTask) } 30) 'the DNS rule and its task are gone' "(rules: '$(Rules)')"
Check (-not (Proxy)) 'the system proxy is off'
Check (Names-Work) 'names are found again'

Write-Host '== TUN mode and split tunneling'
$lab = New-Item -ItemType Directory -Force (Join-Path $env:RUNNER_TEMP 'Lab Apps')
$direct = Join-Path $lab 'Lab Direct App.exe'
Copy-Item $curl $direct
# The runner's own programs go around Tor too, or GitHub loses sight of this computer.
Change-Settings @{
    SelectedConnectionMode = 'TUN/VPN Mode (Admin)'
    HybridRouteAllWebTraffic = $true
    HybridBypassApps = "lab direct app.exe`nRunner.Listener.exe`nRunner.Worker.exe"
}
Start-App
Check (Wait-Until { (Way-Of $curl) -eq 'tor' } 300) 'in TUN mode a program that knows no proxy goes through Tor'
Check ((Way-Of $direct) -eq 'direct') 'an app with spaces in its name bypasses Tor when it is chosen' "($(Way-Of $direct))"
Get-Process OnionHopV3 -ErrorAction SilentlyContinue | Stop-Process -Force
$back = Wait-Until { (Way-Of $curl) -eq 'direct' } 60
Write-Host "note  after a crash of the app in TUN mode the internet $(if ($back) { 'is back' } else { 'is NOT back' }); still running: $(((Our-Processes).ProcessName | Sort-Object -Unique) -join ', ')"
Start-App
Check (Wait-Until { (Way-Of $curl) -eq 'tor' } 300) 'the next start connects again after a crash in TUN mode'
Check (Quit-App) 'OnionHop ends when asked to in TUN mode'
Check (Wait-Until { (Way-Of $curl) -eq 'direct' } 60) 'the internet works directly after TUN mode'

Write-Host '== Uninstall'
$uninstaller = Get-ChildItem (Split-Path $app) -Filter 'unins*.exe' | Select-Object -First 1
Start-Process -FilePath $uninstaller.FullName -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES' -Wait
Check (Wait-Until { -not (Test-Path $app) } 60) 'the uninstaller removes the app'
Check (-not (Proxy) -and -not (Rules) -and -not (Has-CleanupTask)) 'nothing of OnionHop is left in the settings of Windows'

Write-Host "$($script:failed) checks failed"
exit $(if ($script:failed) { 1 } else { 0 })
