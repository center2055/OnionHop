# The phases of the experiment. Every phase starts the tunnel, asks everything at once and stops it.
function Invoke-Phases {
    switch ($Part) {
        'a' { Phase-Baseline; Add-IcmpRule; Phase-Whole; Phase-Counter; Phase-Sites; Phase-Some }
        'b' { Phase-DnsChange; Phase-Stop; Phase-BrowserStop; Phase-Epoch; Phase-SecondAdapter; Phase-NetworkChange }
        'c' { Phase-Real }
        'e' { Phase-Gateway }
        'f' { Phase-Baseline; Add-IcmpRule; Phase-Final; Phase-FinalReal }
        'g' { Phase-Baseline; Add-IcmpRule; Phase-FinalMore }
        'd' { Phase-NotThere; Phase-Stall; Phase-Refusal; Phase-Onion; Phase-Stacks }
    }
}

# Refused UDP: Windows Firewall drops the "port unreachable" of the tunnel unless a rule lets it in.
function Add-IcmpRule {
    New-NetFirewallRule -Name 'e1icmp' -DisplayName 'e1icmp' -Direction Inbound -Protocol ICMPv4 -IcmpType 3 -LocalAddress 172.19.0.1, 198.19.255.1 -Action Allow | Out-Null
    New-NetFirewallRule -Name 'e1icmp6' -DisplayName 'e1icmp6' -Direction Inbound -Protocol ICMPv6 -IcmpType 1 -LocalAddress fdfe:dcba:9876::1 -Action Allow | Out-Null
}

$Browsers = @{
    chrome = @("$env:ProgramFiles\Google\Chrome\Application\chrome.exe", '--headless=new --disable-gpu --no-first-run --no-default-browser-check --disable-features=HttpsUpgrades,HttpsFirstBalancedModeAutoEnable --user-data-dir="{d}" {u}')
    edge = @("${env:ProgramFiles(x86)}\Microsoft\Edge\Application\msedge.exe", '--headless=new --disable-gpu --no-first-run --no-default-browser-check --disable-features=HttpsUpgrades,HttpsFirstBalancedModeAutoEnable --user-data-dir="{d}" {u}')
    firefox = @("$env:ProgramFiles\Mozilla Firefox\firefox.exe", '-headless -no-remote -profile "{d}" {u}')
}
# Starts every browser on an address of its own. {t} is its made-up name.
function Start-Browsers([string]$prefix, [string]$url) {
    $run = @()
    foreach ($b in $Browsers.Keys) {
        $id = "$prefix$b"
        $K[$id] = New-Token $id
        $script:R[$id] = [bool](Test-Path $Browsers[$b][0])
        if (-not $script:R[$id]) { continue }
        $d = "$Lab\work\$id"; New-Item -ItemType Directory -Force $d | Out-Null
        $run += Start-Hidden $Browsers[$b][0] $Browsers[$b][1].Replace('{d}', $d).Replace('{u}', $url.Replace('{t}', $K[$id]))
    }
    return $run
}
function Stop-Browsers($run) { foreach ($p in $run) { [void](Read-Program "$env:SystemRoot\System32\taskkill.exe" "/F /T /PID $($p.Id)" 10) } }
function Wait-TorSaw([string[]]$ids, [int]$times, [int]$seconds) {
    $end = [DateTime]::UtcNow.AddSeconds($seconds)
    while ([DateTime]::UtcNow -lt $end) {
        $text = Read-Shared "$Lab\work\tor.jsonl"
        if (@($ids | Where-Object { [regex]::Matches($text, $K[$_]).Count -lt $times }).Count -eq 0) { return }
        Start-Sleep -Milliseconds 500
    }
}

function Phase-Baseline {
    Say '--- without a tunnel'
    Invoke-Cases @(
        (Case 'n1' 'direct' 'gai|{t}.github.io'),
        (Case 'n2' 'direct' "udpdns|$NetDns|{t}.github.io|A"),
        (Case 'n3' 'direct' 'svc|{t}.onion|A'),
        (Case 'n4' 'direct' 'ntp|time.google.com|fam=4'),
        (Case 'n5' 'direct' 'stun|stun.l.google.com|19302'),
        (Case 'n6' 'direct' "tcp|$CountryIp|80"),
        (Case 'n7' 'direct' "tcp|$RangeIp|80"),
        (Case 'n8' 'direct' "tcp|$NetDns|80"),
        (Case 'n9' 'direct' 'gai|{t}'),
        (Case 'n10' 'direct' 'gai|{t}.local'),
        (Case 'n11' 'direct' 'svc|{t}.github.io|HTTPS'),
        (Case 'n12' 'direct' 'ntp|time.google.com|fam=6'),
        (Case 'n13' 'direct' 'ntp|ptbtime1.ptb.de|fam=4'),
        (Case 'n14' 'direct' 'flood|127.0.0.1|4445|3|timeout=300'),
        (Case 'n15' 'direct' 'tcp|127.0.0.1|4446')
    ) 15
}

function Phase-Whole {
    Say '--- whole computer'
    $t = Start-Tunnel 'whole' 100
    Add-NameBlock
    # Tor is not running yet: the bridge program and direct programs must work all the same.
    Invoke-Cases @(
        (Case 'e1' 'engine' 'tcp|{t}.github.io|80'),
        (Case 'e2' 'engine' 'ntp|time.google.com|fam=4'),
        (Case 'e3' 'engine' 'stun|stun.l.google.com|19302'),
        (Case 'e4' 'engine' 'udpdns|8.8.8.8|{t}.github.io|A'),
        (Case 'e5' 'engine' "udpdns|$NetDns|{t}.github.io|A|timeout=3000"),
        (Case 'd0' 'direct' 'tcp|{t}.github.io|80'),
        (Case 't0' 'tor' 'tcp|{t}.names.example|80')
    ) 12
    Start-FakeTor
    $cases = @(
        (Case 't1' 'tor' 'tcp|{t}.names.example|80'),
        (Case 't2' 'tor' 'udpdns|8.8.8.8|{t}.names.example|A'),
        (Case 't3' 'tor' "udpdns|$NetDns|{t}.names.example|A|timeout=3000"),
        (Case 't4' 'tor' 'tcpdns|8.8.8.8|{t}.names.example|A'),
        (Case 't5' 'tor' 'svc|{t}.names.example|TXT'),
        (Case 't6' 'tor' 'svc|{t}.names.example|SRV'),
        (Case 't7' 'tor' 'svc|{t}.names.example|MX'),
        (Case 't8' 'tor' 'svc|{t}.names.example|HTTPS'),
        (Case 't9' 'tor' 'svc|{t}.names.example|SVCB'),
        (Case 't10' 'tor' 'udpdns|8.8.8.8|{t}.names.example|HTTPS'),
        (Case 't11' 'tor' 'udpdns|8.8.8.8|{t}.names.example|TXT'),
        (Case 't12' 'tor' 'tcp|{t}.onion|80'),
        (Case 't13' 'tor' 'svc|{t}.onion|AAAA'),
        (Case 't26' 'tor' 'own|{t}.onion|80'),
        (Case 't14' 'tor' 'tcp|{t}.names.example|80|fam=6'),
        (Case 't15' 'tor' 'tcp|2606:4700:4700::1111|80'),
        (Case 't16' 'tor' "tcp|$RangeIp|80"),
        (Case 't17' 'tor' 'ntp|time.google.com|fam=4'),
        (Case 't18' 'tor' "tcp|$RangeIp|80|bind=$RealIp|timeout=4000"),
        (Case 't19' 'tor' 'gai|{t}'),
        (Case 't20' 'tor' 'gai|{t}.lan'),
        (Case 't21' 'tor' 'gai|{t}.local'),
        (Case 't22' 'tor' "gai|$env:COMPUTERNAME.$Suffix"),
        (Case 't23' 'tor' "udpdns|8.8.8.8|$env:COMPUTERNAME.$Suffix|A"),
        (Case 't24' 'tor' 'udpdns|127.0.0.1|{t}.names.example|A|timeout=2500'),
        (Case 't25' 'tor' 'svc|1.2.0.10.in-addr.arpa|PTR'),
        (Case 'd1' 'direct' 'tcp|{t}.github.io|80'),
        (Case 'd2' 'direct' 'tcp|{t}.github.io|80|fam=6'),
        (Case 'd3' 'direct' 'ntp|time.google.com|fam=4'),
        (Case 'd4' 'direct' 'ntp|time.google.com|fam=6'),
        (Case 'd5' 'direct' 'ntp|time.windows.com|fam=4'),
        (Case 'd6' 'direct' 'stun|stun.l.google.com|19302'),
        (Case 'd7' 'direct' 'udpdns|8.8.8.8|{t}.github.io|A'),
        (Case 'd8' 'direct' 'udpdns|8.8.8.8|{t}.names.example|TXT'),
        (Case 'd9' 'direct' "tcp|$RangeIp|80"),
        (Case 'b1' 'blocked' 'tcp|{t}.names.example|80'),
        (Case 'b2' 'blocked' "tcp|$RangeIp|80"),
        (Case 'b3' 'blocked' "tcp|$NetDns|80"),
        (Case 'b4' 'blocked' 'ntp|time.google.com|fam=4'),
        (Case 'b5' 'blocked' 'tcp|{t}.github.io|80|fam=6'),
        (Case 'd10' 'direct' "udpdns|$NetDns|{t}.github.io|A|timeout=3000"),
        (Case 'o1' 'other' 'tcp|{t}.names.example|80'),
        (Case 'o2' 'other' 'ntp|time.google.com|fam=4'),
        (Case 'a1' 'folder' 'tcp|{t}.names.example|80'),
        (Case 'a2' 'named' 'tcp|{t}.names.example|80'),
        (Case 'a3' 'folder' 'ntp|time.google.com|fam=4'),
        (Case 'bs1' 'blockedshort' 'tcp|{t}.names.example|80'),
        (Case 'p2' 'torshort' 'tcp|{t}.names.example|80'), (Case 'p2i' 'torshort' 'image')
    )
    $dns = Start-Hidden $Apps.other "dnsserver 127.0.0.1 53 $RealIp `"$Lab\work\home1.jsonl`""
    Invoke-Cases $cases 25
    $Apps['p1'] = $Apps.tor.ToUpperInvariant().Replace([string][char]0xDC, [string][char]0xFC)
    # through a linked folder and through a drive letter that stands for the folder
    & "$env:SystemRoot\System32\cmd.exe" /c mklink /J "$Lab\link" (Split-Path $Apps.tor) | Out-Null
    & "$env:SystemRoot\System32\subst.exe" X: (Split-Path $Apps.tor)
    $Apps['p3'] = "$Lab\link\TorApp.exe"; $Apps['p4'] = 'X:\TorApp.exe'
    $c = @(); foreach ($p in 'p1', 'p3', 'p4') { $c += (Case $p $p 'tcp|{t}.names.example|80'); $c += (Case "${p}i" $p 'image') }
    Invoke-Cases $c 8
    & "$env:SystemRoot\System32\subst.exe" X: /D
    $script:PingFrom = Epoch
    $K['i1'] = New-Token 'i1'
    $script:R['i0'] = Read-Program "$env:SystemRoot\System32\PING.EXE" '-n 2 -w 800 9.9.9.9' 10
    $script:R['i1'] = Read-Program "$env:SystemRoot\System32\PING.EXE" "-n 1 -w 800 $($K['i1']).names.example" 15
    $script:PingTo = Epoch
    if (-not $dns.HasExited) { $dns.Kill() }
    Phase-Browsers
    Remove-NameBlock
    Stop-Tunnel $t 'ctrlc'
}

function Phase-Browsers {
    $run = Start-Browsers 'w' 'http://{t}.names.example/'
    Wait-TorSaw @('wchrome', 'wedge', 'wfirefox') 1 35
    Stop-Browsers $run
}

function Phase-Counter {
    Say '--- counter tests with single parts switched off'
    $t = Start-Tunnel 'whole-loose' 50
    $c = @((Case 'l1' 'tor' "udpdns|$NetDns|{t}.names.example|A|timeout=3000"), (Case 'l2' 'tor' 'udpdns|8.8.8.8|{t}.names.example|A'), (Case 'l3' 'tor' 'tcp|{t}.names.example|80'))
    foreach ($i in 1..20) { $c += (Case "lm$i" 'tor' 'gai|{t}.names.example') }
    $dns = Start-Hidden $Apps.other "dnsserver 127.0.0.1 53 $RealIp `"$Lab\work\home2.jsonl`""
    $c += (Case 'l4' 'tor' 'udpdns|127.0.0.1|{t}.names.example|A|timeout=2500')
    Invoke-Cases $c 15
    if (-not $dns.HasExited) { $dns.Kill() }
    Stop-Tunnel $t 'ctrlc'

    $t = Start-Tunnel 'whole-noengine' 40
    Invoke-Cases @((Case 'c1' 'engine' 'tcp|{t}.github.io|80'), (Case 'c1b' 'engine' 'ntp|time.google.com|fam=4')) 10
    Stop-Tunnel $t 'ctrlc'

    $t = Start-Tunnel 'whole-nohttps' 40
    Invoke-Cases @((Case 'c2' 'tor' 'svc|{t}.names.example|HTTPS'), (Case 'c2b' 'tor' 'udpdns|8.8.8.8|{t}.names.example|HTTPS'),
        (Case 'c3' 'torshort' 'tcp|{t}.names.example|80'), (Case 'c4' 'blockedshort' 'tcp|{t}.names.example|80')) 10
    Stop-Tunnel $t 'ctrlc'

    foreach ($x in @(@('f1', 'whole'), @('f2', 'whole-drop'))) {
        $t = Start-Tunnel $x[1] 50
        $K[$x[0]] = New-Token $x[0]
        Invoke-Cases @((Case $x[0] 'blocked' "series|$($K[$x[0]]).names.example|80|70|30|timeout=6000")) 25
        Stop-Tunnel $t 'ctrlc'
    }

    $t = Start-Tunnel 'whole-v4only' 40
    Invoke-Cases @((Case 'v1' 'tor' 'tcp|2606:4700:4700::1111|80'), (Case 'v2' 'tor' 'gai|{t}.names.example'), (Case 'v3' 'tor' 'svc|{t}.names.example|AAAA'), (Case 'v4' 'direct' 'tcp|{t}.github.io|80')) 10
    Stop-Tunnel $t 'ctrlc'

    $t = Start-Tunnel 'lan-routed' 40
    Invoke-Cases @((Case 'r1' 'blocked' "tcp|$NetDns|80|timeout=4000"), (Case 'r2' 'tor' "tcp|$NetDns|80|timeout=4000"), (Case 'r3' 'direct' 'tcp|{t}.github.io|80'),
        (Case 'r4' 'direct' "udpdns|$NetDns|{t}.github.io|A|timeout=3000"), (Case 'r5' 'tor' "udpdns|$NetDns|{t}.names.example|A|timeout=3000")) 10
    Stop-Tunnel $t 'ctrlc'
}

function Phase-Sites {
    Say '--- rules for sites'
    $de = 'ip-' + $CountryIp.Replace('.', '-'); $rg = 'ip-' + $RangeIp.Replace('.', '-')
    foreach ($v in '', '_ask') {
        $t = Start-Tunnel $(if ($v) { 'sites-ask' } else { 'sites' }) 60
        Invoke-Cases @(
            (Case "s1$v" 'tor' "tcp|{t}.$de.names.example|80"),
            (Case "s2$v" 'tor' 'tcp|{t}.ip-93-184-215-14.names.example|80'),
            (Case "s3$v" 'tor' "tcp|{t}.$rg.names.example|80"),
            (Case "s4$v" 'tor' "tcp|$CountryIp|80"),
            (Case "s5$v" 'tor' 'tcp|{t}.doubleclick.net|80'),
            (Case "s6$v" 'direct' 'tcp|{t}.doubleclick.net|80'),
            (Case "s7$v" 'tor' 'tcp|{t}.github.io|80'),
            (Case "s8$v" 'tor' 'tcp|{t}.both.example|80'),
            (Case "s9$v" 'tor' 'tcp|{t}.ip-203-0-113-9.names.example|80'),
            (Case "s10$v" 'tor' 'own|{t}.onion|80'),
            (Case "s11$v" 'tor' 'tcp|1.1.1.1|80|host={t}.doubleclick.net'),
            (Case "s12$v" 'tor' 'tcp|nx-{t}.names.example|80'),
            (Case "s13$v" 'tor' 'ntp|{t}.ip-192-53-103-108.names.example|fam=4'),
            (Case "s15$v" 'tor' 'ntp|time.google.com|fam=4'),
            (Case "s14$v" 'tor' "tcp|{t}.$de.names.example|80|fam=6"),
            (Case "sd1$v" 'direct' 'tcp|www.heise.de|80'),
            (Case "sd2$v" 'direct' 'tcp|{t}.github.io|80'),
            (Case "sd3$v" 'direct' 'ntp|time.google.com|fam=4'),
            (Case "sd4$v" 'direct' 'ntp|time.google.com|fam=6'),
            (Case "so1$v" 'other' "tcp|{t}.$de.names.example|80")
        ) 15
        Stop-Tunnel $t 'ctrlc'
    }
    $t = Start-Tunnel 'sites-noresolve' 40
    Invoke-Cases @(
        (Case 'x1' 'tor' "tcp|{t}.$de.names.example|80"), (Case 'x2' 'tor' "tcp|{t}.$rg.names.example|80"),
        (Case 'x3' 'tor' 'tcp|1.1.1.1|80|host={t}.doubleclick.net'), (Case 'x4' 'tor' 'tcp|{t}.ip-203-0-113-9.names.example|80')
    ) 10
    Stop-Tunnel $t 'ctrlc'
    $t = Start-Tunnel 'sites-blocked' 40
    Invoke-Cases @((Case 'y1' 'tor' "tcp|{t}.$de.names.example|80"), (Case 'y2' 'direct' 'tcp|www.heise.de|80'), (Case 'y3' 'direct' 'tcp|{t}.github.io|80'), (Case 'y4' 'direct' "tcp|$CountryIp|80")) 10
    Stop-Tunnel $t 'ctrlc'
}

function Phase-Some {
    Say '--- only some programs'
    $t = Start-Tunnel 'some' 60
    Invoke-Cases @(
        (Case 'm1' 'tor' 'tcp|{t}.names.example|80'), (Case 'm2' 'other' 'tcp|{t}.github.io|80'), (Case 'm3' 'other' 'ntp|time.google.com|fam=4'),
        (Case 'm4' 'tor' 'ntp|time.google.com|fam=4'), (Case 'm5' 'tor' 'udpdns|8.8.8.8|{t}.names.example|A'), (Case 'm6' 'blocked' 'tcp|{t}.github.io|80'),
        (Case 'm7' 'other' 'svc|{t}.names.example|TXT'), (Case 'm8' 'other' 'ntp|time.google.com|fam=6')
    ) 12
    $K['m9'] = New-Token 'm9'
    $script:R['m9'] = Read-Program "$env:SystemRoot\System32\PING.EXE" "-n 2 -w 700 $($K['m9']).github.io" 15
    Stop-FakeTor
    Invoke-Cases @((Case 'm10' 'other' 'tcp|{t}.github.io|80'), (Case 'm11' 'other' 'svc|{t}.names.example|TXT')) 20
    Start-FakeTor
    Stop-Tunnel $t 'ctrlc'
    foreach ($x in @(@('fk', 'some', 4450), @('fu', 'some-unknown', 4460), @('fw', 'whole', 4470))) {
        $t = Start-Tunnel $x[1] 40
        $c = @(); $n = 0
        foreach ($p in 'tor', 'blocked', $(if ($x[1] -eq 'whole') { 'direct' } else { 'other' })) { $n++; $c += (Case "$($x[0])$n" $p "fire|9.9.9.9|$($x[2] + $n)|40"); $c += (Case "$($x[0])h$n" $p "fire|9.9.9.9|$($x[2] + $n + 5)|40|hold=10") }
        Invoke-Cases $c 10
        Start-Sleep -Milliseconds 500
        Stop-Tunnel $t 'ctrlc'
    }
    $t = Start-Tunnel 'some-noicmp' 30
    $K['m12'] = New-Token 'm12'
    $script:PingIcmpFrom = Epoch
    $script:R['m12'] = Read-Program "$env:SystemRoot\System32\PING.EXE" "-n 2 -w 700 $($K['m12']).github.io" 15
    $script:PingIcmpTo = Epoch
    Stop-Tunnel $t 'ctrlc'
}

function Phase-DnsChange {
    Say '--- another DNS server while the tunnel is up'
    Start-FakeTor
    $t = Start-Tunnel 'whole' 120
    $script:DnsSteps = @()
    foreach ($step in @(@('google', '8.8.8.8'), @('back', $null), @('own', '127.0.0.1'), @('back2', $null))) {
        $home2 = $null
        if ($step[0] -eq 'own') { $home2 = Start-Hidden $Apps.other "dnsserver 127.0.0.1 53 $RealIp `"$Lab\work\home3.jsonl`"" }
        $at = Epoch
        if ($step[1]) { Set-DnsClientServerAddress -InterfaceIndex $IfIndex -ServerAddresses $step[1] } else { Set-DnsClientServerAddress -InterfaceIndex $IfIndex -ResetServerAddresses }
        $done = Epoch
        $ids = @()
        for ($i = 0; $i -lt 12; $i++) {
            $id = "g$($step[0])$i"; $ids += $id
            $s = [Diagnostics.Stopwatch]::StartNew()
            Invoke-Cases @((Case $id 'direct' 'tcp|{t}.github.io|80|timeout=2500')) 6
            if ($s.ElapsedMilliseconds -lt 700) { Start-Sleep -Milliseconds (700 - $s.ElapsedMilliseconds) }
        }
        if ($step[0] -eq 'own') { Invoke-Cases @((Case 'h1' 'tor' 'gai|{t}.lan'), (Case 'h2' 'tor' 'gai|{t}'), (Case 'h3' 'tor' 'udpdns|8.8.8.8|{t}|A')) 14
            # the tunnel's own adapter gets the search domain of the network
            Set-DnsClient -InterfaceAlias $t.iface -ConnectionSpecificSuffix 'lan'
            Start-Sleep -Milliseconds 500
            Invoke-Cases @((Case 'h4' 'tor' 'gai|{t}'), (Case 'h5' 'direct' 'gai|{t}'), (Case 'h6' 'tor' 'gai|{t}.lan')) 14
            Invoke-Cases @((Case 'h11' 'tor' 'gai|nx-{t}'), (Case 'h12' 'tor' 'gai|nx-{t}.lan')) 14
            # and in addition the Windows policy that sends every name to the DNS server of the tunnel
            Add-NamePolicy
            Invoke-Cases @((Case 'h7' 'tor' 'gai|{t}'), (Case 'h8' 'tor' 'gai|{t}.lan'), (Case 'h9' 'tor' 'gai|{t}.names.example'), (Case 'h10' 'tor' 'tcp|{t}.names.example|80')) 14
            Remove-NamePolicy
        }
        $script:DnsSteps += , @($step[0], $step[1], $at, $done, $ids)
        if ($home2 -and -not $home2.HasExited) { $home2.Kill() }
    }
    Stop-Tunnel $t 'ctrlc'
}

function Phase-Stop {
    Say '--- fake addresses after the stop'
    $script:Stops = @()
    foreach ($s in @(@('ttl600', 'kill', $false), @('ttl600', 'ctrlc', $false), @('ttl600', 'kill', $true), @('ttl1', 'kill', $false), @('ttl0', 'kill', $false), @('ttl1', 'ctrlc', $false, 'before'), @('ttl1', 'kill', $false, 'late'))) {
        $no = $script:Stops.Count + 1
        $t = Start-Tunnel $s[0] 40
        if ($s[3]) { Add-NamePolicy }
        $w = @()
        foreach ($app in 'direct', 'tor') {
            $id = "k$no$app"; $K[$id] = New-Token $id
            $w += Start-Hidden $Apps[$app] "watch $($K[$id]).github.io 80 20 `"$Lab\work\$id.jsonl`""
        }
        Start-Sleep -Seconds 4
        $cacheUp = @(Get-DnsClientCache -ErrorAction SilentlyContinue | Where-Object { $_.Entry -match "k${no}(direct|tor)z" -and $_.Data } | ForEach-Object { "$($_.Data) ttl $($_.TimeToLive)" })
        if ($s[3] -eq 'before') { Remove-NamePolicy }
        Stop-Tunnel $t $s[1]
        if ($s[3] -eq 'late') { Start-Sleep -Seconds 3; Remove-NamePolicy }
        $flushed = $null
        if ($s[2]) { & $Apps.other flush | Out-Null; $flushed = Epoch }
        $cache = @(Get-DnsClientCache -ErrorAction SilentlyContinue | Where-Object { $_.Entry -match "k${no}(direct|tor)z" -and $_.Data } | ForEach-Object { "$($_.Data) ttl $($_.TimeToLive)" })
        foreach ($p in $w) { if (-not $p.WaitForExit(22000)) { $p.Kill() } }
        $script:Stops += , @($s, $t, $cache, $flushed, $no, $cacheUp)
    }
}

function Phase-BrowserStop {
    Say '--- browsers with an open page while the tunnel is stopped'
    Start-FakeTor
    $script:BrowserStops = @()
    foreach ($how in 'ctrlc', 'kill') {
        $t = Start-Tunnel 'whole' 115
        $run = Start-Browsers "v$how" 'http://{t}.github.io/hold'
        Wait-TorSaw @("v${how}chrome", "v${how}edge", "v${how}firefox") 5 80
        Stop-Tunnel $t $how
        Start-Sleep -Seconds 75
        Stop-Browsers $run
        $script:BrowserStops += , @($how, $t)
    }
}

function Phase-Epoch {
    Say '--- old fake addresses in a new tunnel'
    $t = Start-Tunnel 'ttl1' 30
    Invoke-Cases @((Case 'q1' 'tor' 'gai|{t}.names.example')) 6
    Stop-Tunnel $t 'ctrlc'
    $old = @($R['q1'].res | Where-Object { $_ -like '198.*' })[0]
    $script:R['qold'] = $old
    $old6 = @($R['q1'].res | Where-Object { $_ -like 'fdfe:*' })[0]
    foreach ($c in 'ttl1', 'epoch1') {
        $t = Start-Tunnel $c 30
        $many = @(); foreach ($i in 1..30) { $many += (Case "q$c$i" 'other' 'gai|{t}.names.example') }
        Invoke-Cases $many 8
        if ($old) { Invoke-Cases @((Case "qh$c" 'tor' "tcp|$old|80"), (Case "qi$c" 'tor' "tcp|$old6|80")) 8 }
        Stop-Tunnel $t 'ctrlc'
    }
}

function Phase-SecondAdapter {
    Say '--- a second network adapter'
    Start-FakeTor
    $script:R['adapter'] = & $Apps.other loopadapter
    Start-Sleep -Seconds 2
    $a = Get-NetAdapter -ErrorAction SilentlyContinue | Where-Object { $_.InterfaceDescription -like '*Loopback*' } | Select-Object -First 1
    $script:SecondSteps = @()
    if (-not $a) { Say "no second adapter: $($R['adapter'])"; return }
    New-NetIPAddress -InterfaceIndex $a.ifIndex -IPAddress 10.77.0.2 -PrefixLength 24 | Out-Null
    Set-DnsClientServerAddress -InterfaceIndex $a.ifIndex -ServerAddresses 10.77.0.53
    Set-NetIPInterface -InterfaceIndex $a.ifIndex -AddressFamily IPv4 -InterfaceMetric 2000
    Start-Sleep -Seconds 1
    $t = Start-Tunnel 'whole' 110
    foreach ($step in 'no gateway', 'gateway, worse metric', 'gateway, better adapter metric but worse route', 'adapter gone again') {
        if ($step -like '*but worse route') { Set-NetIPInterface -InterfaceIndex $a.ifIndex -AddressFamily IPv4 -InterfaceMetric 1; Set-NetRoute -InterfaceIndex $a.ifIndex -DestinationPrefix '0.0.0.0/0' -RouteMetric 9000; Start-Sleep -Seconds 7 }
        if ($step -like '*worse metric') { New-NetRoute -InterfaceIndex $a.ifIndex -DestinationPrefix '0.0.0.0/0' -NextHop 10.77.0.1 -RouteMetric 500 | Out-Null; Start-Sleep -Seconds 7 }
        if ($step -like 'adapter*') { Disable-NetAdapter -Name $a.Name -Confirm:$false; Start-Sleep -Seconds 7 }
        $n = $script:SecondSteps.Count; $ids = @()
        foreach ($i in 1..5) { $id = "u$n$i"; $ids += $id; Invoke-Cases @((Case $id 'direct' 'tcp|{t}.github.io|80|timeout=9000'), (Case "${id}t" 'tor' 'tcp|{t}.names.example|80')) 14 }
        $script:SecondSteps += , @($step, $ids)
    }
    Stop-Tunnel $t 'ctrlc'
}

function Phase-NetworkChange {
    Say '--- the network goes away and comes back'
    Start-FakeTor
    $t = Start-Tunnel 'whole' 100
    $name = (Get-NetAdapter -InterfaceIndex $IfIndex).Name
    [IO.File]::WriteAllText("$Lab\work\renew.cmd", "ping -n 3 127.0.0.1 >nul`r`nipconfig /release `"$name`"`r`nping -n 6 127.0.0.1 >nul`r`nipconfig /renew `"$name`"`r`n")
    $script:NetFrom = Epoch
    $p = Start-Hidden "$env:SystemRoot\System32\cmd.exe" "/c `"$Lab\work\renew.cmd`"" "$Lab\work"
    $script:NetIds = @(); $script:NetBack = $null; $script:NetGone = $null
    $end = (Epoch) + 45
    while ((Epoch) -lt $end) {
        $has = @(Get-NetIPAddress -InterfaceIndex $IfIndex -AddressFamily IPv4 -ErrorAction SilentlyContinue | Where-Object { $_.IPAddress -eq $RealIp -and $_.AddressState -eq 'Preferred' }).Count -gt 0
        if (-not $has -and -not $script:NetGone) { $script:NetGone = Epoch }
        if ($has -and $script:NetGone -and -not $script:NetBack) { $script:NetBack = Epoch; $end = (Epoch) + 14 }
        $id = "j$($script:NetIds.Count)"; $script:NetIds += $id
        Invoke-Cases @((Case $id 'direct' 'tcp|{t}.github.io|80|timeout=2000'), (Case "${id}t" 'tor' 'tcp|{t}.names.example|80|timeout=2000')) 5
        Start-Sleep -Milliseconds 300
    }
    if (-not $p.HasExited) { [void]$p.WaitForExit(20000) }
    Stop-Tunnel $t 'ctrlc'
}

# ---- questions that came up in the first run -----------------------------------------------------
function Phase-NotThere {
    Say '--- names and records that do not exist'
    $list = @(@('txt', 'svc|nx-{t}.names.example|TXT'), @('srv', 'svc|nx-{t}.names.example|SRV'), @('lan', 'gai|{t}.lan'), @('ptr', 'svc|1.2.0.10.in-addr.arpa|PTR'), @('nodot', 'gai|{t}'), @('local', 'gai|{t}.local'))
    $script:NotThere = @()
    Start-FakeTor
    foreach ($v in @(@('none', ''), @('plain', 'whole-nonx'), @('empty', 'whole'), @('emptyblock', 'whole'), @('policy', 'whole-nonx'), @('both', 'whole'), @('loose', 'whole-loose'), @('loosepolicy', 'whole-loose'))) {
        $t = $null
        if ($v[1]) { $t = Start-Tunnel $v[1] 60 }
        if ($v[0] -match 'policy|both') { Add-NamePolicy }
        if ($v[0] -like '*block') { Add-NameBlock }
        $c = @(); foreach ($x in $list) { $c += (Case "nt$($v[0])$($x[0])" 'tor' $x[1]) }
        if ($v[0] -like 'loose*') { foreach ($i in 1..20) { $c += (Case "nm$($v[0])$i" 'tor' 'gai|{t}.names.example') } }
        Invoke-Cases $c 20
        if ($v[0] -match 'policy|both') { Remove-NamePolicy }
        if ($v[0] -like '*block') { Remove-NameBlock }
        if ($t) { Stop-Tunnel $t 'ctrlc' }
        $script:NotThere += $v[0]
    }
}

function Phase-Stall {
    Say '--- a Tor that does not answer: what happens to the direct programs'
    Start-FakeTor
    foreach ($v in 'sites-inloop', 'sites', 'sites-ask', 'sites-sniff', 'whole') {
        $t = Start-Tunnel $v 60
        $n = $v -replace '\W', ''
        [IO.File]::WriteAllText("$Lab\work\tor.jsonl.hang", 'x')
        $c = @()
        foreach ($i in 1..4) { $c += (Case "ha$n$i" 'tor' 'tcp|{t}.names.example|80|timeout=5000') }
        $c += (Case "hu$n" 'tor' 'ntp|{t}.names.example|timeout=2000')
        foreach ($i in 1..4) { $c += (Case "hd$n$i" 'direct' "wait|$($i * 700)|tcp|{t}.github.io|80|timeout=20000") }
        $c += (Case "hn$n" 'direct' 'wait|1000|ntp|time.google.com|fam=4|timeout=9000')
        Invoke-Cases $c 42
        Remove-Item "$Lab\work\tor.jsonl.hang"
        Stop-Tunnel $t 'ctrlc'
    }
}

function Get-IcmpCount { $g = [System.Net.NetworkInformation.IPGlobalProperties]::GetIPGlobalProperties(); return @($g.GetIcmpV4Statistics().DestinationUnreachableMessagesReceived, $g.GetIcmpV6Statistics().DestinationUnreachableMessagesReceived) }
function Phase-Refusal {
    Say '--- refused UDP: does the program notice'
    $script:FirewallBefore = @(Get-NetFirewallProfile | Select-Object Name, Enabled)
    $script:R['firewall'] = @($FirewallBefore | ForEach-Object { "$($_.Name) $($_.Enabled)" }) -join ', '
    $script:R['adapterprofile'] = 'unknown'
    Start-FakeTor
    foreach ($v in @(@('fw', 'whole'), @('nofw', 'whole'), @('rule', 'whole'), @('mixed', 'whole-mixed'), @('mixedrule', 'whole-mixed'))) {
        $t = Start-Tunnel $v[1] 50
        if ($v[0] -eq 'fw') { $script:R['adapterprofile'] = (@(Get-NetConnectionProfile -ErrorAction SilentlyContinue | ForEach-Object { "$($_.InterfaceAlias): $($_.NetworkCategory)" }) -join ', ') }
        if ($v[0] -eq 'nofw') { Set-NetFirewallProfile -All -Enabled False }
        if ($v[0] -like '*rule') { Add-IcmpRule }
        $before = Get-IcmpCount
        Invoke-Cases @((Case "r4$($v[0])" 'other' 'flood|9.9.9.9|4444|5|timeout=400'), (Case "r6$($v[0])" 'other' 'flood|2620:fe::fe|4444|5|timeout=400'), (Case "rn$($v[0])" 'other' "flood|$(New-Token 'rf').names.example|4444|5|timeout=400")) 15
        $after = Get-IcmpCount
        $script:R["rc$($v[0])"] = "$($after[0] - $before[0]) / $($after[1] - $before[1])"
        if ($v[0] -eq 'nofw') { foreach ($f in $FirewallBefore) { Set-NetFirewallProfile -Name $f.Name -Enabled $f.Enabled } }
        if ($v[0] -like '*rule') { Remove-NetFirewallRule -Name 'e1icmp', 'e1icmp6' }
        Stop-Tunnel $t 'ctrlc'
    }
}

function Phase-Onion {
    Say '--- ways for .onion on Windows'
    Start-FakeTor
    $t = Start-Tunnel 'whole-proxy' 150
    Invoke-Cases @((Case 'on1' 'tor' 'gai|{t}.onion'), (Case 'on2' 'tor' 'own|{t}.onion|80'), (Case 'on3' 'tor' 'own|{t}.onion|80|type=AAAA'), (Case 'on4' 'direct' 'own|{t}.onion|80'), (Case 'on5' 'blocked' 'own|{t}.onion|80')) 12
    foreach ($ns in '.onion', '.') {
        Add-DnsClientNrptRule -Namespace $ns -NameServers '172.19.0.2'; & $Apps.other flush | Out-Null; Start-Sleep -Seconds 1
        $n = if ($ns -eq '.') { 'all' } else { 'onion' }
        Invoke-Cases @((Case "op$n" 'tor' 'gai|{t}.onion'), (Case "oq$n" 'tor' 'svc|{t}.onion|A'), (Case "or$n" 'tor' 'gai|{t}.names.example')) 15
        Remove-NamePolicy
    }
    # A proxy file for .onion alone, in the proxy settings of Windows
    $pac = Start-Hidden $Apps.watchdog 'pac 19082 127.0.0.1:19081'
    $key = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Internet Settings'
    Set-ItemProperty $key AutoConfigURL 'http://127.0.0.1:19082/onion.pac'
    foreach ($id in 'ow1', 'ow2') { $K[$id] = New-Token $id }
    foreach ($x in @(@('ow1', 'onion'), @('ow2', 'names.example'))) {
        try { $w = New-Object Net.WebClient; $script:R[$x[0]] = "$($w.DownloadString("http://$($K[$x[0]]).$($x[1])/")) X-Login $($w.ResponseHeaders['X-Login'])" } catch { $script:R[$x[0]] = $_.Exception.Message }
    }
    $run = Start-Browsers 'x' 'http://{t}.onion/'
    Wait-TorSaw @('xchrome', 'xedge', 'xfirefox') 1 35
    Stop-Browsers $run
    Remove-ItemProperty $key AutoConfigURL
    if (-not $pac.HasExited) { $pac.Kill() }
    $K['ow3'] = New-Token 'ow3'
    $script:R['ow3'] = Read-Program "$env:SystemRoot\System32\curl.exe" "-s -S --max-time 8 -x http://127.0.0.1:19081 http://$($K['ow3']).onion/" 12
    Stop-Tunnel $t 'ctrlc'
}

# Windows watches the gateway of every route ("dead gateway detection"). When many connections through it do not
# come up it takes the next route, and that is the real adapter. Does that happen to the gateway of the tunnel?
function Phase-Gateway {
    Say '--- does Windows leave the tunnel when connections fail'
    Start-FakeTor
    $script:Gateway = @()
    [void](& $Apps.other loopadapter)
    foreach ($v in @(
            @('calm', 'final-plain', 'none', '', 'stay'), @('blocked', 'final-plain', 'blocked', '', 'stay'), @('gone', 'final-plain', 'gone', '', 'stay'), @('hang', 'final-plain', 'hang', '', 'stay'),
            @('long', 'final-plain', 'long', '', 'stay'), @('six', 'final-plain', 'blocked6', 'six', 'stay'),
            @('oneblocked', 'whole-one', 'blocked', '', 'leave'), @('onesix', 'whole-one', 'blocked6', 'six', 'leave'))) {
        $n = $v[0]
        if ($v[3] -like '*off') { Set-NetIPv4Protocol -DeadGatewayDetection Disabled; Set-NetIPv6Protocol -DeadGatewayDetection Disabled }
        if ($v[3] -like 'six*') {
            # a second way out for IPv6, because the network of this machine has none
            $a = Get-NetAdapter -ErrorAction SilentlyContinue | Where-Object { $_.InterfaceDescription -like '*Loopback*' } | Select-Object -First 1
            if ($a) {
                New-NetIPAddress -InterfaceIndex $a.ifIndex -IPAddress 'fd00:e1::2' -PrefixLength 64 -ErrorAction SilentlyContinue | Out-Null
                New-NetNeighbor -InterfaceIndex $a.ifIndex -IPAddress 'fd00:e1::1' -LinkLayerAddress '020000000001' -ErrorAction SilentlyContinue | Out-Null
                New-NetRoute -InterfaceIndex $a.ifIndex -DestinationPrefix '::/0' -NextHop 'fd00:e1::1' -RouteMetric 500 -ErrorAction SilentlyContinue | Out-Null
                Start-Sleep -Seconds 2
            }
        }
        $t = Start-Tunnel $v[1] 110
        $from = Epoch
        $K["gs$n"] = New-Token "gs$n"; $name = "$($K["gs$n"]).names.example"
        switch ($v[2]) {
            'blocked' { Invoke-Cases @((Case "gs$n" 'blocked' "series|$name|80|40|30|fam=4|timeout=4000")) 14 }
            'blocked6' { Invoke-Cases @((Case "gs$n" 'blocked' "series|$name|80|40|30|fam=6|timeout=4000")) 14 }
            'few' { Invoke-Cases @((Case "gs$n" 'blocked' "series|$name|80|12|100|fam=4|timeout=4000")) 14 }
            'five' { Invoke-Cases @((Case "gs$n" 'blocked' "series|$name|80|5|100|fam=4|timeout=4000")) 14 }
            'slowly' { Invoke-Cases @((Case "gs$n" 'blocked' "series|$name|80|15|1500|fam=4|timeout=4000")) 34 }
            'long' {
                foreach ($i in 1..3) { Invoke-Cases @((Case "gs$n" 'blocked' "series|n$i-$name|80|40|30|fam=4|timeout=4000")) 14 }
                Stop-FakeTor; Invoke-Cases @((Case "gs$n" 'tor' "series|t-$name|80|40|30|fam=4|timeout=4000")) 14; Start-FakeTor
            }
            'gone' { Stop-FakeTor; Invoke-Cases @((Case "gs$n" 'tor' "series|$name|80|40|30|fam=4|timeout=4000")) 14; Start-FakeTor }
            'hang' {
                [IO.File]::WriteAllText("$Lab\work\tor.jsonl.hang", 'x')
                Invoke-Cases @((Case "gs$n" 'tor' "series|$name|80|40|30|fam=4|timeout=8000")) 16
                Remove-Item "$Lab\work\tor.jsonl.hang"; Stop-FakeTor; Start-FakeTor
            }
        }
        if ($v[3] -eq 'late') { Set-NetIPv4Protocol -DeadGatewayDetection Disabled }
        Start-Sleep -Milliseconds 500
        Invoke-Cases @(
            (Case "ga$n" 'tor' "tcp|$RangeIp|80|timeout=3000"), (Case "gb$n" 'tor' 'tcp|{t}.names.example|80|fam=4|timeout=3000'),
            (Case "gd$n" 'direct' 'tcp|{t}.github.io|80|fam=4|timeout=3000'), (Case "ge$n" 'tor' 'tcp|{t}.names.example|80|fam=6|timeout=3000'),
            (Case "gf$n" 'tor' 'flood|9.9.9.9|4444|2|timeout=300')) 9
        $target = if ($v[3] -like 'six*') { '2606:4700:4700::1111' } else { $RangeIp }
        $way = @(Find-NetRoute -RemoteIPAddress $target -ErrorAction SilentlyContinue | Where-Object { $_.NextHop } | Select-Object -First 1)
        $script:R["gr$n"] = if ($way) { $(if ($way[0].InterfaceAlias -eq $t.iface) { 'tunnel' } else { 'NOT the tunnel' }) } else { 'none' }
        $polls = @()
        if ($n -in 'long', 'oneblocked', 'onelate') {
            foreach ($i in 1..$(if ($n -eq 'oneblocked') { 12 } else { 3 })) {
                $id = "gp$n$i"; $at = Epoch
                Invoke-Cases @((Case $id 'tor' "tcp|$RangeIp|80|timeout=1500")) 4
                $polls += , @($id, [Math]::Round($at - $from)); Start-Sleep -Seconds 3
            }
        }
        $to = Epoch
        Stop-Tunnel $t 'ctrlc'
        if ($v[3] -like '*off' -or $v[3] -eq 'late') { Set-NetIPv4Protocol -DeadGatewayDetection Enabled; Set-NetIPv6Protocol -DeadGatewayDetection Enabled }
        $script:Gateway += , @($n, $v[1], $v[2], $v[3], $from, $to, $polls, $v[4])
    }
}

function Phase-Stacks {
    Say '--- the three network stacks of sing-box: start, speed, strict Windows Firewall'
    Start-FakeTor
    $script:Stacks = @()
    foreach ($x in @(@('gvisor', 'whole'), @('mixed', 'whole-mixed'), @('system', 'whole-system'))) {
        foreach ($i in 1..7) {
            $t = Start-Tunnel $x[1] 40
            $c = @(); foreach ($n in 1..3) { $c += (Case "sk$($x[0])$i$n" 'tor' 'tcp|{t}.names.example|80'); $c += (Case "sl$($x[0])$i$n" 'direct' 'tcp|{t}.github.io|80') }
            Invoke-Cases $c 9
            if ($i -eq 6) {
                $K["sd$($x[0])"] = New-Token 'sd'
                Invoke-Cases @((Case "sd$($x[0])" 'tor' "down|$($K["sd$($x[0])"]).names.example|80|timeout=20000")) 30
                # Windows Firewall set to "block all incoming connections, also those of allowed programs"
                Set-NetFirewallProfile -All -AllowInboundRules False
                Start-Sleep -Milliseconds 500
                Invoke-Cases @((Case "sf$($x[0])" 'tor' 'tcp|{t}.names.example|80|timeout=5000'), (Case "sg$($x[0])" 'direct' 'tcp|{t}.github.io|80|timeout=5000'), (Case "sh$($x[0])" 'direct' 'ntp|time.google.com|fam=4|timeout=3000')) 9
                Set-NetFirewallProfile -All -AllowInboundRules NotConfigured
            }
            Stop-Tunnel $t 'ctrlc'
            if ($x[0] -eq 'gvisor') { $script:R['fwrule'] = @(Get-NetFirewallRule -ErrorAction SilentlyContinue | Where-Object { $_.DisplayName -like 'sing-tun*' }).Count }
        }
    }
}

function Start-Tor([string]$kind) {
    $d = "$Lab\work\tor-$kind"; New-Item -ItemType Directory -Force $d | Out-Null
    $port = if ($kind -eq 'snow') { 19151 } else { 19150 }
    $rc = @("SocksPort 127.0.0.1:$port", "DataDirectory $d", "GeoIPFile $Lab\tor\data\geoip", "GeoIPv6File $Lab\tor\data\geoip6", "Log notice file $d\notice.log")
    if ($kind -eq 'snow') {
        $pt = [IO.File]::ReadAllText("$Lab\tor\tor\pluggable_transports\pt_config.json") | ConvertFrom-Json
        $rc += 'UseBridges 1'; $rc += 'ClientTransportPlugin snowflake exec pluggable_transports\lyrebird.exe'
        $rc += @($pt.bridges.snowflake | ForEach-Object { "Bridge $_" })
        $script:Real.snowLines = @($pt.bridges.snowflake).Count
    }
    if ($kind -eq 'second') { $rc += 'DNSPort 127.0.0.1:19153', 'AutomapHostsOnResolve 1', 'AutomapHostsSuffixes .', 'VirtualAddrNetworkIPv4 100.64.0.0/10' }
    [IO.File]::WriteAllLines("$d\torrc", [string[]]$rc)
    $script:Real["at$kind"] = Epoch
    $script:Real["p$kind"] = Start-Hidden $TorExe "-f `"$d\torrc`"" (Split-Path $TorExe)
}
function Wait-Tor([string]$kind, [int]$seconds) {
    while ((Epoch) - $Real["at$kind"] -lt $seconds) {
        if ((Read-Shared "$Lab\work\tor-$kind\notice.log") -match 'Bootstrapped 100%') { $script:Real[$kind] = [Math]::Round((Epoch) - $Real["at$kind"], 1); break }
        Start-Sleep -Milliseconds 250
    }
    $script:Real["last$kind"] = @([regex]::Matches((Read-Shared "$Lab\work\tor-$kind\notice.log"), 'Bootstrapped (\d+)%') | ForEach-Object { $_.Groups[1].Value })[-1]
}
function Stop-Tor([string]$kind) { $p = $Real["p$kind"]; if ($p -and -not $p.HasExited) { [void](Read-Program "$env:SystemRoot\System32\taskkill.exe" "/F /T /PID $($p.Id)" 10) } }
# A direct program that opens a page every second while Tor is starting.
function Start-Series([string]$id, [int]$count = 20) {
    $K[$id] = New-Token $id
    [IO.File]::WriteAllLines("$Lab\work\$id.in", [string[]]@("$id|series|$($K[$id]).github.io|80|$count|1000|timeout=12000"))
    return Start-Hidden $Apps.direct "batch `"$Lab\work\$id.in`" `"$Lab\work\$id.out`""
}
function Read-Series($p, [string]$id) {
    if (-not $p.WaitForExit(40000)) { $p.Kill() }
    if (Test-Path "$Lab\work\$id.out") { $o = [IO.File]::ReadAllText("$Lab\work\$id.out") | ConvertFrom-Json; $script:R[$id] = $o.r }
}
# A way through the Tor network can fail once: up to three tries, each with a new connection.
function Read-Check([string]$file, [string]$arguments) {
    $failed = @()
    foreach ($i in 1..3) { $o = Read-Program $file $arguments 45; if ($o -match 'IsTor') { break }; $failed += $o }
    return $o + $(if ($failed.Count) { " (failed tries before: $($failed.Count), $($failed -join ' / '))" })
}
function Get-Times { return (@(foreach ($n in 'www.example.com', 'www.iana.org', 'www.debian.org', 'www.kernel.org') { $r = Ask 'tor' "tcp|$n|80|timeout=20000"; "$($r.ms)" + $(if ($r.err) { ' ' + $r.err }) }) -join ', ') }

function Phase-Real {
    Say '--- the real Tor'
    $script:Real = @{}
    $curl = "$env:SystemRoot\System32\curl.exe"
    $onion = '2gzyxa5ihm7nsggfxnu52rck2vv4rvmdlkiu3zzui5du4xyclen53wid.onion'
    Start-Tor 'none'; Wait-Tor 'none' 60; Stop-Tor 'none'

    # The order with the block: the tunnel first, Tor after it.
    $t = Start-Tunnel 'real-plain' 330 $false
    $s = Start-Series 'zs1'
    Start-Tor 'plain'; Start-Tor 'snow'
    Wait-Tor 'plain' 90
    Read-Series $s 'zs1'
    $script:Real.timesPlain = Get-Times
    $script:Real.viaPlain = Read-Check $curl '-s -S --max-time 40 https://check.torproject.org/api/ip'
    Wait-Tor 'snow' 130
    if ($Real.snow) { $script:Real.viaSnow = Read-Program $curl '-s -S --max-time 30 -x socks5h://127.0.0.1:19151 https://check.torproject.org/api/ip' 35 }
    $log = Read-Shared $t.log
    $script:Real.lyrebird = @([regex]::Matches($log, 'found process path: \S*lyrebird\.exe')).Count
    $script:Real.udpDirect = [regex]::Matches($log, 'outbound/direct\[direct\]: outbound packet connection').Count
    Stop-Tunnel $t 'ctrlc'
    Stop-Tor 'plain'; Stop-Tor 'snow'

    $t = Start-Tunnel 'real' 460 $false
    $s = Start-Series 'zs2'
    Start-Tor 'bypass'; Wait-Tor 'bypass' 80
    $script:Real.viaTor = Read-Check $curl '-s -S --max-time 40 https://check.torproject.org/api/ip'
    $script:Real.direct = Read-Check "$Lab\curl\DirectCurl.exe" '-s -S --max-time 40 https://check.torproject.org/api/ip'
    $script:Real.curlOnion = Read-Program $curl "-s -S --max-time 10 http://$onion/" 15
    $script:Real.proxyOnion = Read-Program $curl "-s -S -o NUL -w %{http_code} --max-time 40 -x http://127.0.0.1:19081 http://$onion/" 45
    Read-Series $s 'zs2'
    Invoke-Cases @(
        (Case 'z1' 'tor' "own|$onion|80|timeout=30000"),
        (Case 'z2' 'tor' 'svc|torproject.org|TXT'),
        (Case 'z3' 'tor' 'tcp|www.heise.de|80|timeout=20000'),
        (Case 'z4' 'tor' 'tcp|{t}.github.io|80|timeout=20000'),
        (Case 'z5' 'tor' 'svc|_xmpp-client._tcp.torproject.org|SRV')
    ) 35
    # a .onion site can take longer than the 21 s after which Windows gives up: a second try
    if (-not $R['z1'].status) { $script:R['z1first'] = $R['z1']; Invoke-Cases @((Case 'z1' 'tor' "own|$onion|80|timeout=30000")) 35 }
    if ($Real.proxyOnion -notmatch '^[23]\d\d') { $script:Real.proxyFirst = $Real.proxyOnion; $script:Real.proxyOnion = Read-Program $curl "-s -S -o NUL -w %{http_code} --max-time 40 -x http://127.0.0.1:19081 http://$onion/" 45 }
    $script:Real.timesBypass = Get-Times
    $log = Read-Shared $t.log
    $script:Real.heise = @([regex]::Matches($log, 'outbound/(\w+)\[([\w-]+)\]: outbound connection to (www\.heise\.de|check\.torproject\.org|193\.99\.144\.8\d)') | ForEach-Object { $_.Groups[2].Value + ' ' + $_.Groups[3].Value } | Select-Object -Unique)
    Stop-Tunnel $t 'ctrlc'
    Stop-Tor 'bypass'

    $t = Start-Tunnel 'real-ask' 120 $false
    $s = Start-Series 'zs4'
    Start-Tor 'ask'; Wait-Tor 'ask' 80
    Read-Series $s 'zs4'
    Invoke-Cases @((Case 'zq1' 'tor' 'tcp|www.heise.de|80|timeout=20000'), (Case 'zq2' 'tor' 'tcp|{t}.github.io|80|timeout=20000'), (Case 'zq3' 'tor' "own|$onion|80|timeout=30000")) 35
    $script:Real.timesAsk = Get-Times
    $log = Read-Shared $t.log
    $script:Real.heiseAsk = [regex]::Matches($log, 'outbound/direct\[direct\]: outbound connection to 193\.99\.144\.8\d').Count
    Stop-Tunnel $t 'ctrlc'
    Stop-Tor 'ask'

    $t = Start-Tunnel 'real-inloop' 120 $false
    $s = Start-Series 'zs3'
    Start-Tor 'inloop'; Wait-Tor 'inloop' 80
    Read-Series $s 'zs3'
    $script:Real.timesInloop = Get-Times
    Stop-Tunnel $t 'ctrlc'
    Stop-Tor 'inloop'

    # second plan: the addresses come from Tor's own DNSPort
    $t = Start-Tunnel 'real-second' 100 $false
    Start-Tor 'second'; Wait-Tor 'second' 60
    Invoke-Cases @((Case 'zz1' 'tor' 'tcp|www.example.com|80|timeout=15000'), (Case 'zz2' 'direct' 'tcp|{t}.github.io|80|timeout=8000'), (Case 'zz3' 'tor' "gai|$onion"), (Case 'zz4' 'tor' "own|$onion|80|timeout=30000"), (Case 'zz5' 'direct' 'ntp|time.google.com|fam=4')) 35
    Stop-Tunnel $t 'ctrlc'
    Stop-Tor 'second'
}

# ---- the recommended plan as one piece (recommended.py) --------------------------------------------
# A case whose name stands in the configuration and so cannot be made up here.
function Fixed([string]$id, [string]$app, [string]$name, [string]$command) { $script:K[$id] = $name; [void]$script:Tokens.Add($name); return (Case $id $app $command.Replace('{n}', $name)) }

function Phase-Final {
    $de = 'ip-' + $CountryIp.Replace('.', '-'); $rg = 'ip-' + $RangeIp.Replace('.', '-')
    Say '--- the recommended plan, whole computer'
    Start-FakeTor
    $t = Start-Tunnel 'final-whole' 200
    Add-NameBlock
    Set-DnsClient -InterfaceAlias $t.iface -ConnectionSpecificSuffix 'lan'      # the search domain of the network
    Start-Sleep -Milliseconds 500
    # the switch still says that Tor cannot answer
    Invoke-Cases @(
        (Case 'fa1' 'tor' 'tcp|{t}.names.example|80'),
        (Case 'fa2' 'direct' 'tcp|{t}.github.io|80'),
        (Fixed 'fa3' 'engine' 'e1fronta' 'tcp|{n}.github.io|80'),
        (Case 'fa4' 'engine' 'stun|stun.l.google.com|19302'),
        (Case 'fa5' 'engine' 'ntp|time.google.com|fam=4'),
        (Fixed 'fa6' 'engine' 'e1check' 'tcp|{n}.names.example|80'),
        (Case 'fa7' 'tor' "tcp|{t}.$de.names.example|80")
    ) 12
    $script:R['fsw'] = Set-TorReady $true 'wrong'
    $script:R['fsr'] = Set-TorReady $true
    $cases = @(
        (Case 'fb1' 'tor' 'tcp|{t}.names.example|80'),
        (Case 'fb2' 'tor' "tcp|{t}.$de.names.example|80"),
        (Case 'fb3' 'direct' "tcp|{t}.$de.names.example|80"),
        (Case 'fb4' 'direct' 'tcp|{t}.github.io|80'),
        (Case 'fb5' 'tor' "tcp|{t}.$rg.names.example|80"),
        (Case 'fb6' 'tor' 'tcp|{t}.ip-203-0-113-9.names.example|80'),
        (Case 'fb7' 'tor' 'tcp|{t}.doubleclick.net|80'),
        (Case 'fb8' 'direct' 'tcp|{t}.doubleclick.net|80'),
        (Case 'fb9' 'tor' 'tcp|{t}.both.example|80'),
        (Fixed 'fb10' 'tor' 'e1namedirect' 'tcp|{n}.github.io|80'),
        (Case 'fb11' 'tor' 'tcp|1.1.1.1|80|host={t}.doubleclick.net'),
        (Case 'fb12' 'tor' 'tcp|1.1.1.1|80'),
        (Case 'fb13' 'tor' "tcp|$CountryIp|80"),
        (Case 'fb14' 'tor' 'ntp|time.google.com|fam=4'),
        (Case 'fb15' 'other' 'ntp|time.google.com|fam=4'),
        (Case 'fb16' 'direct' 'ntp|time.google.com|fam=4'),
        (Case 'fb17' 'tor' 'own|{t}.onion|80'),
        (Case 'fb18' 'tor' 'udpdns|8.8.8.8|{t}.onion|TXT'),
        (Case 'fb19' 'tor' 'svc|{t}.names.example|TXT'),
        (Case 'fb20' 'tor' 'svc|nx-{t}.names.example|TXT'),
        (Case 'fb21' 'tor' 'udpdns|8.8.8.8|{t}.names.example|AAAA'),
        (Case 'fb22' 'tor' 'udpdns|8.8.8.8|{t}.names.example|HTTPS'),
        (Case 'fb23' 'blocked' 'tcp|{t}.names.example|80'),
        (Case 'fb24' 'blocked' "tcp|$RangeIp|80"),
        (Case 'fb25' 'blockedshort' 'tcp|{t}.names.example|80'),
        (Case 'fb26' 'torshort' 'tcp|{t}.names.example|80'),
        (Case 'fb27' 'folder' 'tcp|{t}.names.example|80'),
        (Case 'fb28' 'named' 'tcp|{t}.names.example|80'),
        (Case 'fb29' 'other' 'tcp|{t}.names.example|80'),
        (Case 'fb30' 'tor' 'tcp|198.18.200.1|80|timeout=5000'),
        (Case 'fb31' 'tor' 'tcp|fd6f:6e69:6f6e:5::1|80|timeout=5000'),
        (Fixed 'fb32' 'engine' 'e1frontb' 'tcp|{n}.github.io|80'),
        (Case 'fb33' 'tor' 'udpdns|8.8.8.8|{t}.names.example|A')
    )
    Invoke-Cases $cases 20
    # many refusals of one site rule, one after the other
    $K['fr'] = New-Token 'fr'
    Invoke-Cases @((Case 'fr' 'other' "series|$($K['fr']).doubleclick.net|80|70|30|timeout=6000")) 25

    Say '--- Tor stops answering, then the switch is put back'
    [IO.File]::WriteAllText("$Lab\work\tor.jsonl.hang", 'x')
    Invoke-Cases @((Case 'fc1' 'direct' 'tcp|{t}.github.io|80|timeout=9000'), (Fixed 'fc2' 'engine' 'e1frontc' 'tcp|{n}.github.io|80|timeout=9000'), (Fixed 'fc3' 'engine' 'e1frontx' 'tcp|{n}.github.io|80|timeout=9000')) 14
    $script:R['fsh'] = Set-TorReady $false
    Invoke-Cases @((Case 'fc4' 'direct' 'tcp|{t}.github.io|80|timeout=9000')) 12
    Remove-Item "$Lab\work\tor.jsonl.hang"
    Stop-FakeTor
    [void](Set-TorReady $true)
    Invoke-Cases @((Case 'fd1' 'direct' 'tcp|{t}.github.io|80|timeout=9000')) 12
    [void](Set-TorReady $false)
    Invoke-Cases @((Case 'fd2' 'direct' 'tcp|{t}.github.io|80|timeout=9000')) 12
    Start-FakeTor
    [void](Set-TorReady $true)

    Say '--- names at home'
    $h = Start-Hidden $Apps.other "dnsserver 127.0.0.1 53 $RealIp `"$Lab\work\home4.jsonl`""
    New-NetFirewallRule -Name 'e1mdns' -DisplayName 'e1mdns' -Direction Inbound -Protocol UDP -LocalPort 5353 -Program $Apps.named -Action Allow | Out-Null
    $m = Start-Hidden $Apps.named "mdns $RealIp `"$Lab\work\mdns.jsonl`""       # stands for a printer
    Set-DnsClientServerAddress -InterfaceIndex $IfIndex -ServerAddresses '127.0.0.1'
    Start-Sleep -Seconds 7
    Invoke-Cases @(
        (Case 'fe1' 'tor' 'gai|{t}.lan'),
        (Case 'fe2' 'tor' 'gai|{t}'),
        (Case 'fe3' 'tor' 'gai|{t}.sub.lan'),
        (Case 'fe4' 'tor' 'gai|nx-{t}'),
        (Case 'fe5' 'tor' 'svc|_ipp._tcp.{t}.lan|SRV'),
        (Case 'fe6' 'tor' 'svc|{t}.names.example|TXT'),
        (Case 'fe7' 'tor' 'svc|nx-{t}.names.example|TXT'),
        (Case 'fe8' 'direct' 'gai|{t}.local'),
        (Case 'fe9' 'tor' 'svc|5.77.1.10.in-addr.arpa|PTR'),
        (Case 'fe10' 'tor' 'tcp|{t}.names.example|80')
    ) 20
    Set-DnsClientServerAddress -InterfaceIndex $IfIndex -ResetServerAddresses
    foreach ($p in $h, $m) { if (-not $p.HasExited) { $p.Kill() } }
    Remove-NetFirewallRule -Name 'e1mdns' -ErrorAction SilentlyContinue
    Remove-NameBlock
    Stop-Tunnel $t 'ctrlc'

    Say '--- the recommended plan, the country both blocked and direct'
    $t = Start-Tunnel 'final-both' 50
    [void](Set-TorReady $true)
    Invoke-Cases @((Case 'fg1' 'tor' "tcp|{t}.$de.names.example|80"), (Case 'fg2' 'direct' "tcp|{t}.$de.names.example|80"), (Case 'fg3' 'direct' 'tcp|{t}.github.io|80'), (Case 'fg4' 'direct' "tcp|$CountryIp|80")) 12
    Stop-Tunnel $t 'ctrlc'

    Say '--- the recommended plan, only some programs'
    $t = Start-Tunnel 'final-some' 90
    Invoke-Cases @((Case 'fh0' 'other' 'tcp|{t}.github.io|80')) 10
    [void](Set-TorReady $true)
    Invoke-Cases @(
        (Case 'fh1' 'tor' 'tcp|{t}.names.example|80'), (Case 'fh2' 'tor' "tcp|{t}.$de.names.example|80"), (Case 'fh3' 'other' 'tcp|{t}.github.io|80'),
        (Case 'fh4' 'other' "tcp|{t}.$de.names.example|80"), (Case 'fh5' 'other' 'tcp|{t}.doubleclick.net|80'), (Case 'fh6' 'other' 'own|{t}.onion|80'),
        (Case 'fh7' 'tor' 'ntp|time.google.com|fam=4'), (Case 'fh8' 'other' 'ntp|time.google.com|fam=4'), (Case 'fh9' 'tor' 'fire|9.9.9.9|4481|40'),
        (Case 'fh10' 'blocked' 'tcp|{t}.github.io|80'), (Case 'fh11' 'other' 'svc|{t}.names.example|TXT')
    ) 15
    $K['fp1'] = New-Token 'fp1'
    $script:R['fp0'] = Read-Program "$env:SystemRoot\System32\PING.EXE" '-n 2 -w 800 1.0.0.1' 10
    $script:R['fp1'] = Read-Program "$env:SystemRoot\System32\PING.EXE" "-n 2 -w 800 $($K['fp1']).github.io" 15
    Start-Sleep -Milliseconds 500
    Stop-Tunnel $t 'ctrlc'
    if (Test-Path "$Lab\work\home4.jsonl") { Copy-Item "$Lab\work\home4.jsonl" $Out }
    if (Test-Path "$Lab\work\mdns.jsonl") { Copy-Item "$Lab\work\mdns.jsonl" $Out }
}

# Tells the programs that run already that the proxy settings are new, as OnionHop 3 does it.
Add-Type -Namespace Lab -Name WinInet -MemberDefinition '[DllImport("wininet.dll", SetLastError = true)] public static extern bool InternetSetOption(IntPtr h, int option, IntPtr buffer, int length);'
function Send-ProxyChange { return ([Lab.WinInet]::InternetSetOption([IntPtr]::Zero, 39, [IntPtr]::Zero, 0) -and [Lab.WinInet]::InternetSetOption([IntPtr]::Zero, 37, [IntPtr]::Zero, 0)) }
# This process asks for a page itself, with the proxy settings of Windows as .NET sees them.
function Get-OwnPage([string]$id, [string]$ending) {
    $K[$id] = New-Token $id
    try { $w = New-Object Net.WebClient; $script:R[$id] = "$($w.DownloadString("http://$($K[$id]).$ending/")) X-Login $($w.ResponseHeaders['X-Login'])" } catch { $script:R[$id] = "$($_.Exception.Message)".Replace($K[$id], '<name>') }
}

# What the shared plan has more than the one that ran before: other place of the DNS rule, the proxy port, no country rule.
function Phase-FinalMore {
    Start-FakeTor
    Say '--- the shared plan, whole computer: port 53, one packet per socket, proxy file for .onion'
    $t = Start-Tunnel 'final-whole' 220
    [void](Set-TorReady $true)
    Invoke-Cases @(
        (Case 'ga1' 'engine' 'tcpdns|8.8.8.8|{t}.github.io|A'), (Case 'ga2' 'engine' 'udpdns|8.8.8.8|{t}.names.example|A'), (Case 'ga3' 'tor' 'udpdns|198.19.255.2|{t}.names.example|A'),
        (Case 'ga4' 'tor' 'tcp|198.19.255.77|80|timeout=5000'), (Case 'ga5' 'tor' 'tcpdns|8.8.8.8|{t}.names.example|A'), (Case 'ga6' 'tor' 'tcp|203.0.113.9|80|timeout=5000'), (Case 'ga7' 'tor' 'tcp|203.0.113.9|81|timeout=5000'),
        (Case 'gf1' 'direct' 'fire|9.9.9.9|4482|40'), (Case 'gf2' 'tor' 'fire|9.9.9.9|4483|40')) 20
    # programs that run and have used the web before the proxy file is set: this process, and browsers whose page asks for a
    # new picture every two seconds
    Get-OwnPage 'ow0' 'names.example'
    $open = Start-Browsers 'y' "data:text/html,%3Cimg%20src='http://{t}.names.example/'%3E%3Cscript%3Evar%20n=0;setInterval(function(){new%20Image().src='http://{t}.onion/'+(n++)},2000)%3C/script%3E"
    Wait-TorSaw @('ychrome', 'yedge', 'yfirefox') 1 30
    Start-Sleep -Seconds 5
    $pac = Start-Hidden $Apps.watchdog 'pac 19082 127.0.0.1:19081'
    Start-Sleep -Seconds 1
    $key = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Internet Settings'
    $script:R['pacset'] = Epoch
    Set-ItemProperty $key AutoConfigURL 'http://127.0.0.1:19082/onion.pac'
    Start-Sleep -Seconds 8
    Get-OwnPage 'ow4' 'onion'
    $script:R['pactold'] = Epoch
    $script:R['pactoldok'] = Send-ProxyChange
    Start-Sleep -Seconds 8
    Get-OwnPage 'ow5' 'onion'
    Stop-Browsers $open
    $K['ow1'] = New-Token 'ow1'
    $script:R['ow1'] = (Read-Program "$env:SystemRoot\System32\WindowsPowerShell\v1.0\powershell.exe" "-NoProfile -Command `"(New-Object Net.WebClient).DownloadString('http://$($K['ow1']).onion/')`"" 30).Replace($K['ow1'], '<name>')
    foreach ($x in , @('ow2', 'names.example')) {
        $K[$x[0]] = New-Token $x[0]
        try { $w = New-Object Net.WebClient; $script:R[$x[0]] = "$($w.DownloadString("http://$($K[$x[0]]).$($x[1])/")) X-Login $($w.ResponseHeaders['X-Login'])" } catch { $script:R[$x[0]] = $_.Exception.Message }
    }
    $run = Start-Browsers 'x' 'http://{t}.onion/'
    Wait-TorSaw @('xchrome', 'xedge', 'xfirefox') 1 35
    Stop-Browsers $run
    Remove-ItemProperty $key AutoConfigURL
    if (-not $pac.HasExited) { $pac.Kill() }
    Stop-Tunnel $t 'ctrlc'

    Say '--- the shared plan without a country rule'
    $t = Start-Tunnel 'final-plain' 100
    Invoke-Cases @(
        (Case 'gb1' 'tor' 'tcp|{t}.names.example|80'), (Case 'gb2' 'tor' 'tcp|{t}.names.example|80|fam=6'), (Case 'gb3' 'other' 'tcp|{t}.names.example|80'), (Case 'gb4' 'direct' 'tcp|{t}.github.io|80'),
        (Case 'gb5' 'blocked' 'tcp|{t}.names.example|80'), (Case 'gb6' 'direct' 'tcp|{t}.doubleclick.net|80'), (Case 'gb7' 'tor' 'own|{t}.onion|80'), (Case 'gb8' 'tor' 'ntp|time.google.com|fam=4'),
        (Case 'gb9' 'direct' 'ntp|time.google.com|fam=4'), (Fixed 'gb10' 'engine' 'e1fronta' 'tcp|{n}.github.io|80'), (Case 'gb11' 'engine' 'tcp|{t}.github.io|80'), (Case 'gb12' 'tor' 'svc|{t}.names.example|TXT'),
        (Case 'gb13' 'tor' 'svc|nx-{t}.names.example|TXT'), (Fixed 'gb14' 'engine' 'e1check' 'tcp|{n}.names.example|80'), (Fixed 'gb15' 'tor' 'e1namedirect' 'tcp|{n}.github.io|80'),
        (Case 'gb16' 'tor' 'svc|{t}.names.example|HTTPS'), (Case 'gb17' 'torshort' 'tcp|{t}.names.example|80')) 20
    $K['ow3'] = New-Token 'ow3'
    $script:R['ow3'] = Read-Program "$env:SystemRoot\System32\curl.exe" "-s -S --max-time 8 -x http://127.0.0.1:19081 http://$($K['ow3']).onion/" 12
    Stop-Tunnel $t 'ctrlc'

    Say '--- the shared plan, the attached network given to the tunnel as well'
    $t = Start-Tunnel 'final-attached' 60
    Invoke-Cases @((Case 'gr1' 'blocked' "tcp|$NetDns|80|timeout=4000"), (Case 'gr3' 'direct' 'tcp|{t}.github.io|80'), (Case 'gr4' 'direct' "udpdns|$NetDns|{t}.github.io|A|timeout=3000"),
        (Case 'gr5' 'tor' "udpdns|$NetDns|{t}.names.example|A|timeout=3000"), (Case 'gr6' 'tor' 'tcp|{t}.names.example|80')) 15
    Stop-Tunnel $t 'ctrlc'

    Say '--- the shared plan, only some programs: one packet per socket'
    $t = Start-Tunnel 'final-some' 60
    Invoke-Cases @((Case 'gf3' 'tor' 'fire|9.9.9.9|4484|40'), (Case 'gf4' 'blocked' 'fire|9.9.9.9|4485|40'), (Case 'gf5' 'other' 'fire|9.9.9.9|4486|40'), (Case 'gf6' 'direct' 'fire|9.9.9.9|4487|40'), (Fixed 'gc1' 'other' 'e1check' 'tcp|{n}.names.example|80')) 15
    Stop-Tunnel $t 'ctrlc'
    $t = Start-Tunnel 'final-some-open' 60
    Invoke-Cases @((Case 'gf7' 'tor' 'fire|9.9.9.9|4488|40'), (Case 'gf8' 'other' 'fire|9.9.9.9|4489|40')) 10
    Stop-Tunnel $t 'ctrlc'

    Say '--- counter tests: the DNS rule at other places'
    $t = Start-Tunnel 'final-front' 60
    [void](Set-TorReady $true)
    Invoke-Cases @((Case 'gd1' 'engine' 'tcpdns|8.8.8.8|{t}.github.io|A')) 10
    Stop-Tunnel $t 'ctrlc'
    $t = Start-Tunnel 'final-late' 70
    Invoke-Cases @((Case 'gd2' 'tor' 'udpdns|198.19.255.2|{t}.names.example|A|timeout=3000'), (Case 'gd3' 'tor' 'tcp|{t}.names.example|80|timeout=6000')) 20
    Stop-Tunnel $t 'ctrlc'
    Start-Sleep -Milliseconds 500
}

# Where a page comes out, as Cloudflare sees it. T1 = Tor. Nothing else of the answer is kept.
function Get-WayOut([string]$file) {
    foreach ($i in 1..3) {
        $o = Read-Program $file '-s --max-time 30 https://www.cloudflare.com/cdn-cgi/trace' 35
        if ($o -match 'loc=(\w+)') { return $(if ($Matches[1] -eq 'T1') { "Tor (try $i)" } else { "not Tor (try $i)" }) }
    }
    return 'no answer in three tries'
}

function Phase-FinalReal {
    Say '--- the recommended plan and the real Tor'
    $script:Real = @{}
    $curl = "$env:SystemRoot\System32\curl.exe"
    $onion = '2gzyxa5ihm7nsggfxnu52rck2vv4rvmdlkiu3zzui5du4xyclen53wid.onion'
    $t = Start-Tunnel 'final-real' 330 $false
    $s = Start-Series 'zs5'
    Start-Tor 'final'; Start-Tor 'snow'
    Wait-Tor 'final' 90
    $script:R['fsz'] = Set-TorReady $true
    Read-Series $s 'zs5'
    Invoke-Cases @((Case 'zr1' 'tor' 'tcp|www.heise.de|80|timeout=20000'), (Case 'zr2' 'tor' 'tcp|{t}.github.io|80|timeout=20000'), (Case 'zr3' 'tor' "own|$onion|80|timeout=30000"),
        (Case 'zr4' 'engine' 'tcp|www.example.org|80|timeout=20000'), (Case 'zr5' 'other' 'tcp|www.iana.org|80|timeout=20000')) 35
    $script:Real.wayTor = Get-WayOut "$Lab\curl\TorCurl.exe"
    $script:Real.wayOther = Get-WayOut "$env:SystemRoot\System32\curl.exe"
    $script:Real.wayDirect = Get-WayOut "$Lab\curl\DirectCurl.exe"
    $script:Real.timesFinal = Get-Times
    $s = Start-Series 'zs6' 12; Read-Series $s 'zs6'
    Wait-Tor 'snow' 150
    if ($Real.snow) { $script:Real.viaSnow = Read-Program $curl '-s -S --max-time 30 -x socks5h://127.0.0.1:19151 https://check.torproject.org/api/ip' 35 }
    Stop-Tor 'final'
    $s = Start-Series 'zs7' 5; Read-Series $s 'zs7'
    $script:R['fsy'] = Set-TorReady $false
    $s = Start-Series 'zs8' 5; Read-Series $s 'zs8'
    $log = Read-Shared $t.log
    $script:Real.heiseFinal = [regex]::Matches($log, 'outbound/direct\[direct\]: outbound connection to 193\.99\.144\.8\d').Count
    $script:Real.checkFinal = [regex]::Matches($log, 'outbound/socks\[tor-check\]: outbound connection to www\.example\.org').Count
    $script:Real.udpDirect = [regex]::Matches($log, 'outbound/direct\[direct\]: outbound packet connection').Count
    $script:Real.zr2tor = [regex]::Matches($log, 'outbound/socks\[tor-app1\]: outbound connection to ' + [regex]::Escape($K['zr2'])).Count
    $script:Real.zr5tor = [regex]::Matches($log, 'outbound/socks\[tor\]: outbound connection to www\.iana\.org').Count
    # only the clock, the percentage and the tag of each step, never the rest of the line
    $script:Real.snowSteps = @([regex]::Matches((Read-Shared "$Lab\work\tor-snow\notice.log"), '(\d\d:\d\d:\d\d)\.\d+ \[notice\] Bootstrapped (\d+)% \((\w+)\)') | ForEach-Object { "$($_.Groups[1].Value) $($_.Groups[2].Value) $($_.Groups[3].Value)" })
    Stop-Tunnel $t 'ctrlc'
    Stop-Tor 'snow'
}

function Read-Shared([string]$file) {
    if (-not (Test-Path $file)) { return '' }
    try { $s = New-Object IO.StreamReader ([IO.File]::Open($file, 'Open', 'Read', 'ReadWrite')); $x = $s.ReadToEnd(); $s.Close(); return $x } catch { return '' }
}
