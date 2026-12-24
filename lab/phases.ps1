# The phases of the experiment. Every phase starts the tunnel, asks everything at once and stops it.
function Invoke-Phases {
    Phase-Baseline
    Phase-Whole
    Phase-Counter
    Phase-Sites
    Phase-Some
    Phase-DnsChange
    Phase-Stop
    Phase-Epoch
    Phase-Real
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
        (Case 'n13' 'direct' 'ntp|ptbtime1.ptb.de|fam=4')
    ) 15
}

function Phase-Whole {
    Say '--- whole computer'
    $t = Start-Tunnel 'whole' 100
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
        (Case 'o1' 'other' 'tcp|{t}.names.example|80'),
        (Case 'o2' 'other' 'ntp|time.google.com|fam=4'),
        (Case 'f1' 'other' 'flood|flood1.names.example|4444|70|timeout=300')
    )
    $dns = Start-Hidden $Apps.other "dnsserver 127.0.0.1 53 $RealIp `"$Lab\work\home1.jsonl`""
    Invoke-Cases $cases 25
    # the same program started with other upper and lower case, and through its short name
    foreach ($v in @(@('p1', $Apps.tor.ToUpperInvariant().Replace([string][char]0xDC, [string][char]0xFC)), @('p2', (New-Object -ComObject Scripting.FileSystemObject).GetFile($Apps.tor).ShortPath))) {
        $Apps[$v[0]] = $v[1]
        Invoke-Cases @((Case $v[0] $v[0] 'tcp|{t}.names.example|80'), (Case "$($v[0])i" $v[0] 'image')) 8
    }
    $script:R['pshort'] = "$($Apps.p2)"
    $script:PingFrom = Epoch
    $K['i1'] = New-Token 'i1'
    & "$env:SystemRoot\System32\PING.EXE" -n 2 -w 800 9.9.9.9 | Out-Null; $script:R['i0'] = $LASTEXITCODE
    $script:R['i1'] = (& "$env:SystemRoot\System32\PING.EXE" -n 1 -w 800 "$($K['i1']).names.example" | Out-String)
    $script:PingTo = Epoch
    if (-not $dns.HasExited) { $dns.Kill() }
    Phase-Browsers
    Stop-Tunnel $t 'ctrlc'
}

function Phase-Browsers {
    $list = @{
        chrome = @("$env:ProgramFiles\Google\Chrome\Application\chrome.exe", '--headless=new --disable-gpu --no-first-run --no-default-browser-check --user-data-dir="{d}" {u}')
        edge = @("${env:ProgramFiles(x86)}\Microsoft\Edge\Application\msedge.exe", '--headless=new --disable-gpu --no-first-run --no-default-browser-check --user-data-dir="{d}" {u}')
        firefox = @("$env:ProgramFiles\Mozilla Firefox\firefox.exe", '-headless -no-remote -profile "{d}" {u}')
    }
    $run = @()
    foreach ($b in $list.Keys) {
        foreach ($kind in 'names.example', 'onion') {
            $id = "w$b$($kind.Substring(0, 1))"
            $K[$id] = New-Token $id
            $script:R[$id] = [bool](Test-Path $list[$b][0])
            if (-not $script:R[$id]) { continue }
            $d = "$Lab\work\$id"; New-Item -ItemType Directory -Force $d | Out-Null
            $run += Start-Hidden $list[$b][0] $list[$b][1].Replace('{d}', $d).Replace('{u}', "http://$($K[$id]).$kind/")
        }
    }
    Start-Sleep -Seconds 14
    foreach ($p in $run) { & "$env:SystemRoot\System32\taskkill.exe" /F /T /PID $p.Id 2>&1 | Out-Null }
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
    Invoke-Cases @((Case 'c2' 'tor' 'svc|{t}.names.example|HTTPS'), (Case 'c2b' 'tor' 'udpdns|8.8.8.8|{t}.names.example|HTTPS')) 10
    Stop-Tunnel $t 'ctrlc'

    $t = Start-Tunnel 'whole-drop' 50
    Invoke-Cases @((Case 'f2' 'other' 'flood|flood2.names.example|4444|70|timeout=300')) 25
    Stop-Tunnel $t 'ctrlc'

    $t = Start-Tunnel 'whole-v4only' 40
    Invoke-Cases @((Case 'v1' 'tor' 'tcp|2606:4700:4700::1111|80'), (Case 'v2' 'tor' 'gai|{t}.names.example'), (Case 'v3' 'tor' 'svc|{t}.names.example|AAAA'), (Case 'v4' 'direct' 'tcp|{t}.github.io|80')) 10
    Stop-Tunnel $t 'ctrlc'

    $t = Start-Tunnel 'lan-routed' 40
    Invoke-Cases @((Case 'r1' 'blocked' "tcp|$NetDns|80|timeout=4000"), (Case 'r2' 'tor' "tcp|$NetDns|80|timeout=4000"), (Case 'r3' 'direct' 'tcp|{t}.github.io|80')) 10
    Stop-Tunnel $t 'ctrlc'
}

function Phase-Sites {
    Say '--- rules for sites'
    $de = 'ip-' + $CountryIp.Replace('.', '-'); $rg = 'ip-' + $RangeIp.Replace('.', '-')
    $t = Start-Tunnel 'sites' 60
    Invoke-Cases @(
        (Case 's1' 'tor' "tcp|{t}.$de.names.example|80"),
        (Case 's2' 'tor' 'tcp|{t}.ip-93-184-215-14.names.example|80'),
        (Case 's3' 'tor' "tcp|{t}.$rg.names.example|80"),
        (Case 's4' 'tor' "tcp|$CountryIp|80"),
        (Case 's5' 'tor' 'tcp|{t}.doubleclick.net|80'),
        (Case 's6' 'direct' 'tcp|{t}.doubleclick.net|80'),
        (Case 's7' 'tor' 'tcp|{t}.github.io|80'),
        (Case 's8' 'tor' 'tcp|{t}.both.example|80'),
        (Case 's9' 'tor' 'tcp|{t}.ip-203-0-113-9.names.example|80'),
        (Case 's10' 'tor' 'tcp|{t}.onion|80'),
        (Case 's11' 'tor' 'tcp|1.1.1.1|80|host={t}.doubleclick.net'),
        (Case 's12' 'tor' 'tcp|nx-{t}.names.example|80'),
        (Case 's13' 'tor' 'ntp|{t}.ip-192-53-103-108.names.example|fam=4'),
        (Case 's14' 'tor' "tcp|{t}.$de.names.example|80|fam=6"),
        (Case 'sd1' 'direct' 'tcp|www.heise.de|80'),
        (Case 'sd2' 'direct' 'tcp|{t}.github.io|80'),
        (Case 'sd3' 'direct' 'ntp|time.google.com|fam=4'),
        (Case 'sd4' 'direct' 'ntp|time.google.com|fam=6'),
        (Case 'so1' 'other' "tcp|{t}.$de.names.example|80")
    ) 15
    Stop-Tunnel $t 'ctrlc'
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
    $script:R['m9'] = (& "$env:SystemRoot\System32\PING.EXE" -n 2 -w 700 "$($K['m9']).github.io" | Out-String)
    Stop-FakeTor
    Invoke-Cases @((Case 'm10' 'other' 'tcp|{t}.github.io|80'), (Case 'm11' 'other' 'svc|{t}.names.example|TXT')) 20
    Start-FakeTor
    Stop-Tunnel $t 'ctrlc'
    $t = Start-Tunnel 'some-icmp' 30
    $K['m12'] = New-Token 'm12'
    $script:PingIcmpFrom = Epoch
    $script:R['m12'] = (& "$env:SystemRoot\System32\PING.EXE" -n 2 -w 700 "$($K['m12']).github.io" | Out-String)
    $script:PingIcmpTo = Epoch
    Stop-Tunnel $t 'ctrlc'
}

function Phase-DnsChange {
    Say '--- another DNS server while the tunnel is up'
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
        if ($step[0] -eq 'own') { Invoke-Cases @((Case 'h1' 'tor' 'gai|{t}.lan'), (Case 'h2' 'tor' 'gai|{t}'), (Case 'h3' 'tor' 'udpdns|8.8.8.8|{t}|A')) 10 }
        $script:DnsSteps += , @($step[0], $step[1], $at, $done, $ids)
        if ($home2 -and -not $home2.HasExited) { $home2.Kill() }
    }
    Stop-Tunnel $t 'ctrlc'
}

function Phase-Stop {
    Say '--- fake addresses after the stop'
    $script:Stops = @()
    foreach ($s in @(@('ttl600', 'kill', $false), @('ttl600', 'ctrlc', $false), @('ttl600', 'kill', $true), @('ttl1', 'kill', $false), @('ttl0', 'kill', $false))) {
        $no = $script:Stops.Count + 1
        $t = Start-Tunnel $s[0] 40
        $names = @{}; $w = @()
        foreach ($app in 'direct', 'tor') {
            $id = "k$no$app"; $K[$id] = New-Token $id
            $w += Start-Hidden $Apps[$app] "watch $($K[$id]).github.io 80 20 `"$Lab\work\$id.jsonl`""
        }
        Start-Sleep -Seconds 4
        Stop-Tunnel $t $s[1]
        $flushed = $null
        if ($s[2]) { & $Apps.other flush | Out-Null; $flushed = Epoch }
        $cache = @(Get-DnsClientCache -ErrorAction SilentlyContinue | Where-Object { $_.Entry -match "k${no}(direct|tor)z" -and $_.Data } | ForEach-Object { "$($_.Data) ttl $($_.TimeToLive)" })
        foreach ($p in $w) { if (-not $p.WaitForExit(22000)) { $p.Kill() } }
        $script:Stops += , @($s, $t, $cache, $flushed, $no)
    }
}

function Phase-Epoch {
    Say '--- old fake addresses in a new tunnel'
    $t = Start-Tunnel 'ttl1' 30
    Invoke-Cases @((Case 'q1' 'tor' 'gai|{t}.names.example')) 6
    Stop-Tunnel $t 'ctrlc'
    $old = @($R['q1'].res | Where-Object { $_ -like '198.*' })[0]
    $script:R['qold'] = $old
    foreach ($c in 'ttl1', 'epoch1') {
        $t = Start-Tunnel $c 30
        $many = @(); foreach ($i in 1..30) { $many += (Case "q$c$i" 'other' 'gai|{t}.names.example') }
        Invoke-Cases $many 8
        if ($old) { Invoke-Cases @((Case "qh$c" 'tor' "tcp|$old|80")) 8 }
        Stop-Tunnel $t 'ctrlc'
    }
}

function Phase-Real {
    Say '--- the real Tor'
    $script:Real = @{}
    foreach ($kind in 'plain', 'snow') {
        $d = "$Lab\work\tor-$kind"; New-Item -ItemType Directory -Force $d | Out-Null
        $port = if ($kind -eq 'plain') { 19150 } else { 19151 }
        $rc = @("SocksPort 127.0.0.1:$port", "DataDirectory $d", "GeoIPFile $Lab\tor\data\geoip", "GeoIPv6File $Lab\tor\data\geoip6", "Log notice file $d\notice.log")
        if ($kind -eq 'snow') {
            $pt = [IO.File]::ReadAllText("$Lab\tor\tor\pluggable_transports\pt_config.json") | ConvertFrom-Json
            $rc += 'UseBridges 1'; $rc += 'ClientTransportPlugin snowflake exec pluggable_transports\lyrebird.exe'
            $rc += @($pt.bridges.snowflake | ForEach-Object { "Bridge $_" })
            $script:Real.snowLines = @($pt.bridges.snowflake).Count
        }
        [IO.File]::WriteAllLines("$d\torrc", [string[]]$rc)
    }
    # The order with the block: the tunnel first, Tor after it.
    $t = Start-Tunnel 'real' 170 $false
    $start = Epoch
    $torP = Start-Hidden $TorExe "-f `"$Lab\work\tor-plain\torrc`"" (Split-Path $TorExe)
    $torS = Start-Hidden $TorExe "-f `"$Lab\work\tor-snow\torrc`"" (Split-Path $TorExe)
    $full = @{}
    while ((Epoch) - $start -lt 100 -and $full.Count -lt 1) {
        Start-Sleep -Milliseconds 500
        if ((Read-Shared "$Lab\work\tor-plain\notice.log") -match 'Bootstrapped 100%') { $full.plain = (Epoch) - $start }
    }
    $script:Real.plain = $full.plain
    $curl = "$env:SystemRoot\System32\curl.exe"
    $script:Real.viaTor = (& $curl -s -S --max-time 40 https://check.torproject.org/api/ip 2>&1 | Out-String).Trim()
    $script:Real.direct = (& "$Lab\curl\DirectCurl.exe" -s -S --max-time 20 https://check.torproject.org/api/ip 2>&1 | Out-String).Trim()
    $script:Real.curlOnion = (& $curl -s -S --max-time 10 http://2gzyxa5ihm7nsggfxnu52rck2vv4rvmdlkiu3zzui5du4xyclen53wid.onion/ 2>&1 | Out-String).Trim()
    Invoke-Cases @(
        (Case 'z1' 'tor' 'tcp|2gzyxa5ihm7nsggfxnu52rck2vv4rvmdlkiu3zzui5du4xyclen53wid.onion|80|timeout=25000'),
        (Case 'z2' 'tor' 'svc|torproject.org|TXT'),
        (Case 'z3' 'tor' 'tcp|www.heise.de|80|timeout=20000'),
        (Case 'z4' 'tor' 'tcp|{t}.github.io|80|timeout=20000')
    ) 35
    $time = @(); foreach ($n in 'www.example.com', 'www.iana.org', 'www.debian.org', 'www.kernel.org') { $r = Ask 'tor' "tcp|$n|80|timeout=20000"; $time += [string]$r.ms + $(if ($r.err) { ' ' + $r.err }) }
    $script:Real.msResolve = $time
    while ((Epoch) - $start -lt 110) {
        if ((Read-Shared "$Lab\work\tor-snow\notice.log") -match 'Bootstrapped 100%') { $script:Real.snow = (Epoch) - $start; break }
        Start-Sleep -Milliseconds 500
    }
    $script:Real.snowLast = @([regex]::Matches((Read-Shared "$Lab\work\tor-snow\notice.log"), 'Bootstrapped (\d+)%') | ForEach-Object { $_.Groups[1].Value })[-1]
    $log = Read-Shared $t.log
    $script:Real.heise = @([regex]::Matches($log, 'outbound/(\w+)\[([\w-]+)\]: outbound connection to (www\.heise\.de|193\.99\.144\.8\d)') | ForEach-Object { $_.Groups[2].Value + ' ' + $_.Groups[3].Value } | Select-Object -Unique)
    $script:Real.udpDirect = [regex]::Matches($log, 'outbound/direct\[direct\]: outbound packet connection').Count
    Stop-Tunnel $t 'ctrlc'
    $t = Start-Tunnel 'real-plain' 60 $false
    Start-Sleep -Seconds 2
    $time = @(); foreach ($n in 'www.example.com', 'www.iana.org', 'www.debian.org', 'www.kernel.org') { $r = Ask 'tor' "tcp|$n|80|timeout=20000"; $time += [string]$r.ms + $(if ($r.err) { ' ' + $r.err }) }
    $script:Real.msPlain = $time
    Stop-Tunnel $t 'ctrlc'
    foreach ($p in $torP, $torS) { if ($p -and -not $p.HasExited) { & "$env:SystemRoot\System32\taskkill.exe" /F /T /PID $p.Id 2>&1 | Out-Null } }
}

function Read-Shared([string]$file) {
    if (-not (Test-Path $file)) { return '' }
    try { $s = New-Object IO.StreamReader ([IO.File]::Open($file, 'Open', 'Read', 'ReadWrite')); $x = $s.ReadToEnd(); $s.Close(); return $x } catch { return '' }
}
