# E2 on Windows, third machine: how fast does a running Tor come back after the tunnel program died and was started
# again, with the block up all the time? Run 14: three Tors without bridges with "pause", and of obfs4 and WebTunnel two each with
# "pause", "both" and "alone" (nobody tells it anything). Run 13: 3 without bridges, 4 of each kind of bridge, all with "pause":
#   pause   DisableNetwork=1 as soon as the tunnel program is gone, DisableNetwork=0 when it runs again
# Run 12: nine Tors without bridges and two of each kind of bridge, with all three:
#   both    the same with ConfluxEnabled=0 (never two ways at once for one connection) until a page came
#   period  nothing during the outage. After the new start DisableNetwork=1 and ConfluxEnabled=0, half a second later
#           DisableNetwork=0. NewCircuitPeriod is 5 instead of 30 s in its configuration.
# All of them: DisableNetwork=1 and 0 once more whenever nothing came for 15 s (Snowflake 40 s).
# Run 10: "alone" and a push without ConfluxEnabled. Run 11: "alone", "single" (never two ways) and the push with
# ConfluxEnabled=0: 15 of 15 within 5.4 s after 5 s without tunnel, but always about 30 s after 12 and 37 s. Tor's source:
# after more than 5 failed circuits in two periods it waits for the next NewCircuitPeriod.
. "$PSScriptRoot\common.ps1"

$jobs = @()
foreach ($part in 'block', 'marker') {
    $jobs += Start-Job { param($s, $l, $p) dotnet publish "$s\$p" -c Release -o "$l\$p" 2>&1 | Out-String } -ArgumentList $Source, $Lab, $part
}
New-LabUser
Get-Programs
$jobs | Wait-Job -Timeout 240 | Out-Null
$jobs | Receive-Job 2>&1 | Out-String | Write-Host
if (-not (Test-Path $Block)) { Say 'the block program was not built'; 'not built' | Set-Content "$Out\result.md"; exit 0 }
$allow = (Find-RunnerPrograms | ForEach-Object { "--lab-program $(Quote $_)" }) -join ' '
$let = "--program $Core\sing-box.exe --spare-routes $allow"
$dogs = Start-Watchdogs 900

function Send-Tor([int]$number, [string[]]$commands) {
    try {
        $client = New-Object Net.Sockets.TcpClient('127.0.0.1', (19100 + $number))
        $client.ReceiveTimeout = 8000
        $reader = New-Object IO.StreamReader($client.GetStream()); $writer = New-Object IO.StreamWriter($client.GetStream()); $writer.NewLine = "`r`n"; $writer.AutoFlush = $true
        $answers = foreach ($command in @('AUTHENTICATE ""') + $commands) { $writer.WriteLine($command); $reader.ReadLine() }
        $client.Close()
        return $answers -join ', '
    } catch { return 'control port did not answer' }
}
# Why is a Tor not back yet? Only states are counted, no names and no addresses are read out.
function Get-TorState([int]$number, [int]$id) {
    try {
        $client = New-Object Net.Sockets.TcpClient('127.0.0.1', (19100 + $number))
        $client.ReceiveTimeout = 8000
        $reader = New-Object IO.StreamReader($client.GetStream()); $writer = New-Object IO.StreamWriter($client.GetStream()); $writer.NewLine = "`r`n"; $writer.AutoFlush = $true
        $writer.WriteLine('AUTHENTICATE ""'); [void]$reader.ReadLine()
        $answer = @{}
        foreach ($key in 'network-liveness', 'dormant', 'status/enough-dir-info', 'status/circuit-established', 'circuit-status', 'orconn-status', 'entry-guards', 'stream-status') {
            $writer.WriteLine("GETINFO $key")
            $lines = @()
            while ($true) { $line = $reader.ReadLine(); if ($null -eq $line -or $line -match '^250 OK' -or (-not $lines.Count -and $line -match '^5\d\d ')) { break }; if ($line -ne '.') { $lines += $line -replace '^250[-+][^=]*=', '' } }
            $answer[$key] = @($lines | Where-Object { $_ })
        }
        $client.Close()
        $now = [DateTime]::UtcNow
        $circuits = $answer['circuit-status'] | ForEach-Object {
            $p = $_ -split ' '; $hops = if ($p[2] -match '^\$') { ($p[2] -split ',').Count } else { 0 }
            $purpose = if ($_ -match 'PURPOSE=(\w+)') { $Matches[1] } else { '?' }
            $age = if ($_ -match 'TIME_CREATED=(\S+)') { [int]($now - [DateTime]::Parse($Matches[1], [Globalization.CultureInfo]::InvariantCulture)).TotalSeconds } else { -1 }
            "$($p[1]) $hops hops $purpose $age s"
        }
        $count = { param($items) ($items | Group-Object | ForEach-Object { "$($_.Count) $($_.Name)" }) -join ', ' }
        $tcp = @(Get-NetTCPConnection -OwningProcess $id -ErrorAction SilentlyContinue | Where-Object { $_.State -ne 'Listen' -and $_.RemoteAddress -ne '127.0.0.1' } | ForEach-Object { [string]$_.State })
        return "network $($answer['network-liveness']), dormant $($answer['dormant']), directory $($answer['status/enough-dir-info']), circuit $($answer['status/circuit-established']); circuits: $($circuits -join '; '); connections of Tor: $(& $count ($answer['orconn-status'] | ForEach-Object { ($_ -split ' ')[-1] })); guards: $(& $count ($answer['entry-guards'] | ForEach-Object { ($_ -split ' ')[1] })); streams: $(& $count ($answer['stream-status'] | ForEach-Object { ($_ -split ' ')[1] })); TCP: $(& $count $tcp)"
    } catch { return "no state: $($_.Exception.GetType().Name)" }
}
$kinds = 'pause', 'both', 'alone'
$slash = $Lab -replace '\\', '/'
$plan = @('direct pause') * 3 + @('obfs4 pause', 'obfs4 both', 'obfs4 alone', 'webtunnel pause', 'webtunnel both', 'webtunnel alone') * 2
$tors = foreach ($number in 0..($plan.Count - 1)) {
    $way, $kind = $plan[$number] -split ' '
    New-Item -ItemType Directory -Force "$Lab\data\t$number" | Out-Null
    Write-Torrc $way
    $lines = @([IO.File]::ReadAllLines("$Lab\data\$way.torrc") | Where-Object { $_ -notmatch '^(SocksPort|DataDirectory|Log) ' })
    [IO.File]::WriteAllLines("$Lab\data\t$number.torrc", [string[]]($lines + @("SocksPort 127.0.0.1:$(19000 + $number)", "ControlPort 127.0.0.1:$(19100 + $number)", "DataDirectory $slash/data/t$number", "Log notice file $slash/logs/tor-t$number.log") + $(if ($kind -eq 'period') { 'NewCircuitPeriod 5' })))
    [pscustomobject]@{ Number = $number; Kind = $kind; Way = $way; Id = 0; Pushed = 0; Next = 0.0; Asked = 0; Single = $false }
}

Write-Names
$rules = 'tcp,udp'
[void](Block "on $let")
[void](Start-Tunnel 'on' 'gvisor' 1 'split' 'OnionHop' $rules)
[void](Block "on $let --adapter OnionHop")
foreach ($tor in $tors) {
    $process = Start-AsUser "$Core\tor\tor.exe" "--quiet -f $Lab\data\t$($tor.Number).torrc"
    if ($process) { $tor.Id = $process.Id }
    [void](Start-AsUser "$Lab\marker\marker.exe" "socks --log $Lab\logs\s$($tor.Number).log --seconds 900 --port $(19000 + $tor.Number) --when $Lab\logs\ask.txt")
}
function First-Answer([int]$number, [double]$from) {
    foreach ($line in Get-Content "$Lab\logs\s$number.log" -ErrorAction SilentlyContinue) {
        $parts = $line -split ' '
        if ($parts[2] -eq 'tor' -and [double]::Parse($parts[0], [Globalization.CultureInfo]::InvariantCulture) -ge $from) { return [double]::Parse($parts[1], [Globalization.CultureInfo]::InvariantCulture) }
    }
    return 0
}
function Stop-TorNetwork($tor) {
    if ($tor.Kind -eq 'pause') { Send-Tor $tor.Number @('SETCONF DisableNetwork=1'); return }
    Send-Tor $tor.Number @('SETCONF DisableNetwork=1 ConfluxEnabled=0')
    $tor.Single = $true
}
function Push-Tor($some, [bool]$paused = $false) {
    if (-not $paused) {
        $some | ForEach-Object { Stop-TorNetwork $_ }
        Start-Sleep -Milliseconds 500
    }
    foreach ($tor in $some) {
        Send-Tor $tor.Number @('SETCONF DisableNetwork=0')
        $tor.Pushed++
        $tor.Next = (Now) + $(if ($tor.Way -eq 'snowflake') { 40 } else { 15 })
    }
}
function Restore-Conflux([double]$from) {
    foreach ($tor in $tors) { if ($tor.Single -and (First-Answer $tor.Number $from)) { [void](Send-Tor $tor.Number @('RESETCONF ConfluxEnabled')); $tor.Single = $false } }
}
function Wait-All([double]$from, [int]$seconds, [bool]$help) {
    while ((Now) -lt $from + $seconds) {
        Restore-Conflux $from
        $open = @($tors | Where-Object { -not (First-Answer $_.Number $from) })
        if (-not $open.Count) { return }
        foreach ($tor in $open) {
            if (-not $help) { continue }
            if (First-Answer $tor.Number $from) { continue }   # it came while the others were looked at
            if ($tor.Kind -ne 'alone' -and (Now) -gt $tor.Next) { [void](Push-Tor @($tor)) }
            $after = (Now) - $from
            if (($tor.Asked -eq 0 -and $after -gt 20) -or ($tor.Asked -eq 1 -and $after -gt 45)) {
                $tor.Asked++
                Say "  $($tor.Way) $($tor.Kind) $($tor.Number), nothing for $([int]$after) s: $(Get-TorState $tor.Number $tor.Id)"
            }
        }
        Start-Sleep 1
    }
}
[IO.File]::WriteAllText("$Lab\logs\ask.txt", 'ask')
$start = Now
Wait-All $start 180 $false
$ready = @($tors | Where-Object { First-Answer $_.Number $start } | ForEach-Object { $_.Number })
Say "ready: $($ready.Count) of $($tors.Count)$(if ($ready.Count -lt $tors.Count) { ', not: ' + (($tors | Where-Object { $ready -notcontains $_.Number } | ForEach-Object { "$($_.Way) $($_.Kind)" }) -join ', ') })"

$epoch = 1
$all = @()
foreach ($outage in 5, 37, 0, 12, 37, 5, 0, 12) {
    if (((Get-Date) - $Started).TotalMinutes -gt 13) { Say 'no time for more'; break }
    Start-Sleep 5
    $bridgePrograms = @(Get-Process lyrebird -ErrorAction SilentlyContinue | ForEach-Object Id)
    $gone = [Diagnostics.Stopwatch]::StartNew()
    Stop-Process -Id $script:Tunnel.Id -Force
    $answers = $tors | Where-Object Kind -ne 'alone' | ForEach-Object { Stop-TorNetwork $_ }
    Say "paused after $($gone.ElapsedMilliseconds) ms: $(($answers | Group-Object | ForEach-Object { "$($_.Count) x $($_.Name)" }) -join '; ')"
    [IO.File]::WriteAllText("$Lab\logs\ask.txt", 'ask')
    Start-Sleep $outage
    $epoch = ($epoch + 1) % 7
    [void](Start-Tunnel 'on' 'gvisor' $epoch 'split' 'OnionHop' $rules)
    [IO.File]::WriteAllText("$Lab\logs\ask.txt", 'ask')
    $again = Now
    foreach ($tor in $tors) { $tor.Pushed = 0; $tor.Asked = 0; $tor.Next = 0.0 }
    $back = $gone.ElapsedMilliseconds
    $own = @(Select-String -Path "$Lab\logs\sing-box-$epoch.log" -Pattern '[a-z ]+ take too much time|sing-box started .*' | ForEach-Object { $_.Matches[0].Value.Trim() }) -join '; '
    Say "tunnel back $back ms after it was killed; its own log: $own"
    $answers = @(Push-Tor @($tors | Where-Object Kind -ne 'alone') $true)
    $now = @(Get-Process lyrebird -ErrorAction SilentlyContinue | ForEach-Object Id)
    Say "bridge programs: $($bridgePrograms.Count) before the kill, $(@($bridgePrograms | Where-Object { $now -contains $_ }).Count) of them still run, $($now.Count) run now"
    Say "control ports: $(($answers | Group-Object | ForEach-Object { "$($_.Count) x $($_.Name)" }) -join '; ')"
    Wait-All $again 75 $true
    Restore-Conflux $again
    foreach ($tor in $tors | Where-Object { $ready -contains $_.Number }) {
        $t = First-Answer $tor.Number $again
        $all += [pscustomobject]@{ Way = $tor.Way; Kind = $tor.Kind; Outage = $outage; Seconds = $(if ($t) { [Math]::Round($t - $again, 1) } else { 999 }); Pushed = $tor.Pushed }
    }
    Say "after $outage s: $(($all | Select-Object -Last $ready.Count | ForEach-Object { "$($_.Way) $($_.Kind) $($_.Seconds)$(if ($_.Pushed -gt 1) { " ($($_.Pushed) pushes)" })" }) -join '; ')"
}
foreach ($way in 'direct', 'obfs4', 'webtunnel', 'snowflake') {
    foreach ($kind in $kinds) {
        $these = @($all | Where-Object { $_.Way -eq $way -and $_.Kind -eq $kind } | Sort-Object Seconds)
        if (-not @($tors | Where-Object { $_.Way -eq $way -and $_.Kind -eq $kind }).Count) { continue }
        if (-not $these.Count) { Case "Tor $way, $kind" 'a page comes again within 75 s' 'never ready' $false; continue }
        $late = @($these | Where-Object Seconds -eq 999).Count
        Case "Tor $way, $kind, tunnel gone for 0, 5, 12 or 37 s" 'a page comes again within 75 s' "$($these.Count) times, middle $($these[[int][Math]::Floor($these.Count / 2)].Seconds) s, all: $(($these | ForEach-Object { if ($_.Seconds -eq 999) { 'not within 75' } else { $_.Seconds } }) -join ', '); more than one push: $(@($these | Where-Object Pushed -gt 1).Count)" ($late -eq 0)
    }
}
Stop-Process -Id $script:Tunnel.Id -Force
[void](Block 'off')
Write-Result 'E2 on Windows: how fast Tor comes back'
$dogs | Stop-Process -Force -ErrorAction SilentlyContinue
Say 'done'
exit 0
