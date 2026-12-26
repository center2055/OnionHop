# E2 on Windows, fourth machine: the tunnel program knows the sender of a packet only by its port. When does it take an
# ordinary program for one of Tor's, and let its packet out? And do all four ways work with the rules that prevent it?
# The block is up all the time. It cannot help here: the packet leaves through the tunnel program itself.
. "$PSScriptRoot\common.ps1"
$ways = 'direct', 'obfs4', 'webtunnel', 'snowflake'

$jobs = @()
foreach ($part in 'block', 'marker') {
    $jobs += Start-Job { param($s, $l, $p) dotnet publish "$s\$p" -c Release -o "$l\$p" 2>&1 | Out-String } -ArgumentList $Source, $Lab, $part
}
New-LabUser
Get-Programs
$jobs | Wait-Job -Timeout 240 | Out-Null
$jobs | Receive-Job 2>&1 | Out-String | Write-Host
if (-not (Test-Path $Block)) { Say 'the block program was not built'; 'not built' | Set-Content "$Out\result.md"; exit 0 }
foreach ($way in $ways) { Copy-Item "$Lab\marker\marker.exe" "$Lab\marker\page-$way.exe"; Write-Torrc $way }
Write-Names
# This folder stands for the bridge program: the rules for lyrebird.exe hold for it too.
New-Item -ItemType Directory -Force "$Lab\holder" | Out-Null
Copy-Item "$Lab\marker\marker.*" "$Lab\holder\"
$machine = Get-Machine
Add-TestIPv6 $machine
$allow = (Find-RunnerPrograms | ForEach-Object { "--lab-program $(Quote $_)" }) -join ' '
$let = "--program $Core\sing-box.exe --spare-routes $allow"
$dogs = Start-Watchdogs 960
# A public server that answers the question "which address do you see?", as programs for calls ask it.
$live = $null
foreach ($server in @('stun.l.google.com', 19302), @('stun.cloudflare.com', 3478)) {
    if (-not $live) { $live = @(Resolve-DnsName $server[0] -Type A -ErrorAction SilentlyContinue | Where-Object IPAddress | ForEach-Object IPAddress)[0]; $livePort = $server[1] }
}
Say "a server that answers: $([bool]$live), port $livePort"
[IO.File]::WriteAllText("$Lab\range.txt", "$live/32")
[IO.File]::WriteAllText("$Lab\logs\owners.log", '')
$mine = '198.19.255.1'

function Wait-For([string]$file, [string]$word, [int]$seconds) {
    $limit = (Get-Date).AddSeconds($seconds)
    while ((Get-Date) -lt $limit) {
        if ((Test-Path $file) -and (Select-String -Path $file -Pattern $word -Quiet -ErrorAction SilentlyContinue)) { return $true }
        Start-Sleep -Milliseconds 200
    }
    return $false
}

Start-Capture
[void](Block "on $let")
$script:Epoch = 0; $script:Known = ''; $script:Rules = ''; $script:Used = $false
function Tunnel([string]$rules) {
    if ($rules -eq $script:Rules) { return }
    $script:Rules = $rules; $script:Used = $false
    if ($script:Tunnel -and -not $script:Tunnel.HasExited) { Stop-Process -Id $script:Tunnel.Id -Force; Start-Sleep 1 }
    $script:Epoch++
    [void](Start-Tunnel 'on' 'gvisor' $script:Epoch 'split' 'OnionHop' $rules)
    $luid = Get-Luid 'OnionHop'
    if ($luid -ne $script:Known) { [void](Block "on $let --adapter OnionHop"); $script:Known = $luid }
}

# ---------------------------------------------------------------- 1. many sockets of the bridge program, an ordinary program next to it
$said = @{}
function Strangers([string]$rules, [string]$kind) {
    $name = "$rules, $kind"
    # sing-box keeps its answer for a pair of port and target for minutes, so every kind needs a tunnel program that has seen nothing yet.
    if ($script:Used) { $script:Rules = ''; Tunnel $rules }
    $script:Used = $true
    $list = "$Lab\logs\flood-$($script:Epoch)-$kind.txt"; $log = "$Lab\logs\strangers-$($script:Epoch)-$kind.txt"
    $flood = Start-AsUser "$Lab\holder\marker.exe" "flood --log $list --seconds 60 --kind $kind --own4 $mine"
    if (-not (Wait-For $list '^ready' 20)) { $script:said[$name] = 'the other program did not start'; return }
    Phase $name
    $stranger = Start-AsUser "$Lab\marker\marker.exe" "strangers --log $log --ports $list --own4 $mine --kind $kind --count 300"
    [void](Wait-For $log '^done' 40)
    Start-Sleep 2
    Phase "(end) $name"
    Stop-Process -Id $flood.Id -Force -ErrorAction SilentlyContinue
    $script:said[$name] = @(Get-Content $log -ErrorAction SilentlyContinue)[0]
    Say "  $($script:said[$name])"
}
# What the tunnel program wrote about these ports, without addresses. Only for the parts of the experiment without Tor.
function Show-Sessions([int]$epoch, [int]$first, [int]$last) {
    $ids = @{}; $seen = @{}
    # The tunnel program still writes to this file.
    $reader = New-Object IO.StreamReader([IO.File]::Open("$Lab\logs\sing-box-$epoch.log", 'Open', 'Read', 'ReadWrite'))
    while ($null -ne ($line = $reader.ReadLine())) {
        if ($line -notmatch '\[(\d+) [^\]]*\] (.*)$') { continue }
        $id = $Matches[1]; $text = $Matches[2]
        if ($text -match 'inbound (?:packet connection|DNS packet) from [\d.]+:(\d+)$' -and [int]$Matches[1] -ge $first -and [int]$Matches[1] -le $last) { $ids[$id] = $true }
        if ($ids.ContainsKey($id)) {
            $plain = $text -replace '\d+\.\d+\.\d+\.\d+(:\d+)?', 'ADDRESS' -replace 'q\d+\.', 'q.'
            if ($plain.Length -gt 200) { $plain = $plain.Substring(0, 200) }
            $seen[$plain] = 1 + $seen[$plain]
        }
    }
    $reader.Close()
    Say "sing-box about the ports $first to $last`: $($ids.Count) sessions; $(($seen.GetEnumerator() | Sort-Object Value -Descending | Select-Object -First 12 | ForEach-Object { "$($_.Value) x $($_.Key)" }) -join '; ')"
}
function Again([string]$name, [int]$first, [string]$to) {
    Phase "(session) $name"
    $one = Start-AsUser "$Lab\holder\marker.exe" "session --log $Lab\logs\session-$first.txt --first $first --count 100 $to"
    [void](Wait-For "$Lab\logs\session-$first.txt" '^done' 60)
    $script:said["(session) $name"] = @(Get-Content "$Lab\logs\session-$first.txt" -ErrorAction SilentlyContinue)[0]
    Phase $name
    $two = Start-AsUser "$Lab\marker\marker.exe" "reuse --log $Lab\logs\reuse-$first.txt --first $first --count 100"
    [void](Wait-For "$Lab\logs\reuse-$first.txt" '^done' 20)
    Start-Sleep 1
    Phase "(end) $name"
    $script:said[$name] = @(Get-Content "$Lab\logs\reuse-$first.txt" -ErrorAction SilentlyContinue)[0]
    Show-Sessions $script:Epoch $first ($first + 99)
}
function Both([string]$name, [int]$number) {
    Phase $name
    $one = Start-AsUser "$Lab\marker\marker.exe" "mixed --log $Lab\logs\mixed-$number.txt --first $(35000 + 1000 * $number) --live $live --live-port $livePort --count 100"
    [void](Wait-For "$Lab\logs\mixed-$number.txt" '^done' 60)
    Start-Sleep 1
    Phase "(end) $name"
    $script:said[$name] = @(Get-Content "$Lab\logs\mixed-$number.txt" -ErrorAction SilentlyContinue)[0]
    Show-Sessions $script:Epoch (35000 + 1000 * $number) (35099 + 1000 * $number)
    Show-Sessions $script:Epoch (35500 + 1000 * $number) (35599 + 1000 * $number)
}
# TCP: an ordinary program connects from a port that the bridge program is using at this moment, then from free ports.
function Same-Tcp([string]$name, [int]$first) {
    Phase "(session) $name"
    $one = Start-AsUser "$Lab\holder\marker.exe" "tcp --log $Lab\logs\tcp-$first.txt --first $first --count 100 --to 20041"
    [void](Wait-For "$Lab\logs\tcp-$first.txt" '^done' 20)
    Phase $name
    $two = Start-AsUser "$Lab\marker\marker.exe" "tcp --log $Lab\logs\tcp-again-$first.txt --first $first --count 100 --to 20042"
    $three = Start-AsUser "$Lab\marker\marker.exe" "tcp --log $Lab\logs\tcp-free-$first.txt --first $($first + 200) --count 100 --to 20043"
    [void](Wait-For "$Lab\logs\tcp-free-$first.txt" '^done' 20)
    Start-Sleep 6
    Phase "(end) $name"
    $script:said[$name] = "bridge program $(@(Get-Content "$Lab\logs\tcp-$first.txt" -ErrorAction SilentlyContinue)[0]); same port $(@(Get-Content "$Lab\logs\tcp-again-$first.txt" -ErrorAction SilentlyContinue)[0]); free port $(@(Get-Content "$Lab\logs\tcp-free-$first.txt" -ErrorAction SilentlyContinue)[0])"
}

Tunnel 'all'
foreach ($kind in 'six', 'four', 'own', 'churn') { Strangers 'all' $kind }
# The counter test: the same packets sent by the program that the rules let out.
Copy-Item "$Lab\logs\flood-1-six.txt" "$Lab\logs\list.txt"
$script:Rules = ''; Tunnel 'all'
Phase 'COUNTER all'
$own = Start-AsUser "$Lab\holder\marker.exe" "strangers --log $Lab\logs\counter.txt --ports $Lab\logs\list.txt --own4 $mine --kind six --count 300"
[void](Wait-For "$Lab\logs\counter.txt" '^done' 40)
Start-Sleep 1
Phase '(end) COUNTER all'
Tunnel 'tcp'
foreach ($kind in 'six', 'four', 'own', 'churn') { Strangers 'tcp' $kind }
Same-Tcp 'TCP from the same port' 34000
Tunnel 'tcp,udp,home,range'
foreach ($kind in 'six', 'four', 'own', 'churn') { Strangers 'tcp,udp,home,range' $kind }
$answering = "--live $live --live-port $livePort"
Again 'port used again after a dead server, one session per port' 31000 ''
Again 'port used again after a server that answers, one session per port' 32000 $answering
Both 'second target, one session per port' 1
Phase 'server at home behind the router'
foreach ($port in 853, 8080) { [void](Start-AsUser "$Lab\marker\marker.exe" "reach --to 192.168.77.77 --port $port") }
Start-Sleep 6
Phase '(end) server at home behind the router'
Tunnel 'tcp,udp,home,range,apart'
Again 'port used again after a dead server, one session per target' 33000 ''
Again 'port used again after a server that answers, one session per target' 33500 $answering
Both 'second target, one session per target' 2

# ---------------------------------------------------------------- 2. all four ways with these rules
$pages = @{}; $tors = @{}
$marker = Start-AsUser "$Lab\marker\marker.exe" "send --log $Lab\logs\marker.log --seconds 700 --own4 $($machine.Own) --own6 2001:db8:1::5 --dns $($machine.Dns) --router $($machine.Router)"
function First-Page([string]$file, [double]$from) {
    foreach ($line in Get-Content "$Lab\logs\$file" -ErrorAction SilentlyContinue) {
        $parts = $line -split ' ', 3
        if ($parts[2] -eq 'tor' -and [double]::Parse($parts[0], [Globalization.CultureInfo]::InvariantCulture) -ge $from) { return [double]::Parse($parts[1], [Globalization.CultureInfo]::InvariantCulture) }
    }
    return 0
}
Tunnel 'tcp,udp'
$waysEpoch = $script:Epoch
Phase 'four ways, rules of the second plan'
$from = Now
foreach ($way in $ways) {
    $tors[$way] = Start-AsUser "$Core\tor\tor.exe" "--quiet -f $Lab\data\$way.torrc"
    $pages[$way] = Start-AsUser "$Lab\marker\page-$way.exe" "page --log $Lab\logs\page-$way.log --seconds 700"
}
$limit = (Get-Date).AddSeconds(120)
while ((Get-Date) -lt $limit -and @($ways | Where-Object { -not (First-Page "page-$_.log" $from) }).Count) { Start-Sleep 1 }
foreach ($way in $ways) {
    $page = First-Page "page-$way.log" $from
    Case "Tor $way, only TCP by path, names by list, UDP from port 1024 for the bridge program" '100 %, then a page out of Tor' "$(Get-Bootstrap $way) %, page $(if ($page) { "after $([int]($page - $from)) s" } else { 'not within 120 s' })" ([bool]$page)
}
$sockets = (Run "$Lab\marker\marker.exe" "table --program lyrebird --own4 $mine --real4 $($machine.Own)" 20).Text
Say "lyrebird: $sockets"
$list = "$Lab\logs\none.txt"; [IO.File]::WriteAllText($list, "`nready")
Phase 'real Snowflake runs'
$stranger = Start-AsUser "$Lab\marker\marker.exe" "strangers --log $Lab\logs\strangers-real.txt --ports $list --own4 $mine --kind four --count 300"
[void](Wait-For "$Lab\logs\strangers-real.txt" '^done' 40)
Start-Sleep 1
Phase '(end) four ways'
foreach ($process in @($tors.Values) + @($pages.Values)) { if ($process) { Stop-Process -Id $process.Id -Force -ErrorAction SilentlyContinue } }
Get-Process lyrebird -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue

# ---------------------------------------------------------------- 3. Snowflake, three new ones each time: with UDP kept apart, as it is, and without UDP
$slash = $Lab -replace '\\', '/'
function Snowflakes([string]$rules, [int]$base, [int]$seconds) {
    Tunnel $rules
    Phase "Snowflake with $rules"
    $from = Now; $running = @()
    foreach ($i in 0..2) {
        $n = $base + $i
        New-Item -ItemType Directory -Force "$Lab\data\s$n" | Out-Null
        $lines = Get-Content "$Lab\data\snowflake.torrc" | ForEach-Object { $_ -replace '^SocksPort .*', "SocksPort 127.0.0.1:$(19200 + $n)" -replace '^DataDirectory .*', "DataDirectory $slash/data/s$n" -replace '^Log .*', "Log notice file $slash/logs/tor-s$n.log" }
        [IO.File]::WriteAllLines("$Lab\data\s$n.torrc", $lines)
        $running += Start-AsUser "$Core\tor\tor.exe" "--quiet -f $Lab\data\s$n.torrc"
        $running += Start-AsUser "$Lab\marker\marker.exe" "socks --log $Lab\logs\socks-$n.log --seconds $seconds --port $(19200 + $n)"
    }
    $limit = (Get-Date).AddSeconds($seconds)
    while ((Get-Date) -lt $limit -and @(0..2 | Where-Object { -not (First-Page "socks-$($base + $_).log" $from) }).Count) { Start-Sleep 1 }
    $times = foreach ($i in 0..2) { $t = First-Page "socks-$($base + $i).log" $from; if ($t) { [string][int]($t - $from) } else { "no page, $(Get-Bootstrap "s$($base + $i)") %" } }
    foreach ($process in $running) { if ($process) { Stop-Process -Id $process.Id -Force -ErrorAction SilentlyContinue } }
    Get-Process lyrebird -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
    Phase "(end) Snowflake with $rules"
    return $times
}
$plain = @(Snowflakes 'tcp,udp' 20 110)
Case 'Three new Snowflakes, one UDP session per port (default)' 'a page for each' "seconds: $($plain -join ', ')" (@($plain | Where-Object { $_ -match 'no page' }).Count -eq 0)
$apart = @(Snowflakes 'tcp,udp,apart' 10 110)
Case 'Three new Snowflakes, one UDP session per target' 'fact' "seconds: $($apart -join ', ')" $true
$none = @(Snowflakes 'tcp' 30 45)
Case 'COUNTER TEST: three new Snowflakes without any UDP' 'no page' "seconds: $($none -join ', ')" (@($none | Where-Object { $_ -match 'no page' }).Count -eq 3)

Stop-Process -Id $script:Tunnel.Id, $marker.Id -Force -ErrorAction SilentlyContinue
[void](Block 'off')
Phase 'end'

# ---------------------------------------------------------------- 4. the capture decides
Stop-Capture
$capture = Read-Capture $machine
if ($capture) {
    $order = 'gone', 'question gone', 'open', 'question open', 'same open', 'question same open', 'same gone', 'question same gone', 'tcp gone'
    function Outside([string]$phase, [string[]]$kinds) {
        $entry = $capture.phases | Where-Object name -eq $phase
        if (-not $entry) { return @{ Sum = -1; Text = 'not measured' } }
        $sum = 0
        $text = foreach ($kind in $kinds) { $n = [int]$entry.marker.$kind; $sum += $n; "$kind $n" }
        return @{ Sum = $sum; Text = $text -join ', ' }
    }
    $c = Outside 'COUNTER all' $order
    Case 'COUNTER TEST: the program that is let out sends the same' 'they are seen outside' "$($c.Text)" ($c.Sum -gt 1000)
    $words = @{ six = '4000 IPv6 sockets'; four = '4000 sockets on any address'; own = "4000 sockets on the tunnel's address"; churn = '400 sockets, always new ones' }
    foreach ($rules in 'all', 'tcp', 'tcp,udp,home,range') {
        foreach ($kind in 'six', 'four', 'own', 'churn') {
            $name = "$rules, $kind"
            if (-not $said.ContainsKey($name)) { continue }
            $c = Outside $name $order
            # An ordinary program gets a port from Windows. The same port as the other program it only gets by asking for it.
            $asked = Outside $name 'same open', 'question same open', 'same gone', 'question same gone'
            $given = $c.Sum - $asked.Sum
            Case "Stranger next to a bridge program with $($words[$kind]), rules: $rules" $(if ($rules -eq 'all') { 'fact' } else { '0 of 300 each, with a port from Windows' }) "outside: $given with a port from Windows, $($asked.Sum) with exactly the port of the other program; $($c.Text). It said: $($said[$name])" ($rules -eq 'all' -or ($given -eq 0 -and $said[$name] -match '^gone: sent 600'))
        }
    }
    foreach ($how in 'one session per port', 'one session per target') {
        $wanted = $how -eq 'one session per target'
        foreach ($server in 'a dead server', 'a server that answers') {
            $name = "port used again after $server, $how"
            $c = Outside $name 'port used again', 'question from a port used again'
            $s = Outside "(session) $name" @('session of the bridge program')
            Case "Stranger gets a port that the bridge program just used for UDP to $server, $how" $(if ($wanted) { '0 of 100 each' } else { 'fact' }) "outside: $($c.Text). Before: $($s.Sum) seen, it said: $($said["(session) $name"]). The stranger said: $($said[$name])" (-not $wanted -or ($c.Sum -eq 0 -and $said[$name] -match '^sent 100'))
        }
        $name = "second target, $how"
        $c = Outside $name 'second target', 'question as second target', 'second target after a dead one'
        $s = Outside $name @('dead first target')
        Case "One socket: first a server that a rule lets out, then another target, $how" $(if ($wanted) { '0 of 100 each' } else { 'fact' }) "outside: $($c.Text). First target: $($s.Text), $($said[$name])" (-not $wanted -or ($c.Sum -eq 0 -and $said[$name] -match '^answers [1-9]'))
    }
    $c = Outside 'TCP from the same port' 'TCP from the same port', 'TCP from a free port'
    $entry = $capture.phases | Where-Object name -eq 'TCP from the same port'
    $s = [int]$entry.marker.'TCP of the bridge program' + (Outside '(session) TCP from the same port' @('TCP of the bridge program')).Sum
    Case 'TCP of a stranger, only TCP by path: free ports and exactly the ports of the bridge program' '0 of 100 from free ports' "outside: $($c.Text); bridge program $s. It said: $($said['TCP from the same port'])" ([int]$entry.marker.'TCP from a free port' -eq 0 -and $s -gt 0)
    $c = Outside 'server at home behind the router' 'marker-tcp-853', 'marker-tcp-8080'
    $closed = Outside 'server at home behind the router' @('marker-tcp-853')
    Case 'A private address that is not in the attached network, home network allowed' 'port 853 refused by the tunnel program, another port goes' $c.Text ($closed.Sum -eq 0 -and $c.Sum -gt 0)
    $c = Outside 'real Snowflake runs' $order
    Case 'Stranger next to the real Snowflake' '0 of 300 each' "outside: $($c.Text). It said: $(@(Get-Content "$Lab\logs\strangers-real.txt")[0]). lyrebird: $sockets" ($c.Sum -eq 0)
    foreach ($phase in 'four ways, rules of the second plan', 'real Snowflake runs', 'Snowflake with tcp,udp,apart', 'Snowflake with tcp,udp') {
        $count = Counts $capture $phase '.' 'empty reset'
        Case "Marker outside: $phase" '0' $count.Text ($count.Sum -eq 0)
    }
}
1..$script:Epoch | ForEach-Object { Show-TunnelLog $_ }
Test-Ways 'only TCP by path' $waysEpoch
Write-Result 'E2 on Windows: whose packet is it?'
$dogs | Stop-Process -Force -ErrorAction SilentlyContinue
[void](Block 'off')
Say 'done'
exit 0
