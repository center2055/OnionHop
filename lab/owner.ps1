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
$dogs = Start-Watchdogs 840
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
$script:Epoch = 0; $script:Known = ''; $script:Rules = ''
function Tunnel([string]$rules) {
    if ($rules -eq $script:Rules) { return }
    $script:Rules = $rules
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
function Again([string]$rules, [string]$name, [int]$first) {
    Phase "(session) $name"
    $one = Start-AsUser "$Lab\holder\marker.exe" "session --log $Lab\logs\session-$first.txt --first $first --count 300"
    [void](Wait-For "$Lab\logs\session-$first.txt" '^done' 20)
    Start-Sleep 1
    Phase $name
    $two = Start-AsUser "$Lab\marker\marker.exe" "reuse --log $Lab\logs\reuse-$first.txt --first $first --count 300"
    [void](Wait-For "$Lab\logs\reuse-$first.txt" '^done' 20)
    Start-Sleep 1
    Phase "(end) $name"
    $script:said[$name] = @(Get-Content "$Lab\logs\reuse-$first.txt" -ErrorAction SilentlyContinue)[0]
}
function Both([string]$name, [int]$number) {
    Phase $name
    $one = Start-AsUser "$Lab\marker\marker.exe" "mixed --log $Lab\logs\mixed-$number.txt --router $($machine.Router) --count 100"
    [void](Wait-For "$Lab\logs\mixed-$number.txt" '^done' 20)
    Start-Sleep 1
    Phase "(end) $name"
}

Tunnel 'all'
foreach ($kind in 'six', 'four', 'own', 'churn') { Strangers 'all' $kind }
# The counter test: the same packets sent by the program that the rules let out.
Copy-Item "$Lab\logs\flood-1-six.txt" "$Lab\logs\list.txt"
Phase 'COUNTER all'
$own = Start-AsUser "$Lab\holder\marker.exe" "strangers --log $Lab\logs\counter.txt --ports $Lab\logs\list.txt --own4 $mine --kind six --count 300"
[void](Wait-For "$Lab\logs\counter.txt" '^done' 40)
Start-Sleep 1
Phase '(end) COUNTER all'
Tunnel 'tcp'
foreach ($kind in 'four', 'own') { Strangers 'tcp' $kind }
Tunnel 'tcp,udp,home'
foreach ($kind in 'six', 'four', 'own', 'churn') { Strangers 'tcp,udp,home' $kind }
Again 'tcp,udp,home' 'port used again, as sing-box does it by itself' 31000
Both 'home first, as sing-box does it by itself' 1
Tunnel 'tcp,udp,home,apart'
foreach ($kind in 'four', 'own') { Strangers 'tcp,udp,home,apart' $kind }
Again 'tcp,udp,home,apart' 'port used again, UDP kept apart' 32000
Both 'home first, UDP kept apart' 2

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
Tunnel 'tcp,udp,apart'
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
    Case "Tor $way, only TCP by path, names by list, UDP from port 1024 for the bridge program, UDP kept apart" '100 %, then a page out of Tor' "$(Get-Bootstrap $way) %, page $(if ($page) { "after $([int]($page - $from)) s" } else { 'not within 120 s' })" ([bool]$page)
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
$apart = @(Snowflakes 'tcp,udp,apart' 10 100)
Case 'Three new Snowflakes, UDP kept apart' 'a page for each' "seconds: $($apart -join ', ')" (@($apart | Where-Object { $_ -match 'no page' }).Count -eq 0)
$plain = @(Snowflakes 'tcp,udp' 20 100)
Case 'Three new Snowflakes, UDP as sing-box does it by itself' 'a page for each' "seconds: $($plain -join ', ')" (@($plain | Where-Object { $_ -match 'no page' }).Count -eq 0)
$script:Epoch = -1   # epoch 7 would hold the address of the tunnel itself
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
    foreach ($rules in 'all', 'tcp', 'tcp,udp,home', 'tcp,udp,home,apart') {
        foreach ($kind in 'six', 'four', 'own', 'churn') {
            $name = "$rules, $kind"
            if (-not $said.ContainsKey($name)) { continue }
            $c = Outside $name $order
            Case "Stranger next to a bridge program with $($words[$kind]), rules: $rules" $(if ($rules -eq 'all') { 'fact' } else { '0 of 300 each' }) "outside: $($c.Text). It said: $($said[$name])" ($rules -eq 'all' -or ($c.Sum -eq 0 -and $said[$name] -match '^gone: sent 600'))
        }
    }
    foreach ($how in 'as sing-box does it by itself', 'UDP kept apart') {
        $expected = if ($how -eq 'UDP kept apart') { '0 of 300 each' } else { 'fact' }
        $c = Outside "port used again, $how" 'port used again', 'question from a port used again'
        $s = Outside "(session) port used again, $how" @('session of the bridge program')
        Case "Stranger gets a port that the bridge program used for UDP just before, $how" $expected "outside: $($c.Text) (before: $($s.Text)). It said: $($said["port used again, $how"])" ($how -ne 'UDP kept apart' -or ($c.Sum -eq 0 -and $s.Sum -gt 0))
        $c = Outside "home first, $how" 'after home', 'after another home network'
        $s = Outside "home first, $how" 'lan-udp', 'another home network'
        Case "One socket, first to the home network, then to the internet, $how" $(if ($how -eq 'UDP kept apart') { '0 of 100 each' } else { 'fact' }) "outside: $($c.Text) (home: $($s.Text))" ($how -ne 'UDP kept apart' -or ($c.Sum -eq 0 -and $s.Sum -gt 0))
    }
    $c = Outside 'real Snowflake runs' $order
    Case 'Stranger next to the real Snowflake' '0 of 300 each' "outside: $($c.Text). It said: $(@(Get-Content "$Lab\logs\strangers-real.txt")[0]). lyrebird: $sockets" ($c.Sum -eq 0)
    foreach ($phase in 'four ways, rules of the second plan', 'real Snowflake runs', 'Snowflake with tcp,udp,apart', 'Snowflake with tcp,udp') {
        $count = Counts $capture $phase '.' 'empty reset'
        Case "Marker outside: $phase" '0' $count.Text ($count.Sum -eq 0)
    }
}
0..6 | ForEach-Object { Show-TunnelLog $_ }
Write-Result 'E2 on Windows: whose packet is it?'
$dogs | Stop-Process -Force -ErrorAction SilentlyContinue
[void](Block 'off')
Say 'done'
exit 0
