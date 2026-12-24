# Turns the answers, the list of the stand-in for Tor and the capture into the table of results.
function IsTor($r, [string]$login) { return ($r -and $r.way -eq 'TOR' -and (-not $login -or $r.login -eq $login)) }
function IsNet($r) { return ($r -and $r.way -eq 'NET') }
function NoLeak([string]$id) { return (@(Wire $id).Count -eq 0) }
function Fake4($r) { return ($r -and @($r.ans | Where-Object { $_ -match '198\.1[89]\.' }).Count -gt 0) }
function Between($e, $from, $to) { return ($e.t -ge $from -and $e.t -le $to) }
function Leak([string]$id) { return '; on the wire: ' + (WireText $id) }

function Write-Report {
    $g = 'Before the tunnel (counter test of the capture)'
    Row $g 'question through the Windows DNS service' 'seen in the capture' (WireText 'n1') ((WireDns 'n1').Count -gt 0)
    Row $g 'own UDP question to the network DNS server' 'seen in the capture' (WireText 'n2') ((WireDns 'n2').Count -gt 0)
    Row $g '.onion through the Windows DNS service, no tunnel' 'fact' ((Txt $R.n3) + (Leak 'n3')) 'info'
    Row $g 'name without a dot' 'fact' ((Txt $R.n9) + (Leak 'n9')) 'info'
    Row $g 'name.local' 'fact' ((Txt $R.n10) + (Leak 'n10')) 'info'
    Row $g 'the test servers answer' 'NTP, STUN, web servers' ("NTP $($R.n4.answer), STUN $($R.n5.answer), PTB NTP $($R.n13.answer), web $($R.n6.status) / $($R.n7.status), DNS server port 80: $(Txt $R.n8), NTP over IPv6: $(Txt $R.n12)") ($R.n4.answer -and $R.n5.answer -and (IsNet $R.n6) -and (IsNet $R.n7))

    $g = 'Bridge program and direct program before Tor runs'
    Row $g 'bridge program, front name through the Windows DNS service' 'direct, looked up at the network DNS server' ((Txt $R.e1) + (Leak 'e1')) ((IsNet $R.e1) -and (WireDns 'e1').Count -gt 0)
    Row $g 'bridge program, UDP to a name (NTP)' 'answer' (Txt $R.e2) ([bool]$R.e2.answer)
    Row $g 'bridge program, UDP to a name (STUN)' 'answer' (Txt $R.e3) ([bool]$R.e3.answer)
    Row $g 'bridge program, own UDP question to 8.8.8.8' 'direct, real address' ((Txt $R.e4) + (Leak 'e4')) (-not (Fake4 $R.e4) -and @($R.e4.ans).Count -gt 0)
    Row $g 'bridge program, own UDP question to the network DNS server' 'fact (strict_route closes port 53 beside the tunnel)' ((Txt $R.e5) + (Leak 'e5')) 'info'
    Row $g 'direct program by name' 'direct' ((Txt $R.d0) + (Leak 'd0')) ((IsNet $R.d0) -and (WireDns 'd0').Count -gt 0)
    Row $g 'Tor program by name, Tor not there' 'refused, nothing leaves' ((Txt $R.t0) + (Leak 't0')) (-not (IsNet $R.t0) -and (NoLeak 't0'))

    $g = 'Whole computer: Tor program'
    Row $g 'web server by name' 'Tor gets the name and the login, nothing on the wire' ((Txt $R.t1) + '; Tor: ' + (TorText 't1') + (Leak 't1')) ((IsTor $R.t1 'app1') -and (NoLeak 't1') -and @(TorSaw 't1' | Where-Object { $_.atyp -eq 'name' }).Count -gt 0)
    Row $g 'own UDP question to 8.8.8.8' 'fake address' ((Txt $R.t2) + (Leak 't2')) ((Fake4 $R.t2) -and (NoLeak 't2'))
    Row $g 'own UDP question to the network DNS server' 'nothing on the wire' ((Txt $R.t3) + (Leak 't3')) (NoLeak 't3')
    Row $g 'own TCP question to 8.8.8.8' 'fake address' ((Txt $R.t4) + (Leak 't4')) ((Fake4 $R.t4) -and (NoLeak 't4'))
    foreach ($x in @(@('t5', 'TXT'), @('t6', 'SRV'), @('t7', 'MX'), @('t11', 'TXT (own UDP question)'))) {
        Row $g "$($x[1]) question" 'answered through Tor' ((Txt $R[$x[0]]) + '; Tor: ' + (TorText $x[0]) + (Leak $x[0])) (@($R[$x[0]].ans).Count -gt 0 -and @(TorSaw $x[0] | Where-Object { $_.kind -eq 'dns' }).Count -gt 0 -and (NoLeak $x[0]))
    }
    foreach ($x in @(@('t8', 'HTTPS'), @('t9', 'SVCB'), @('t10', 'HTTPS (own UDP question)'))) {
        Row $g "$($x[1]) question" 'empty answer, nobody is asked' ((Txt $R[$x[0]]) + '; Tor: ' + (TorText $x[0]) + (Leak $x[0])) ($R[$x[0]] -and @($R[$x[0]].ans).Count -eq 0 -and @(TorSaw $x[0]).Count -eq 0 -and (NoLeak $x[0]))
    }
    Row $g '.onion' 'Tor gets the name' ((Txt $R.t12) + '; Tor: ' + (TorText 't12') + (Leak 't12')) ((IsTor $R.t12) -and @(TorSaw 't12' | Where-Object { $_.host -like '*.onion' }).Count -gt 0 -and (NoLeak 't12'))
    Row $g '.onion, AAAA through the Windows DNS service' 'fake address' ((Txt $R.t13) + (Leak 't13')) (@($R.t13.ans | Where-Object { $_ -like 'AAAA fdfe:*' }).Count -gt 0 -and (NoLeak 't13'))
    Row $g 'web server by name over IPv6' 'Tor gets the name' ((Txt $R.t14) + '; Tor: ' + (TorText 't14')) ((IsTor $R.t14) -and (NoLeak 't14'))
    Row $g 'bare IPv6 address' 'Tor' (Txt $R.t15) (IsTor $R.t15)
    Row $g 'bare IPv4 address' 'Tor' (Txt $R.t16) (IsTor $R.t16 'app1')
    Row $g 'UDP to a name (NTP)' 'refused at once' (Txt $R.t17) (-not $R.t17.answer -and $R.t17.ms -lt 1500)
    Row $g 'socket bound to the address of the real adapter' 'fact: past the tunnel or not' (Txt $R.t18) 'info'
    Row $g 'the same path in other upper and lower case' 'login app1' ("path seen by Windows: $(($R.p1i.image -replace '[^\x20-\x7e]', '?')); " + (Txt $R.p1)) 'info'
    Row $g 'started through its short 8.3 name' 'login app1' ("path seen by Windows: $(($R.p2i.image -replace '[^\x20-\x7e]', '?')); " + (Txt $R.p2)) 'info'
    Row $g 'DNS server on this computer (127.0.0.1:53), strict_route on' 'fact' (Txt $R.t24) 'info'
    Row $g 'PTR question for a home address' 'fact' ((Txt $R.t25)) 'info'

    $g = 'Names at home'
    Row $g "own name of the machine with the network's search domain" "real address from the network's DNS server" ((Txt $R.t22) -replace [regex]::Escape($RealIp), '<address of this machine>') (@($R.t22.res) -contains $RealIp)
    Row $g 'the same as own UDP question to 8.8.8.8' "real address from the network's DNS server" ((Txt $R.t23) -replace [regex]::Escape($RealIp), '<address of this machine>') (@($R.t23.ans) -contains "A $RealIp")
    Row $g 'name.lan' "asked at the network's DNS server" ((Txt $R.t20) + '; Tor: ' + (TorText 't20') + (Leak 't20')) ((WireDns 't20').Count -gt 0 -and @(TorSaw 't20').Count -eq 0)
    Row $g 'name without a dot' "asked at the network's DNS server" ((Txt $R.t19) + '; Tor: ' + (TorText 't19') + (Leak 't19')) (@(TorSaw 't19').Count -eq 0)
    Row $g 'name.local' 'asked in the home network' ((Txt $R.t21) + '; Tor: ' + (TorText 't21') + (Leak 't21')) (@(TorSaw 't21').Count -eq 0)
    Row $g 'printer name with a DNS server that knows it (name.lan)' 'its address' (((Txt $R.h1) -replace [regex]::Escape($RealIp), '<address of the printer>')) (@($R.h1.res) -contains $RealIp)
    Row $g 'printer name without a dot (Windows DNS service)' 'its address' (((Txt $R.h2) -replace [regex]::Escape($RealIp), '<address of the printer>')) (@($R.h2.res) -contains $RealIp)
    Row $g 'printer name without a dot (own UDP question)' 'its address' (((Txt $R.h3) -replace [regex]::Escape($RealIp), '<address of the printer>')) (@($R.h3.ans) -contains "A $RealIp")

    $g = 'Whole computer: direct program'
    Row $g 'web server by name' "direct, looked up at the network's DNS server" ((Txt $R.d1) + '; Tor: ' + (TorText 'd1') + (Leak 'd1')) ((IsNet $R.d1) -and (WireDns 'd1').Count -gt 0 -and @(TorSaw 'd1').Count -eq 0)
    Row $g 'web server by name, fake IPv6 address, network without IPv6' 'direct over IPv4' (Txt $R.d2) (IsNet $R.d2)
    Row $g 'UDP to a name (NTP), fake IPv4 address' 'answer from the fake address' (Txt $R.d3) ([bool]$R.d3.answer)
    Row $g 'UDP to a name (NTP), fake IPv6 address' 'answer' (Txt $R.d4) ([bool]$R.d4.answer)
    Row $g 'UDP to a name with IPv4 only (NTP)' 'answer' (Txt $R.d5) ([bool]$R.d5.answer)
    Row $g 'UDP to a name (STUN)' 'answer' (Txt $R.d6) ([bool]$R.d6.answer)
    Row $g 'own UDP question to 8.8.8.8' 'fake address' (Txt $R.d7) (Fake4 $R.d7)
    Row $g 'TXT question' 'answered through Tor' ((Txt $R.d8) + '; Tor: ' + (TorText 'd8')) (@(TorSaw 'd8').Count -gt 0)
    Row $g 'bare IPv4 address' 'direct' (Txt $R.d9) (IsNet $R.d9)

    $g = 'Whole computer: blocked program and the rest'
    Row $g 'web server by name' 'refused' ((Txt $R.b1) + '; Tor: ' + (TorText 'b1') + (Leak 'b1')) ($R.b1.err -and @(TorSaw 'b1').Count -eq 0 -and (NoLeak 'b1'))
    Row $g 'bare address' 'refused' (Txt $R.b2) ([bool]$R.b2.err)
    Row $g 'name over IPv6' 'refused' (Txt $R.b5) ([bool]$R.b5.err)
    Row $g 'UDP to a name' 'refused' (Txt $R.b4) (-not $R.b4.answer)
    Row $g 'address with an own route on the real adapter (home network)' 'fact: past the tunnel or not' (Txt $R.b3) 'info'
    Row $g 'the same with these routes given to the tunnel (route_address), blocked program' 'refused' (Txt $R.r1) ([bool]$R.r1.err)
    Row $g 'the same, Tor program' 'fact' (Txt $R.r2) 'info'
    Row $g 'program without a rule, by name' 'Tor with the common login' (Txt $R.o1) (IsTor $R.o1 'rest')
    Row $g 'program without a rule, UDP' 'refused at once' (Txt $R.o2) (-not $R.o2.answer -and $R.o2.ms -lt 1500)
    Row $g '70 UDP tries in a row with no_drop' 'all refused at once' "refused $($R.f1.refused), silent $($R.f1.silent), first silent $($R.f1.firstSilent)" ($R.f1.silent -eq 0)
    Row $g 'counter test: the same without no_drop' 'silence after 50 tries' "refused $($R.f2.refused), silent $($R.f2.silent), first silent $($R.f2.firstSilent)" ($R.f2.silent -gt 0)
    $ping = @($Capture.events | Where-Object { $_.proto -eq 'icmp' -and $_.src -eq $RealIp -and $_.dst -eq '9.9.9.9' })
    Row $g 'ping' 'refused, nothing on the wire' "exit code $($R.i0), $($ping.Count) echo packets on the wire" ($R.i0 -ne 0 -and $ping.Count -eq 0)
    foreach ($b in 'chrome', 'edge', 'firefox') {
        $n = TorSaw "w${b}n"; $o = TorSaw "w${b}o"
        Row 'Real browsers, whole computer' "$b" 'the name goes to Tor' ("installed: $($R["w${b}n"]); ordinary name reached Tor: $($n.Count -gt 0); .onion reached Tor: $($o.Count -gt 0)" + (Leak "w${b}n") + ' / ' + (WireText "w${b}o")) ($n.Count -gt 0 -and (NoLeak "w${b}n") -and (NoLeak "w${b}o"))
    }

    $g = 'Counter tests: one part switched off'
    Row $g 'strict_route off: own UDP question to the network DNS server' 'leaks, and the capture finds it' ((Txt $R.l1) + (Leak 'l1')) ((Wire 'l1').Count -gt 0)
    $many = @(1..20 | Where-Object { (Wire "lm$_").Count -gt 0 }).Count
    Row $g 'strict_route off: 20 names of a Tor program through the Windows DNS service' 'fact: how many leak' "$many of 20 names on the wire; example: $(WireText "lm$(@(1..20 | Where-Object { (Wire "lm$_").Count -gt 0 }) | Select-Object -First 1)")" 'info'
    Row $g 'strict_route off: DNS server on 127.0.0.1' 'fact' (Txt $R.l4) 'info'
    Row $g 'no rule for the bridge program' 'goes wrong: into Tor' ((Txt $R.c1) + '; Tor: ' + (TorText 'c1')) (IsTor $R.c1)
    Row $g 'no rule for HTTPS questions' 'goes to Tor and gets an answer' ((Txt $R.c2) + '; Tor: ' + (TorText 'c2')) (@(TorSaw 'c2').Count -gt 0)
    Row $g 'tunnel without IPv6: bare IPv6 address' 'refused, not past the tunnel' (Txt $R.v1) ([bool]$R.v1.err)
    Row $g 'tunnel without IPv6: name' 'IPv4 fake address only' ((Txt $R.v2) + '; AAAA: ' + (Txt $R.v3)) (@($R.v2.res).Count -eq 1 -and @($R.v3.ans).Count -eq 0)

    $g = 'Rules for sites'
    Row $g 'country rule (direct), Tor program by name' "direct to the country's address" ((Txt $R.s1) + '; Tor: ' + (TorText 's1') + (Leak 's1')) ((IsNet $R.s1) -and @(TorSaw 's1' | Where-Object { $_.kind -eq 'connect' }).Count -eq 0 -and (NoLeak 's1'))
    Row $g 'counter test: the same without resolve' 'the rule silently does nothing: Tor' (Txt $R.x1) (IsTor $R.x1)
    Row $g 'country rule, fake IPv6 address' 'direct' (Txt $R.s14) (IsNet $R.s14)
    Row $g 'country rule, bare address' 'direct' (Txt $R.s4) (IsNet $R.s4)
    Row $g 'country rule, program without a rule' 'direct' (Txt $R.so1) (IsNet $R.so1)
    Row $g 'country rule does not fit' 'Tor; the name or the address?' ((Txt $R.s2) + '; Tor: ' + (TorText 's2')) (IsTor $R.s2)
    Row $g 'range rule (direct) by name' 'direct' ((Txt $R.s3) + '; Tor: ' + (TorText 's3')) (IsNet $R.s3)
    Row $g 'counter test: the same without resolve' 'Tor' (Txt $R.x2) (IsTor $R.x2)
    Row $g 'range rule (blocked) by name' 'refused' (Txt $R.s9) ([bool]$R.s9.err)
    Row $g 'counter test: the same without resolve' 'Tor' (Txt $R.x4) (IsTor $R.x4)
    Row $g 'blocked category, Tor program' 'refused' ((Txt $R.s5) + '; Tor: ' + (TorText 's5') + (Leak 's5')) ($R.s5.err -and @(TorSaw 's5').Count -eq 0 -and (NoLeak 's5'))
    Row $g 'blocked category, direct program' 'refused' ((Txt $R.s6) + (Leak 's6')) ($R.s6.err -and (NoLeak 's6'))
    Row $g 'category direct, Tor program' "direct, asked at the network's DNS server" ((Txt $R.s7) + '; Tor: ' + (TorText 's7') + (Leak 's7')) ((IsNet $R.s7) -and (WireDns 's7').Count -gt 0 -and @(TorSaw 's7').Count -eq 0)
    Row $g 'site in both lists' 'blocked' (Txt $R.s8) ([bool]$R.s8.err)
    Row $g 'country in both lists, Tor program' 'blocked' (Txt $R.y1) ([bool]$R.y1.err)
    Row $g 'blocked country, direct program by name' 'refused' (Txt $R.y2) ([bool]$R.y2.err)
    Row $g 'blocked country, direct program, other site' 'direct' (Txt $R.y3) (IsNet $R.y3)
    Row $g '.onion with a country rule in the plan' 'Tor gets the name' ((Txt $R.s10) + '; Tor: ' + (TorText 's10')) (@(TorSaw 's10' | Where-Object { $_.atyp -eq 'name' }).Count -gt 0)
    Row $g 'bare address, name only in the request (own name lookup of a browser)' 'refused by category' ((Txt $R.s11) + '; Tor: ' + (TorText 's11')) ([bool]$R.s11.err)
    Row $g 'counter test: the same without sniff' 'Tor' (Txt $R.x3) (IsTor $R.x3)
    Row $g 'name that does not exist' 'refused' ((Txt $R.s12) + '; Tor: ' + (TorText 's12')) ([bool]$R.s12.err)
    Row $g 'UDP of a Tor program to a country that goes direct' 'fact' ((Txt $R.s13) + '; Tor: ' + (TorText 's13')) 'info'
    Row $g 'direct program by name with a country rule in the plan' 'direct, Tor is not asked' ((Txt $R.sd2) + '; Tor: ' + (TorText 'sd2') + (Leak 'sd2')) ((IsNet $R.sd2) -and @(TorSaw 'sd2').Count -eq 0)
    Row $g 'direct program, UDP to a name, fake IPv4 / IPv6' 'answer' ((Txt $R.sd3) + ' / ' + (Txt $R.sd4)) ([bool]$R.sd3.answer)

    $g = 'Only some programs'
    Row $g 'chosen program by name' 'Tor gets the name' ((Txt $R.m1) + (Leak 'm1')) ((IsTor $R.m1 'app1') -and (NoLeak 'm1'))
    Row $g 'other program by name' 'direct' ((Txt $R.m2) + (Leak 'm2')) (IsNet $R.m2)
    Row $g 'other program, UDP fake IPv4 / IPv6' 'answer' ((Txt $R.m3) + ' / ' + (Txt $R.m8)) ([bool]$R.m3.answer)
    Row $g 'chosen program, UDP' 'refused' (Txt $R.m4) (-not $R.m4.answer)
    Row $g 'chosen program, own UDP question' 'fake address' ((Txt $R.m5) + (Leak 'm5')) ((Fake4 $R.m5) -and (NoLeak 'm5'))
    Row $g 'blocked program' 'refused' (Txt $R.m6) ([bool]$R.m6.err)
    Row $g 'TXT question of another program' 'through Tor' ((Txt $R.m7) + '; Tor: ' + (TorText 'm7')) (@(TorSaw 'm7').Count -gt 0)
    Row $g 'other program while Tor is gone' 'direct' (Txt $R.m10) (IsNet $R.m10)
    Row $g 'TXT question while Tor is gone' 'fact' (Txt $R.m11) 'info'
    $i1 = @($Capture.events | Where-Object { $_.proto -eq 'icmp' -and $_.src -eq $RealIp -and $_.dst -like '185.199.*' -and $_.t -lt $PingIcmpFrom }).Count
    $i2 = @($Capture.events | Where-Object { $_.proto -eq 'icmp' -and $_.src -eq $RealIp -and $_.dst -like '185.199.*' -and (Between $_ $PingIcmpFrom ($PingIcmpTo + 1)) }).Count
    Row $g 'ping of a name' 'echo leaves with the real address' "$i1 packets; $((($R.m9 -split "`n") | Where-Object { $_ -match 'Reply|unreach|timed' } | Select-Object -First 1))" ($i1 -gt 0)
    Row $g 'ping of a name with a resolve rule for ICMP' 'echo leaves with the real address' "$i2 packets; $((($R.m12 -split "`n") | Where-Object { $_ -match 'Reply|unreach|timed' } | Select-Object -First 1))" ($i2 -gt 0)

    $g = 'Another DNS server while the tunnel is up'
    foreach ($s in $DnsSteps) {
        $want = if ($s[1]) { $s[1] } else { $NetDns }
        $text = @(); $ok = $true; $firstRight = $null
        foreach ($id in $s[4]) {
            $r1 = $R[$id]; $to = @(WireDns $id | ForEach-Object { $_.dst } | Select-Object -Unique)
            $right = (IsNet $r1) -and ($to -contains $want -or $want -eq '127.0.0.1')
            if ($s[0] -eq 'own') { $right = ($to.Count -eq 0) }
            if ($right -and $null -eq $firstRight) { $firstRight = [Math]::Round($r1.t - $s[2], 1) }
            if (-not $right -and $null -ne $firstRight) { $ok = $false }
            $text += "$([Math]::Round($r1.t - $s[2], 1))s:" + $(if (IsNet $r1) { 'ok' } else { "$($r1.err)" }) + '@' + (@($to | ForEach-Object { Short $_ }) -join '+')
        }
        Row $g "$($s[0]): $(if ($s[1]) { $s[1] } else { 'back to the one of the network' })" 'asked within 10 s' ("setting took $([Math]::Round($s[3] - $s[2], 1)) s, right after $firstRight s; " + ($text -join ' ')) ($null -ne $firstRight -and $firstRight -lt 10)
    }

    $g = 'After the stop'
    foreach ($s in $Stops) {
        $t = $s[1]; $no = $s[4]
        foreach ($app in 'direct', 'tor') {
            $f = "$Lab\work\k$no$app.jsonl"
            $lines = @(if (Test-Path $f) { Get-Content $f | ForEach-Object { $_ | ConvertFrom-Json } })
            $new = @($lines | Where-Object { $_.new -and $_.new.t -gt $t.to } | ForEach-Object { $_.new })
            $before = @($lines | Where-Object { $_.new -and $_.new.t -lt ($t.to - 1) } | ForEach-Object { $_.new })
            $lastFake = @($new | Where-Object { @($_.res | Where-Object { $_ -match '^(198\.1[89]\.|fdfe:)' }).Count } | ForEach-Object { [Math]::Round($_.t - $t.to, 1) }) | Select-Object -Last 1
            $firstReal = @($new | Where-Object { $_.way -eq 'NET' } | ForEach-Object { [Math]::Round($_.t - $t.to, 1) }) | Select-Object -First 1
            $holds = $false
            if ($null -ne $firstReal) { $holds = ($null -eq $lastFake -or $lastFake -lt 10) }
            $syn = @($Capture.events | Where-Object { $_.syn -and $_.dst -like '198.1*' -and (Between $_ $t.to ($t.to + 22)) }).Count
            $exp = if ($s[0][0] -eq 'ttl600' -and $s[0][1] -eq 'kill' -and -not $s[0][2]) { 'counter test: the fake address stays' } else { 'real address within 10 s' }
            $pass = if ($exp -like 'counter*') { -not $holds } else { $holds }
            Row $g "$($s[0][0]), ended by $($t.how)$(if ($s[0][2]) { ' + cache emptied' }), $app program" $exp ("before: $(@($before | Select-Object -Last 1 | ForEach-Object { $_.way })), last fake address after $lastFake s, first real answer after $firstReal s; cache right after the stop: $(@($s[2] | Select-Object -First 3) -join ', '); connection tries to old fake addresses on the wire: $syn; process end $($t.stopMs) ms, adapter gone $($t.goneMs) ms") $pass
        }
    }
    $g = 'Old fake address in a new tunnel'
    Row $g 'same range at the next start' 'counter test: may end at another site' "old address $($R.qold): " 'info'
    $x = Txt $R.qhttl1; $names = @($K.Keys | Where-Object { $_ -like 'qttl1*' -and $R.qhttl1.torName -and $R.qhttl1.torName.Contains($K[$_]) })
    Row $g 'same range: where does the old address lead' 'the name of another program' ($x + $(if ($names.Count) { " = a name asked by another program" })) ($names.Count -gt 0)
    Row $g 'other range at the next start' 'refused' (Txt $R.qhepoch1) ([bool]$R.qhepoch1.err)

    $g = 'Real Tor, tunnel first'
    Row $g 'Tor without a bridge behind the tunnel' '100 %' "100 % after $([Math]::Round([double]$Real.plain, 1)) s" ($null -ne $Real.plain)
    Row $g 'Tor with Snowflake (lyrebird, front names, UDP) behind the tunnel' '100 %' "bridge lines: $($Real.snowLines), last $($Real.snowLast) %, 100 % after $(if ($Real.snow) { [Math]::Round([double]$Real.snow, 1) }) s, UDP connections sent out directly: $($Real.udpDirect)" ($null -ne $Real.snow)
    Row $g 'program without a rule: check.torproject.org' 'IsTor true' (($Real.viaTor -replace '"IP":"[^"]+"', '"IP":"<exit>"')) ($Real.viaTor -match '"IsTor":\s*true')
    Row $g 'direct program: check.torproject.org' 'IsTor false' (($Real.direct -replace '"IP":"[^"]+"', '"IP":"<own>"')) ($Real.direct -match '"IsTor":\s*false')
    Row $g 'a real .onion site' 'answer' (Txt $R.z1) ([bool]$R.z1.status)
    Row $g 'the same with curl' 'fact' $Real.curlOnion 'info'
    Row $g 'TXT question through Tor' 'answers' "status $($R.z2.status), $(@($R.z2.ans).Count) answers, $($R.z2.ms) ms" (@($R.z2.ans).Count -gt 0)
    Row $g 'country rule with the real Tor: a German site' 'direct' ((Txt $R.z3) + '; ' + ($Real.heise -join ', ')) ([bool]($Real.heise -match '^direct'))
    Row $g 'time to the first byte of a new name, with resolve / without' 'fact' "with: $($Real.msResolve -join ', ') ms; without: $($Real.msPlain -join ', ') ms" 'info'

    $left = @(Get-NetAdapter -ErrorAction SilentlyContinue | Where-Object { $_.Name -like 'OnionHopLab*' }).Count
    $fw = @(Get-NetFirewallRule -ErrorAction SilentlyContinue | Where-Object { $_.DisplayName -like 'sing-tun*' }).Count
    Row 'Left over at the end' 'adapters, firewall rules' 'no adapter' "$left adapters, $fw firewall rules 'sing-tun (path)'" ($left -eq 0)

    $l = New-Object System.Collections.ArrayList
    $no = @($Rows | Where-Object { $_.passed -eq 'NO' })
    [void]$l.Add('# E1 on Windows'); [void]$l.Add('')
    [void]$l.Add("$(@($Rows | Where-Object { $_.passed -eq 'yes' }).Count) cases as expected, $($no.Count) not, $(@($Rows | Where-Object { $_.passed -eq 'info' }).Count) facts without an expectation.")
    [void]$l.Add('')
    foreach ($n in $Notes) { [void]$l.Add("- $n") }
    $c = @($Capture.packets.PSObject.Properties | ForEach-Object { "$($_.Name) $($_.Value)" }) -join ', '
    [void]$l.Add("- capture: $([Math]::Round($Capture.last - $Capture.first)) s, packets: $c; packets of the tunnel's own adapter left out: $($Capture.insideTunnelAdapter)")
    [void]$l.Add("- tunnel starts: $(@($Tunnels | ForEach-Object { "$($_.config) $($_.startMs)/$($_.readyMs) ms" }) -join ', ') (started / names ready)")
    if (Test-Path "$Out\watchdog.txt") { [void]$l.Add("- the watchdog had to act: $((Get-Content "$Out\watchdog.txt") -join '; ')") }
    foreach ($grp in ($Rows | Group-Object group)) {
        [void]$l.Add(''); [void]$l.Add("## $($grp.Name)"); [void]$l.Add(''); [void]$l.Add('| case | expected | seen | passed |'); [void]$l.Add('|---|---|---|---|')
        foreach ($x in $grp.Group) { [void]$l.Add("| $($x.case) | $($x.expected) | $(($x.seen -replace '\|', '/') -replace '[\r\n]+', ' ') | $($x.passed) |") }
    }
    $text = ($l -join "`n") + "`n"
    if ($Suffix) { $text = $text.Replace($Suffix, 'network.example') }
    foreach ($t in $Tokens) { $text = $text.Replace($t, '<name>') }
    [IO.File]::WriteAllText("$Out\result.md", $text, (New-Object Text.UTF8Encoding $false))
}
