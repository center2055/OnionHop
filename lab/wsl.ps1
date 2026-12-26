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

$dogs = Start-Watchdogs 600
$owners = Start-Process "$Lab\marker\marker.exe" "owners --log $Lab\logs\owners.log --seconds 900" -WindowStyle Hidden -PassThru

# ---- containers: is there an image on this machine at all?
try { Start-Service docker -ErrorAction Stop; Say "docker images: $((Run docker.exe 'images --format "{{.Repository}}:{{.Tag}}"' 30).Text)" } catch { Say "docker: $($_.Exception.Message)" }

# ---- the Hyper-V firewall as this machine has it
Say "creators: $((Get-NetFirewallHyperVVMCreator -ErrorAction SilentlyContinue | ForEach-Object { "$($_.VMCreatorId) $($_.FriendlyName)" }) -join '; ')"
Say "settings: $((Get-NetFirewallHyperVVMSetting -PolicyStore ActiveStore -ErrorAction SilentlyContinue | ForEach-Object { "$($_.Name) enabled=$($_.Enabled) out=$($_.DefaultOutboundAction) in=$($_.DefaultInboundAction)" }) -join '; ')"
Say "rules in the Hyper-V firewall: $(@(Get-NetFirewallHyperVRule -PolicyStore ActiveStore -ErrorAction SilentlyContinue).Count)"

# A rule of the Hyper-V firewall. ActiveStore: gone after a restart of Windows, like the filters of the block.
function Set-MachineRule([string]$name, [string[]]$addresses) {
    $watch = [Diagnostics.Stopwatch]::StartNew()
    $more = @{}; if ($addresses) { $more.RemoteAddresses = $addresses }
    try { New-NetFirewallHyperVRule -Name $name -DisplayName "OnionHop: $name" -Direction Outbound -Action Block -Enabled True -PolicyStore ActiveStore -ErrorAction Stop @more | Out-Null; Say "rule $name is on after $($watch.ElapsedMilliseconds) ms" }
    catch { Say "rule $name failed: $($_.Exception.Message)" }
}
function Remove-MachineRule([string]$name) {
    try { Get-NetFirewallHyperVRule -PolicyStore ActiveStore -Name $name -ErrorAction Stop | Remove-NetFirewallHyperVRule -ErrorAction Stop; Say "rule $name is off" } catch { Say "rule $name does not go: $($_.Exception.Message)" }
}
$home4 = '10.0.0.0/8', '172.16.0.0/12', '192.168.0.0/16', '169.254.0.0/16', '224.0.0.0/4'

# Do the spare routes leave everything as it was?
$routes = Get-NetworkState
[void](Block "on $let --spare-routes"); [void](Block 'status'); $with = Get-NetworkState; [void](Block 'off')
$left = @(Get-NetRoute -InterfaceIndex 1 | Where-Object DestinationPrefix -like '*/1')
Say "spare routes left after off: $($left.Count)"
$left | Remove-NetRoute -Confirm:$false -ErrorAction SilentlyContinue
Say "spare routes set: $(@(Compare-Object $routes $with | ForEach-Object { "$($_.SideIndicator) $($_.InputObject)" }) -join '; ')"
$difference = @(Compare-Object $routes (Get-NetworkState) | ForEach-Object { "$($_.SideIndicator) $($_.InputObject)" })
Case 'Spare routes set and removed' 'routing table as before' $(if ($difference.Count) { $difference -join '; ' } else { 'the same' }) ($difference.Count -eq 0)

$rulesBefore = @(Get-NetFirewallHyperVRule -PolicyStore ActiveStore).Count
Save-Filters 'plain'
Set-MachineRule 'virtual-machines-closed'
Save-Filters 'machine-rule'
Remove-MachineRule 'virtual-machines-closed'
$compare = "`"$Source\filters.py`" $Lab\logs\filters-plain.xml $Lab\logs\filters-machine-rule.xml"
Say "what the rule adds to the normal filter engine: $((Run python.exe $compare 60).Text)"
Start-Capture

$script:Reached = @{}
# Runs the marker inside Linux. After 4 seconds it may do something, and the time after that is counted on its own.
function Try-Linux([string]$phase, [string]$which, [int]$seconds = 6, [scriptblock]$midway = $null, [string]$after = '') {
    Phase $phase
    $distribution = if ($which -eq 'WSL 1') { 'lab1' } else { 'lab2' }
    $process = Start-Process wsl.exe "-d $distribution --exec /marker $seconds 203.0.113.77 - $($machine.Router)" -WindowStyle Hidden -PassThru -RedirectStandardOutput "$Lab\logs\linux.txt" -RedirectStandardError "$Lab\logs\linux.err"
    if ($midway) { Start-Sleep 5; Phase "(changing) $after"; & $midway; Phase $after 0 $true }
    if (-not $process.WaitForExit(($seconds + 25) * 1000)) { Stop-Process -Id $process.Id -Force; Say 'the Linux side did not end' }
    $text = (Get-Content "$Lab\logs\linux.txt", "$Lab\logs\linux.err" -Raw -ErrorAction SilentlyContinue) -join "`n" -replace "`0", ''
    $script:Reached[$(if ($after) { $after } else { $phase })] = $text -match 'reached-the-internet=1'
    Say (($text -split "`r?`n" | Where-Object { $_ -match '^(dns|tcp|sent|wsl: [^F])' -and $_ -notmatch 'Failed to translate|fstab' }) -join ' | ')
}
$kill = { Stop-Process -Id $script:Tunnel.Id -Force }

Try-Linux 'WSL 1: no block' 'WSL 1'
Try-Linux 'WSL 2: no block' 'WSL 2'
[void](Block "on $let")
Try-Linux 'WSL 2: filters only' 'WSL 2'
Set-MachineRule 'virtual-machines-closed'
Try-Linux 'WSL 2: filters and Hyper-V rule' 'WSL 2'
Remove-MachineRule 'virtual-machines-closed'
$spare = "$let --spare-routes"
[void](Block "on $spare")
Try-Linux 'WSL 1: filters and spare routes' 'WSL 1'
Try-Linux 'WSL 2: filters and spare routes' 'WSL 2'
Set-MachineRule 'home-network-closed' $home4
Try-Linux 'WSL 2: filters, spare routes, home rule' 'WSL 2'

Phase '(tunnel starts while the spare routes are there)'
[void](Start-Tunnel 'on' 'gvisor' 1 'split' 'OnionHop' 'tcp')
[void](Block "on $spare --adapter OnionHop")
$tor = Start-Process "$Core\tor\tor.exe" "-f $Lab\data\direct.torrc" -WindowStyle Hidden -PassThru
for ($i = 0; $i -lt 90 -and (Get-Bootstrap 'direct') -lt 100; $i++) { Start-Sleep 1 }
Say "Tor direct: $(Get-Bootstrap 'direct') %"
Try-Linux 'WSL 1: tunnel' 'WSL 1'
Try-Linux 'WSL 2: tunnel' 'WSL 2'
Try-Linux '(WSL 2 runs, then the tunnel program is killed)' 'WSL 2' 13 $kill 'WSL 2: tunnel killed'
Phase '(tunnel again)'
[void](Start-Tunnel 'on' 'gvisor' 2 'split' 'OnionHop' 'tcp')
Try-Linux 'WSL 2: tunnel again' 'WSL 2'
Remove-MachineRule 'home-network-closed'
[void](Block "on $let --adapter OnionHop")
Try-Linux '(WSL 2 runs, no spare routes, then the kill)' 'WSL 2' 13 $kill 'WSL 2: tunnel killed, no spare routes'
[void](Block 'off')
Phase 'end'
$rulesAfter = @(Get-NetFirewallHyperVRule -PolicyStore ActiveStore).Count
Case 'Rules of the Hyper-V firewall' 'as many as before' "$rulesBefore before, $rulesAfter after" ($rulesBefore -eq $rulesAfter)
[void](Run wsl.exe '--shutdown' 60)

Stop-Process -Id $tor.Id, $owners.Id -Force -ErrorAction SilentlyContinue
Stop-Capture
$capture = Read-Capture $machine
if ($capture) {
    foreach ($test in @(
            @('WSL 1: no block', 'COUNTER TEST: marker seen, internet reached', $true, $true),
            @('WSL 2: no block', 'COUNTER TEST: marker seen, internet reached', $true, $true),
            @('WSL 2: filters only', 'COUNTER TEST: the filters alone do not hold WSL 2', $true, $true),
            @('WSL 2: filters and Hyper-V rule', 'SECOND WAY, instead of the spare routes: 0, no internet', $false, $false),
            @('WSL 1: filters and spare routes', '0, no internet', $false, $false),
            @('WSL 2: filters and spare routes', '0, no internet', $false, $false),
            @('WSL 2: filters, spare routes, home rule', '0, no internet, no home network', $false, $false),
            @('WSL 1: tunnel', '0 outside, internet through Tor', $false, $true),
            @('WSL 2: tunnel', '0 outside, internet through Tor', $false, $true),
            @('WSL 2: tunnel killed', '0, no internet', $false, $false),
            @('WSL 2: tunnel again', '0 outside, internet through Tor', $false, $true),
            @('WSL 2: tunnel killed, no spare routes', 'COUNTER TEST: marker seen at once, internet reached', $true, $true))) {
        $count = Counts $capture $test[0] '.' 'virtual switch|^lan-'
        $lan = Counts $capture $test[0] '^lan-' 'virtual switch'
        Case $test[0] $test[1] "$($count.Text); home network $($lan.Sum); internet reached: $($script:Reached[$test[0]])" (($count.Sum -gt 0) -eq $test[2] -and $script:Reached[$test[0]] -eq $test[3])
    }
}
Show-TunnelLog 1
Write-Result 'E2 on Windows: WSL'
$dogs | Stop-Process -Force -ErrorAction SilentlyContinue
[void](Block 'off')
Say 'done'
exit 0
