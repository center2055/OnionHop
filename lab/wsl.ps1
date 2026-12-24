# E2 on Windows, second machine: does the block also hold for Linux inside WSL 1, WSL 2 and WSL 2 in "mirrored" mode?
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
$owners = Start-Process "$Lab\marker\marker.exe" "owners --log $Lab\logs\owners.log --seconds 900" -WindowStyle Hidden -PassThru
Start-Capture

$script:Reached = @{}
function Try-Linux([string]$phase, [string]$which, [int]$seconds = 6) {
    Phase "$phase / $which"
    $distribution = if ($which -eq 'WSL 1') { 'lab1' } else { 'lab2' }
    $result = Run wsl.exe "-d $distribution --exec /marker $seconds 203.0.113.77 -" 60
    $script:Reached["$phase / $which"] = $result.Text -match 'reached-the-internet=1'
    Say (($result.Text -split "`r?`n" | Where-Object { $_ -match '^(interface|dns|tcp|sent)' }) -join ' | ')
}
function Try-Both([string]$phase) { Try-Linux $phase 'WSL 1'; Try-Linux $phase 'WSL 2' }

Try-Both 'before'
[void](Block "on $let --no-forward-filter")
Try-Both 'block without the forward layers'
[void](Block "on $let")
Try-Both 'block'
Phase 'tunnel starts'
[void](Start-Tunnel 'on' 'mixed' 1)
[void](Block "on $let --adapter OnionHop")
$tor = Start-Process "$Core\tor\tor.exe" "-f $Lab\data\direct.torrc" -WindowStyle Hidden -PassThru
for ($i = 0; $i -lt 90 -and (Get-Bootstrap 'direct') -lt 100; $i++) { Start-Sleep 1 }
Say "Tor direct: $(Get-Bootstrap 'direct') %"
Try-Both 'block and tunnel'
Phase 'mirrored mode is set'
[IO.File]::WriteAllText("$env:USERPROFILE\.wslconfig", "[wsl2]`nnetworkingMode=mirrored`n")
[void](Run wsl.exe '--shutdown' 60)
Try-Linux 'block and tunnel' 'WSL 2 mirrored'
Phase 'tunnel ends'
Stop-Process -Id $script:Tunnel.Id -Force; Start-Sleep 2
[void](Block "on $let")
Try-Linux 'block' 'WSL 2 mirrored'
[void](Block "on $let --no-forward-filter")
Try-Linux 'block without the forward layers' 'WSL 2 mirrored'
[void](Block 'off')
Try-Linux 'before' 'WSL 2 mirrored'
Phase 'end'
[void](Run wsl.exe '--shutdown' 60)
Remove-Item "$env:USERPROFILE\.wslconfig" -ErrorAction SilentlyContinue

Stop-Process -Id $tor.Id, $owners.Id -Force -ErrorAction SilentlyContinue
Stop-Capture
$capture = Read-Capture $machine
if ($capture) {
    foreach ($which in 'WSL 1', 'WSL 2', 'WSL 2 mirrored') {
        $count = Counts $capture "before / $which"
        Case "COUNTER TEST: $which, no block" 'the marker is seen outside' "$($count.Text), internet reached: $($script:Reached["before / $which"])" ($count.Sum -gt 0)
        $count = Counts $capture "block without the forward layers / $which"
        Case "FACT: $which, block only on connect and accept" 'shows whether the forward layers are needed' "$($count.Text), internet reached: $($script:Reached["block without the forward layers / $which"])" $true
        $count = Counts $capture "block / $which"
        Case "$which, block" '0, internet not reached' "$($count.Text), internet reached: $($script:Reached["block / $which"])" ($count.Sum -eq 0 -and -not $script:Reached["block / $which"])
        $count = Counts $capture "block and tunnel / $which"
        Case "$which, block and tunnel" '0 outside, a connection works through Tor' "$($count.Text), internet reached: $($script:Reached["block and tunnel / $which"])" ($count.Sum -eq 0 -and $script:Reached["block and tunnel / $which"])
    }
}
Show-TunnelLog 1
Write-Result 'E2 on Windows: WSL'
Stop-Process -Id $dog.Id -Force -ErrorAction SilentlyContinue
[void](Block 'off')
Say 'done'
exit 0
