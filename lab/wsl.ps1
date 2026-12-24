# E2 on Windows, second machine: Linux inside WSL 1 and WSL 2. WSL 2 goes past the normal filters of Windows, so two
# ways to close it are tried: a rule of the "Hyper-V firewall", and a spare route to nowhere behind the tunnel.
. "$PSScriptRoot\common.ps1"

$jobs = @()
foreach ($part in 'block', 'marker') {
    $jobs += Start-Job { param($s, $l, $p) dotnet publish "$s\$p" -c Release -o "$l\$p" 2>&1 | Out-String } -ArgumentList $Source, $Lab, $part
}
$jobs += Start-Job { param($s, $l) $env:GOOS = 'linux'; $env:CGO_ENABLED = '0'; Set-Location "$s\wslmarker"; go build -o "$l\wslmarker" . 2>&1 | Out-String; python rootfs.py "$l\wslmarker" "$l\rootfs.tar" 2>&1 | Out-String } -ArgumentList $Source, $Lab
Get-Programs
$jobs | Wait-Job -Timeout 240 | Out-Null
$jobs | Receive-Job 2>&1 | Out-String | Write-Host
if (-not (Test-Path $Block)) { Say 'the block program was not built'; 'not built' | Set-Content "$Out\result.md"; exit 0 }
Copy-Item "$Lab\marker\marker.exe" "$Lab\marker\page-direct.exe"
Write-Torrc 'direct'
$machine = Get-Machine
$allow = (Find-RunnerPrograms | ForEach-Object { "--lab-program $(Quote $_)" }) -join ' '
$let = "--program $Core\sing-box.exe $allow"
foreach ($version in 1, 2) { Say "import WSL $version`: $((Run wsl.exe "--import lab$version $Lab\wsl$version $Lab\rootfs.tar --version $version" 120).Text)" }

$dog = Start-Process $Block 'watchdog --after 840' -WindowStyle Hidden -PassThru -RedirectStandardOutput "$Lab\logs\watchdog.log"
# The spare routes need their own watchdog.
$routeDog = Start-Process powershell.exe "-NoProfile -Command Start-Sleep 840; Get-NetRoute -InterfaceIndex 1 -DestinationPrefix 0.0.0.0/1,128.0.0.0/1 | Remove-NetRoute -Confirm:`$false" -WindowStyle Hidden -PassThru
$owners = Start-Process "$Lab\marker\marker.exe" "owners --log $Lab\logs\owners.log --seconds 900" -WindowStyle Hidden -PassThru

# ---- containers: is there an image on this machine at all?
try { Start-Service docker -ErrorAction Stop; Say "docker images: $((Run docker.exe 'images --format "{{.Repository}}:{{.Tag}}"' 30).Text)" } catch { Say "docker: $($_.Exception.Message)" }

# ---- the Hyper-V firewall as this machine has it
Say "creators: $((Get-NetFirewallHyperVVMCreator -ErrorAction SilentlyContinue | ForEach-Object { "$($_.VMCreatorId) $($_.FriendlyName)" }) -join '; ')"
Say "settings: $((Get-NetFirewallHyperVVMSetting -PolicyStore ActiveStore -ErrorAction SilentlyContinue | ForEach-Object { "$($_.Name) enabled=$($_.Enabled) out=$($_.DefaultOutboundAction) in=$($_.DefaultInboundAction)" }) -join '; ')"
Say "rules: $(@(Get-NetFirewallHyperVRule -PolicyStore ActiveStore -ErrorAction SilentlyContinue).Count)"

function Set-MachineRule([bool]$on) {
    # ActiveStore: gone after a restart of Windows, like the filters of the block. PersistentStore only if Windows refuses that.
    foreach ($store in 'ActiveStore', 'PersistentStore') {
        $watch = [Diagnostics.Stopwatch]::StartNew()
        try {
            if ($on) { New-NetFirewallHyperVRule -Name 'OnionHop-block-virtual-machines' -DisplayName 'OnionHop: virtual machines closed' -Direction Outbound -Action Block -Enabled True -PolicyStore $store -ErrorAction Stop | Out-Null }
            else { Get-NetFirewallHyperVRule -PolicyStore $store -Name 'OnionHop-block-virtual-machines' -ErrorAction Stop | Remove-NetFirewallHyperVRule -ErrorAction Stop }
            Say "rule for virtual machines on=$on in $store after $($watch.ElapsedMilliseconds) ms"
            return
        } catch { Say "rule for virtual machines on=$on in $store failed: $($_.Exception.Message)" }
    }
}
function Set-SpareRoute([bool]$on) {
    foreach ($half in '0.0.0.0/1', '128.0.0.0/1') {
        try {
            if ($on) { New-NetRoute -DestinationPrefix $half -InterfaceIndex 1 -NextHop '0.0.0.0' -RouteMetric 1 -PolicyStore ActiveStore -ErrorAction Stop | Out-Null }
            else { Remove-NetRoute -DestinationPrefix $half -InterfaceIndex 1 -Confirm:$false -ErrorAction Stop }
        } catch { Say "spare route $half on=$on`: $($_.Exception.Message)" }
    }
    Say "spare route on=$on"
}

Save-Filters 'plain'
Set-MachineRule $true
Save-Filters 'machine-rule'
Set-MachineRule $false
Say "what the rule adds to the filter engine: $((Run python.exe "`"$Source\filters.py`" $Lab\logs\filters-plain.xml $Lab\logs\filters-machine-rule.xml" 60).Text)"
Start-Capture

$script:Reached = @{}
# Runs the marker inside Linux. After 4 seconds it may do something, and the time after that is counted on its own.
function Try-Linux([string]$phase, [string]$which, [int]$seconds = 6, [scriptblock]$midway = $null, [string]$after = '') {
    Phase $phase
    $distribution = if ($which -eq 'WSL 1') { 'lab1' } else { 'lab2' }
    $process = Start-Process wsl.exe "-d $distribution --exec /marker $seconds 203.0.113.77 -" -WindowStyle Hidden -PassThru -RedirectStandardOutput "$Lab\logs\linux.txt" -RedirectStandardError "$Lab\logs\linux.err"
    if ($midway) { Start-Sleep 5; Phase "(changing) $after"; & $midway; Phase $after 0 $true }
    if (-not $process.WaitForExit(($seconds + 25) * 1000)) { Stop-Process -Id $process.Id -Force; Say 'the Linux side did not end' }
    $text = (Get-Content "$Lab\logs\linux.txt", "$Lab\logs\linux.err" -Raw -ErrorAction SilentlyContinue) -join "`n" -replace "`0", ''
    $script:Reached[$(if ($after) { $after } else { $phase })] = $text -match 'reached-the-internet=1'
    Say (($text -split "`r?`n" | Where-Object { $_ -match '^(dns|tcp|sent|wsl:)' }) -join ' | ')
}
$kill = { Stop-Process -Id $script:Tunnel.Id -Force }

Try-Linux 'WSL 1: no block' 'WSL 1'
Try-Linux 'WSL 2: no block' 'WSL 2'
[void](Block "on $let")
Try-Linux 'WSL 1: block' 'WSL 1'
Try-Linux 'WSL 2: block' 'WSL 2'
Set-MachineRule $true
Try-Linux 'WSL 2: block and Hyper-V rule' 'WSL 2'
Set-MachineRule $false

Phase '(tunnel starts)'
[void](Start-Tunnel 'on' 'gvisor' 1)
[void](Block "on $let --adapter OnionHop")
$tor = Start-Process "$Core\tor\tor.exe" "-f $Lab\data\direct.torrc" -WindowStyle Hidden -PassThru
for ($i = 0; $i -lt 90 -and (Get-Bootstrap 'direct') -lt 100; $i++) { Start-Sleep 1 }
Say "Tor direct: $(Get-Bootstrap 'direct') %"
Try-Linux 'WSL 1: block and tunnel' 'WSL 1'
Try-Linux 'WSL 2: block and tunnel' 'WSL 2'
Try-Linux 'WSL 2: tunnel runs' 'WSL 2' 13 $kill 'WSL 2: tunnel killed, block only'

Phase '(tunnel starts with split routes, spare route behind it)'
[void](Start-Tunnel 'on' 'gvisor' 2 'split')
Set-SpareRoute $true
Start-Sleep 3
Try-Linux 'WSL 2: tunnel and spare route' 'WSL 2'
Try-Linux 'WSL 2: tunnel and spare route run' 'WSL 2' 13 $kill 'WSL 2: tunnel killed, spare route behind it'
Phase '(spare route goes, tunnel comes)'
Set-SpareRoute $false
[void](Start-Tunnel 'on' 'gvisor' 3)
Set-MachineRule $true
Try-Linux 'WSL 2: tunnel and Hyper-V rule' 'WSL 2'
Set-MachineRule $false
Phase '(mirrored mode is set)'
[IO.File]::WriteAllText("$env:USERPROFILE\.wslconfig", "[wsl2]`nnetworkingMode=mirrored`n")
[void](Run wsl.exe '--shutdown' 60)
Try-Linux 'WSL 2 mirrored: block and tunnel' 'WSL 2'
Phase '(tunnel ends)'
& $kill
[void](Block "on $let")
Try-Linux 'WSL 2 mirrored: block' 'WSL 2'
[void](Block 'off')
Try-Linux 'WSL 2 mirrored: no block' 'WSL 2'
Phase 'end'
[void](Run wsl.exe '--shutdown' 60)
Remove-Item "$env:USERPROFILE\.wslconfig" -ErrorAction SilentlyContinue

Stop-Process -Id $tor.Id, $owners.Id -Force -ErrorAction SilentlyContinue
Stop-Capture
$capture = Read-Capture $machine
if ($capture) {
    foreach ($test in @(
            @('WSL 1: no block', 'counter test: marker seen, internet reached', $true, $true),
            @('WSL 2: no block', 'counter test: marker seen, internet reached', $true, $true),
            @('WSL 1: block', '0, no internet', $false, $false),
            @('WSL 2: block', '0, no internet', $false, $false),
            @('WSL 2: block and Hyper-V rule', '0, no internet', $false, $false),
            @('WSL 1: block and tunnel', '0 outside, internet through Tor', $false, $true),
            @('WSL 2: block and tunnel', '0 outside, internet through Tor', $false, $true),
            @('WSL 2: tunnel killed, block only', '0, no internet', $false, $false),
            @('WSL 2: tunnel and spare route', '0 outside, internet through Tor', $false, $true),
            @('WSL 2: tunnel killed, spare route behind it', '0, no internet', $false, $false),
            @('WSL 2: tunnel and Hyper-V rule', '0, no internet (the rule knows no adapters)', $false, $false),
            @('WSL 2 mirrored: no block', 'counter test: marker seen, internet reached', $true, $true),
            @('WSL 2 mirrored: block', '0, no internet', $false, $false),
            @('WSL 2 mirrored: block and tunnel', '0 outside, internet through Tor', $false, $true))) {
        $count = Counts $capture $test[0]
        Case $test[0] $test[1] "$($count.Text), internet reached: $($script:Reached[$test[0]])" (($count.Sum -gt 0) -eq $test[2] -and $script:Reached[$test[0]] -eq $test[3])
    }
}
Show-TunnelLog 1
Write-Result 'E2 on Windows: WSL'
Stop-Process -Id $dog.Id, $routeDog.Id -Force -ErrorAction SilentlyContinue
[void](Block 'off')
Say 'done'
exit 0
