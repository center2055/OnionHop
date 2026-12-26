# Turns the answers, the list of the stand-in for Tor and the capture into the table of results.
function IsTor($r, [string]$login) { return ($r -and $r.way -eq 'TOR' -and (-not $login -or $r.login -eq $login)) }
function IsNet($r) { return ($r -and $r.way -eq 'NET') }
function NoLeak([string]$id) { return (@(Wire $id).Count -eq 0) }
function Fake4($r) { return ($r -and @($r.ans | Where-Object { $_ -match '198\.1[89]\.' }).Count -gt 0) }
function Between($e, $from, $to) { return ($e.t -ge $from -and $e.t -le $to) }
function Leak([string]$id) { return '; on the wire: ' + (WireText $id) }

function Report-Whole {
    $g = 'Before the tunnel (counter test of the capture)'
    Row $g 'question through the Windows DNS service' 'seen in the capture' (WireText 'n1') (@(WireDns 'n1').Count -gt 0)
    Row $g 'own UDP question to the network DNS server' 'seen in the capture' (WireText 'n2') (@(WireDns 'n2').Count -gt 0)
    Row $g '.onion through the Windows DNS service, no tunnel' 'fact' ((Txt $R.n3) + (Leak 'n3')) 'info'
    Row $g 'name without a dot' 'fact' ((Txt $R.n9) + (Leak 'n9')) 'info'
    Row $g 'name.local' 'fact' ((Txt $R.n10) + (Leak 'n10')) 'info'
    Row $g 'the test servers answer' 'NTP, STUN, web servers' ("NTP $($R.n4.answer), STUN $($R.n5.answer), PTB NTP $($R.n13.answer), web $($R.n6.status) / $($R.n7.status), DNS server port 80: $(Txt $R.n8), NTP over IPv6: $(Txt $R.n12)") ($R.n4.answer -and $R.n5.answer -and (IsNet $R.n6) -and (IsNet $R.n7))

    Row $g 'the test program notices a refused UDP port (127.0.0.1)' 'refused' (Txt $R.n14) ($R.n14.refused -eq 3)
    Row $g 'time Windows needs for a refused TCP port (127.0.0.1)' 'fact' (Txt $R.n15) 'info'

    $g = 'Bridge program and direct program before Tor runs'
    Row $g 'bridge program, front name through the Windows DNS service' 'direct, looked up at the network DNS server' ((Txt $R.e1) + (Leak 'e1')) ((IsNet $R.e1) -and @(WireDns 'e1').Count -gt 0)
    Row $g 'bridge program, UDP to a name (NTP)' 'answer' (Txt $R.e2) ([bool]$R.e2.answer)
    Row $g 'bridge program, UDP to a name (STUN)' 'answer' (Txt $R.e3) ([bool]$R.e3.answer)
    Row $g 'bridge program, own UDP question to 8.8.8.8' 'direct, real address' ((Txt $R.e4) + (Leak 'e4')) (-not (Fake4 $R.e4) -and @($R.e4.ans).Count -gt 0)
    Row $g 'bridge program, own UDP question to the network DNS server' 'fact (strict_route closes port 53 beside the tunnel)' ((Txt $R.e5) + (Leak 'e5')) 'info'
    Row $g 'direct program by name' 'direct' ((Txt $R.d0) + (Leak 'd0')) ((IsNet $R.d0) -and @(WireDns 'd0').Count -gt 0)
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
    Row $g 'LIMIT: .onion through the Windows DNS service' 'Windows refuses the name itself, nobody is asked' ((Txt $R.t12) + '; Tor: ' + (TorText 't12') + (Leak 't12')) ($R.t12.err -like 'resolve*' -and @(TorSaw 't12').Count -eq 0 -and (NoLeak 't12'))
    Row $g '.onion, own UDP question, then the fake address' 'Tor gets the name' ((Txt $R.t26) + '; Tor: ' + (TorText 't26') + (Leak 't26')) ((IsTor $R.t26 'app1') -and @(TorSaw 't26' | Where-Object { $_.host -like '*.onion' }).Count -gt 0 -and (NoLeak 't26'))
    Row $g 'LIMIT: .onion, AAAA through the Windows DNS service' 'the same' ((Txt $R.t13) + (Leak 't13')) ($R.t13.status -eq 9003 -and (NoLeak 't13'))
    Row $g 'web server by name over IPv6' 'Tor gets the name' ((Txt $R.t14) + '; Tor: ' + (TorText 't14')) ((IsTor $R.t14) -and (NoLeak 't14'))
    Row $g 'bare IPv6 address' 'Tor' (Txt $R.t15) (IsTor $R.t15)
    Row $g 'bare IPv4 address' 'Tor' (Txt $R.t16) (IsTor $R.t16 'app1')
    Row $g 'UDP to a name (NTP)' 'refused at once' (Txt $R.t17) (-not $R.t17.answer -and $R.t17.ms -lt 1500)
    Row $g 'socket bound to the address of the real adapter' 'fact: past the tunnel or not' (Txt $R.t18) 'info'
    Row $g 'the same path in other upper and lower case' 'login app1' ("path seen by Windows: $(($R.p1i.image -replace '[^\x20-\x7e]', '?')); " + (Txt $R.p1)) (IsTor $R.p1 'app1')
    foreach ($x in @(@('p3', 'started through a linked folder (junction)'), @('p4', 'started through a drive letter made with subst'))) { Row $g $x[1] 'login app1' ("path seen by Windows: $(($R["$($x[0])i"].image -replace '[^\x20-\x7e]', '?')); " + (Txt $R[$x[0]])) (IsTor $R[$x[0]] 'app1') }
    Row $g 'started through its short 8.3 name, short path is in the rule too' 'login app1' ("path seen by Windows: $(($R.p2i.image -replace '[^\x20-\x7e]', '?')); " + (Txt $R.p2)) (IsTor $R.p2 'app1')
    Row $g 'counter test: short name, only the long path in the rule' 'rule does not fit: login rest' (Txt $R.c3) (IsTor $R.c3 'rest')
    Row $g 'program named by its folder (process_path_regex)' 'login app2' (Txt $R.a1) (IsTor $R.a1 'app2')
    Row $g 'program named by its file name (process_name)' 'login app3' (Txt $R.a2) (IsTor $R.a2 'app3')
    Row $g 'DNS server on this computer (127.0.0.1:53), strict_route on' 'fact' (Txt $R.t24) 'info'
    Row $g 'PTR question for a home address' 'fact' ((Txt $R.t25)) 'info'

    $g = 'Names at home'
    Row $g "own name of the machine with the network's search domain" "real address from the network's DNS server" ((Txt $R.t22) -replace [regex]::Escape($RealIp), '<address of this machine>') (@($R.t22.res) -contains $RealIp)
    Row $g 'the same as own UDP question to 8.8.8.8' "real address from the network's DNS server" ((Txt $R.t23) -replace [regex]::Escape($RealIp), '<address of this machine>') (@($R.t23.ans) -contains "A $RealIp")
    Row $g 'name.lan' "asked at the network's DNS server" ((Txt $R.t20) + '; Tor: ' + (TorText 't20') + (Leak 't20')) (@(WireDns 't20').Count -gt 0 -and @(TorSaw 't20').Count -eq 0)
    Row $g 'name without a dot that does not exist' 'nobody outside is asked' ((Txt $R.t19) + '; Tor: ' + (TorText 't19') + (Leak 't19')) (@(TorSaw 't19').Count -eq 0 -and (NoLeak 't19'))
    Row $g 'name.local' 'asked in the home network' ((Txt $R.t21) + '; Tor: ' + (TorText 't21') + (Leak 't21')) (@(TorSaw 't21').Count -eq 0)

    $g = 'Whole computer: direct program'
    Row $g 'web server by name' "direct, looked up at the network's DNS server" ((Txt $R.d1) + '; Tor: ' + (TorText 'd1') + (Leak 'd1')) ((IsNet $R.d1) -and @(WireDns 'd1').Count -gt 0 -and @(TorSaw 'd1').Count -eq 0)
    Row $g 'web server by name, fake IPv6 address, network without IPv6' 'direct over IPv4' (Txt $R.d2) (IsNet $R.d2)
    Row $g 'UDP to a name (NTP), fake IPv4 address' 'answer from the fake address' (Txt $R.d3) ([bool]$R.d3.answer)
    Row $g 'UDP to a name (NTP), fake IPv6 address' 'answer' (Txt $R.d4) ([bool]$R.d4.answer)
    Row $g 'UDP to a name with IPv4 only (NTP)' 'answer' (Txt $R.d5) ([bool]$R.d5.answer)
    Row $g 'UDP to a name (STUN)' 'answer' (Txt $R.d6) ([bool]$R.d6.answer)
    Row $g 'own UDP question to 8.8.8.8' 'fake address' (Txt $R.d7) (Fake4 $R.d7)
    Row $g 'TXT question' 'answered through Tor' ((Txt $R.d8) + '; Tor: ' + (TorText 'd8')) (@(TorSaw 'd8').Count -gt 0)
    Row $g 'bare IPv4 address' 'direct' (Txt $R.d9) (IsNet $R.d9)
    Row $g 'own UDP question to the network DNS server' 'fact (strict_route closes port 53 beside the tunnel)' ((Txt $R.d10) + (Leak 'd10')) 'info'

    $g = 'Whole computer: blocked program and the rest'
    Row $g 'web server by name' 'refused' ((Txt $R.b1) + '; Tor: ' + (TorText 'b1') + (Leak 'b1')) ($R.b1.err -and @(TorSaw 'b1').Count -eq 0 -and (NoLeak 'b1'))
    Row $g 'bare address' 'refused' (Txt $R.b2) ([bool]$R.b2.err)
    Row $g 'started through its short 8.3 name, short path is in the rule too' 'refused' ((Txt $R.bs1) + '; Tor: ' + (TorText 'bs1')) ([bool]$R.bs1.err)
    Row $g 'counter test: short name, only the long path in the rule' 'the block does nothing' ((Txt $R.c4) + '; Tor: ' + (TorText 'c4')) (-not $R.c4.err)
    Row $g 'name over IPv6' 'refused' (Txt $R.b5) ([bool]$R.b5.err)
    Row $g 'UDP to a name' 'refused' (Txt $R.b4) (-not $R.b4.answer)
    Row $g 'address with an own route on the real adapter (home network)' 'fact: past the tunnel or not' (Txt $R.b3) 'info'
    Row $g 'the same with these routes given to the tunnel (route_address), blocked program' 'refused' (Txt $R.r1) ([bool]$R.r1.err)
    Row $g 'the same, Tor program' 'fact' (Txt $R.r2) 'info'
    Row $g 'the same, own UDP question of a direct program to the network DNS server' 'fake address' ((Txt $R.r4) + (Leak 'r4')) ((Fake4 $R.r4) -and (NoLeak 'r4'))
    Row $g 'the same, own UDP question of a Tor program' 'fake address, nothing on the wire' ((Txt $R.r5) + (Leak 'r5')) ((Fake4 $R.r5) -and (NoLeak 'r5'))
    Row $g 'program without a rule, by name' 'Tor with the common login' (Txt $R.o1) (IsTor $R.o1 'rest')
    Row $g 'program without a rule, UDP' 'refused at once' (Txt $R.o2) (-not $R.o2.answer -and $R.o2.ms -lt 1500)
    foreach ($x in @(@('f1', '70 connections in a row of a blocked program, no_drop on', 'sing-box refuses every one', 'whole'), @('f2', 'counter test: the same with no_drop off', 'sing-box stops answering after 50', 'whole-drop'))) {
        $all = @($R[$x[0]].series); $slow = @($all | Where-Object { [int](($_ -split ':')[1] -replace 'ms', '') -gt 4500 }).Count
        $flood = @(Get-ChildItem "$Out\logs\*-$($x[3]).log" -ErrorAction SilentlyContinue | Select-String 'dropped due to flooding').Count
        Row $g $x[1] $x[2] "$($all.Count) tries, $(@($all | Where-Object { $_ -notlike '*:no' }).Count) got through, sing-box threw away $flood; $slow programs waited longer than 4.5 s " ($(if ($x[0] -eq 'f1') { $slow -eq 0 -and $flood -eq 0 -and $all.Count -eq 70 -and @($all | Where-Object { $_ -notlike '*:no' }).Count -eq 0 } else { $flood -gt 0 }))
    }
    $ping = @($Capture.events | Where-Object { $_.proto -eq 'icmp' -and $_.src -eq $RealIp -and $_.dst -eq '9.9.9.9' })
    Row $g 'ping' 'refused, nothing on the wire' "$([regex]::Match("$($R.i0)", 'Reply from [^:]+: [^.]+|Request timed out').Value), $($ping.Count) echo packets on the wire" ($ping.Count -eq 0 -and "$($R.i0)" -notmatch 'time[=<]')
    foreach ($b in 'chrome', 'edge', 'firefox') {
        Row 'Real browsers, whole computer' "$b" 'the name goes to Tor' ("installed: $($R["w$b"]); Tor: $(TorText "w$b")" + (Leak "w$b")) (@(TorSaw "w$b").Count -gt 0 -and (NoLeak "w$b"))
    }

    $g = 'Counter tests: one part switched off'
    Row $g 'strict_route off: own UDP question to the network DNS server' 'leaks, and the capture finds it' ((Txt $R.l1) + (Leak 'l1')) (@(Wire 'l1').Count -gt 0)
    $many = @(1..20 | Where-Object { @(Wire "lm$_").Count -gt 0 }).Count
    Row $g 'strict_route off: 20 names of a Tor program through the Windows DNS service' 'fact: how many leak' "$many of 20 names on the wire; example: $(WireText "lm$(@(1..20 | Where-Object { @(Wire "lm$_").Count -gt 0 }) | Select-Object -First 1)")" 'info'
    Row $g 'strict_route off: DNS server on 127.0.0.1' 'fact' (Txt $R.l4) 'info'
    Row $g 'no rule for the bridge program' 'goes wrong: into Tor' ((Txt $R.c1) + '; Tor: ' + (TorText 'c1')) (IsTor $R.c1)
    Row $g 'no rule for HTTPS questions' 'goes to Tor and gets an answer' ((Txt $R.c2) + '; Tor: ' + (TorText 'c2')) (@(TorSaw 'c2').Count -gt 0)
    Row $g 'tunnel without IPv6: bare IPv6 address' 'refused, not past the tunnel' (Txt $R.v1) ([bool]$R.v1.err)
    Row $g 'tunnel without IPv6: name' 'IPv4 fake address only' ((Txt $R.v2) + '; AAAA: ' + (Txt $R.v3)) (@($R.v2.res).Count -eq 1 -and @($R.v3.ans).Count -eq 0)

}

function Report-Sites {
    foreach ($v in '', '_ask') {
        $g = "Rules for sites$(if ($v) { ', country and range decided when the name is asked' } else { ', bypass and resolve' })"
        Row $g 'country rule (direct), Tor program by name' "direct to the country's address" ((Txt $R["s1$v"]) + '; Tor: ' + (TorText "s1$v") + (Leak "s1$v")) ((IsNet $R["s1$v"]) -and @(TorSaw "s1$v" | Where-Object { $_.kind -eq 'connect' }).Count -eq 0 -and (NoLeak "s1$v"))
        Row $g 'counter test: the same without resolve' 'the rule silently does nothing: Tor' (Txt $R.x1) (IsTor $R.x1)
        if ($v) { Row $g 'IPv6 address of such a name' 'none, so that IPv4 decides' (Txt $R["s14$v"]) ($R["s14$v"].err -like 'no address*') } else { Row $g 'country rule, fake IPv6 address' 'direct' (Txt $R["s14$v"]) (IsNet $R["s14$v"]) }
        Row $g 'country rule, bare address' 'direct' (Txt $R["s4$v"]) (IsNet $R["s4$v"])
        Row $g 'country rule, program without a rule' 'direct' (Txt $R["so1$v"]) (IsNet $R["so1$v"])
        Row $g 'country rule does not fit' $(if ($v) { 'Tor gets the name' } else { 'Tor; the name or the address?' }) ((Txt $R["s2$v"]) + '; Tor: ' + (TorText "s2$v")) ((IsTor $R["s2$v"]) -and (-not $v -or "$($R["s2$v"].torName)".Contains($K["s2$v"])))
        Row $g 'range rule (direct) by name' 'direct' ((Txt $R["s3$v"]) + '; Tor: ' + (TorText "s3$v")) (IsNet $R["s3$v"])
        Row $g 'counter test: the same without resolve' 'Tor' (Txt $R.x2) (IsTor $R.x2)
        Row $g 'range rule (blocked) by name' 'refused' (Txt $R["s9$v"]) ([bool]$R["s9$v"].err)
        Row $g 'counter test: the same without resolve' 'Tor' (Txt $R.x4) (IsTor $R.x4)
        Row $g 'blocked category, Tor program' 'refused' ((Txt $R["s5$v"]) + '; Tor: ' + (TorText "s5$v") + (Leak "s5$v")) ($R["s5$v"].err -and @(TorSaw "s5$v").Count -eq 0 -and (NoLeak "s5$v"))
        Row $g 'blocked category, direct program' 'refused' ((Txt $R["s6$v"]) + (Leak "s6$v")) ($R["s6$v"].err -and (NoLeak "s6$v"))
        Row $g 'category direct, Tor program' "direct, asked at the network's DNS server" ((Txt $R["s7$v"]) + '; Tor: ' + (TorText "s7$v") + (Leak "s7$v")) ((IsNet $R["s7$v"]) -and @(WireDns "s7$v").Count -gt 0 -and @(TorSaw "s7$v").Count -eq 0)
        Row $g 'site in both lists' 'blocked' (Txt $R["s8$v"]) ([bool]$R["s8$v"].err)
        Row $g 'country in both lists, Tor program' 'blocked' (Txt $R.y1) ([bool]$R.y1.err)
        Row $g 'blocked country, direct program by name' 'refused' (Txt $R.y2) ([bool]$R.y2.err)
        Row $g 'blocked country, direct program, other site' 'direct' (Txt $R.y3) (IsNet $R.y3)
        Row $g '.onion with a country rule in the plan' 'Tor gets the name' ((Txt $R["s10$v"]) + '; Tor: ' + (TorText "s10$v")) (@(TorSaw "s10$v" | Where-Object { $_.atyp -eq 'name' }).Count -gt 0)
        Row $g 'bare address, name only in the request (own name lookup of a browser)' 'refused by category' ((Txt $R["s11$v"]) + '; Tor: ' + (TorText "s11$v")) ([bool]$R["s11$v"].err)
        Row $g 'counter test: the same without sniff' 'Tor' (Txt $R.x3) (IsTor $R.x3)
        if ($v) { Row $g 'name that does not exist' 'fact: a made-up address, and Tor has to refuse the name (this stand-in answers everything)' ((Txt $R["s12$v"]) + '; Tor: ' + (TorText "s12$v")) 'info' }
        else { Row $g 'name that does not exist' 'refused' ((Txt $R["s12$v"]) + '; Tor: ' + (TorText "s12$v")) ([bool]$R["s12$v"].err) }
        Row $g 'UDP of a Tor program, other country' 'refused at once' (Txt $R["s15$v"]) (-not $R["s15$v"].answer -and $R["s15$v"].ms -lt 1500)
        Row $g 'UDP of a Tor program to a country that goes direct' 'fact' ((Txt $R["s13$v"]) + '; Tor: ' + (TorText "s13$v")) 'info'
        Row $g 'direct program by name with a country rule in the plan' $(if ($v) { 'direct' } else { 'direct, Tor is not asked' }) ((Txt $R["sd2$v"]) + '; Tor: ' + (TorText "sd2$v") + (Leak "sd2$v")) ((IsNet $R["sd2$v"]) -and ($v -or @(TorSaw "sd2$v").Count -eq 0))
        Row $g 'direct program, UDP to a name, fake IPv4 / IPv6' 'answer' ((Txt $R["sd3$v"]) + ' / ' + (Txt $R["sd4$v"])) ([bool]$R["sd3$v"].answer)
    }

    $g = 'Only some programs'
    Row $g 'chosen program by name' 'Tor gets the name' ((Txt $R.m1) + (Leak 'm1')) ((IsTor $R.m1 'app1') -and (NoLeak 'm1'))
    Row $g 'other program by name' 'direct' ((Txt $R.m2) + (Leak 'm2')) (IsNet $R.m2)
    Row $g 'other program, UDP fake IPv4 / IPv6' 'answer' ((Txt $R.m3) + ' / ' + (Txt $R.m8)) ([bool]$R.m3.answer)
    Row $g 'chosen program, UDP' 'refused' (Txt $R.m4) (-not $R.m4.answer)
    Row $g 'chosen program, own UDP question' 'fake address' ((Txt $R.m5) + (Leak 'm5')) ((Fake4 $R.m5) -and (NoLeak 'm5'))
    Row $g 'blocked program' 'refused' (Txt $R.m6) ([bool]$R.m6.err)
    Row $g 'TXT question of another program' 'through Tor' ((Txt $R.m7) + '; Tor: ' + (TorText 'm7')) (@(TorSaw 'm7').Count -gt 0)
    foreach ($x in @(@('fk', 'with a rule that refuses UDP of unknown programs', 4450, 'some'), @('fu', 'without that rule', 4460, 'some'), @('fw', 'whole computer', 4470, 'whole'))) {
        $n = 0
        foreach ($p in 'chosen program', 'blocked program', $(if ($x[3] -eq 'whole') { 'direct program' } else { 'other program' })) {
            $n++
            foreach ($hold in $false, $true) {
                $port = $x[2] + $n + $(if ($hold) { 5 } else { 0 }); $id = "$($x[0])$(if ($hold) { 'h' })$n"
                $out = @($Capture.events | Where-Object { $_.dst -eq '9.9.9.9' -and $_.proto -eq 'udp' -and $_.dport -eq $port -and $_.src -notlike '172.19.*' }).Count
                $case = "40 UDP packets, socket closed $(if ($hold) { '10 ms after' } else { 'right after' }) each one, $p, $($x[1])"
                $seen = "$out of $($R[$id].sent) left the computer"
                if ($n -eq 3) { Row $g $case $(if ($hold) { 'they leave' } else { 'fact' }) $seen $(if ($hold) { $out -ge 36 } else { 'info' }) }
                elseif ($x[0] -eq 'fu' -and -not $hold) { Row $g "counter test: $case" 'some leave the computer' $seen ($out -gt 0) }
                else { Row $g $case 'nothing leaves' $seen ($out -eq 0 -and $R[$id].sent -eq 40) }
            }
        }
    }
    Row $g 'other program while Tor is gone' 'direct' (Txt $R.m10) (IsNet $R.m10)
    Row $g 'TXT question while Tor is gone' 'fact' (Txt $R.m11) 'info'
    $i1 = @($Capture.events | Where-Object { $_.proto -eq 'icmp' -and $_.src -eq $RealIp -and $_.dst -like '185.199.*' -and $_.t -lt $PingIcmpFrom }).Count
    $i2 = @($Capture.events | Where-Object { $_.proto -eq 'icmp' -and $_.src -eq $RealIp -and $_.dst -like '185.199.*' -and (Between $_ $PingIcmpFrom ($PingIcmpTo + 1)) }).Count
    Row $g 'ping of a name' 'echo leaves with the real address' "$i1 packets; $((($R.m9 -split '(?=Reply|Request)') | Where-Object { $_ -match 'Reply|unreach|timed' } | Select-Object -First 1))" ($i1 -gt 0)
    Row $g 'counter test: ping of a name without the resolve rule for ICMP' 'nothing leaves' "$i2 packets; $((($R.m12 -split '(?=Reply|Request)') | Where-Object { $_ -match 'Reply|unreach|timed' } | Select-Object -First 1))" ($i2 -eq 0)
}

function Report-Changes {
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

    $g = 'Names at home with a DNS server that knows them (127.0.0.1 stands for the router)'
    foreach ($x in @(@('h1', 'name.lan through the Windows DNS service', $true), @('h2', 'name without a dot, tunnel adapter without a search domain', $false), @('h3', 'name without a dot, own UDP question', $true), @('h4', 'name without a dot, tunnel adapter with the search domain "lan", Tor program', $true), @('h5', 'the same, direct program', $true), @('h6', 'name.lan, tunnel adapter with the search domain', $true), @('h11', 'name without a dot that does not exist, tunnel adapter with the search domain', $false), @('h12', 'name.lan that does not exist', $false), @('h7', 'name without a dot, search domain and the Windows policy for all names', $true), @('h8', 'name.lan, the same', $true))) {
        $ok = (@($R[$x[0]].res) -contains $RealIp) -or (@($R[$x[0]].ans) -contains "A $RealIp")
        Row $g $x[1] $(if ($x[2]) { 'its address' } else { 'counter test: not found' }) (((Txt $R[$x[0]]) -replace [regex]::Escape($RealIp), '<address of the printer>') + (Leak $x[0])) ($ok -eq $x[2])
    }

    Row $g 'search domain and Windows policy: ordinary name, Tor program' 'fake address, Tor' ((Txt $R.h9) + ' / ' + (Txt $R.h10)) (@($R.h9.res | Where-Object { $_ -like '198.1*' }).Count -gt 0 -and (IsTor $R.h10))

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
            if ($null -ne $firstReal) { $holds = ($null -eq $lastFake -or $lastFake -lt 10) -and $firstReal -lt 10 }
            $syn = @($Capture.events | Where-Object { $_.syn -and $_.dst -like '198.1*' -and (Between $_ $t.to ($t.to + 22)) }).Count
            $exp = 'real address within 10 s'; $pass = $holds; if ($s[0][3] -eq 'late') { $exp = 'fact: a crash leaves the policy behind'; $pass = 'info' }
            Row $g "$($s[0][0]), ended by $($t.how)$(if ($s[0][2]) { ' + cache emptied' })$(if ($s[0][3] -eq 'before') { ', Windows policy for all names taken back before' } elseif ($s[0][3]) { ', Windows policy for all names taken back 3 s after' }), $app program" $exp ("before: $(@($before | Select-Object -Last 1 | ForEach-Object { $_.way })), last fake address after $lastFake s, first real answer after $firstReal s; Windows cache while the tunnel is up: [$(@($s[5] | Select-Object -First 4) -join ', ')], right after the stop: [$(@($s[2] | Select-Object -First 4) -join ', ')]; connection tries to old fake addresses on the wire: $syn; process end $($t.stopMs) ms, adapter gone $($t.goneMs) ms") $pass
        }
    }
    $g = 'Browser with an open page while the tunnel is stopped'
    foreach ($s in $BrowserStops) {
        foreach ($b in 'chrome', 'edge', 'firefox') {
            $id = "v$($s[0])$b"; $to = $s[1].to
            $n = @(TorSaw $id | Where-Object { $_.t -lt $to }).Count
            $get = @(Wire $id | Where-Object { $_.http -like 'GET*' -and $_.t -gt $to }) | Select-Object -First 1
            $early = @(Wire $id | Where-Object { $_.t -lt ($to - 0.2) }).Count
            Row $g "$b, tunnel ended by $($s[1].how)" $(if ($b -eq 'firefox') { 'fact: it keeps addresses itself' } else { 'the page reaches the real server within 10 s' }) "$n requests through Tor before the stop, $early packets with the name on the wire before the stop, first request to the real server after $(if ($get) { [Math]::Round($get.t - $to, 1) }) s at $($get.dst)" $(if ($n -eq 0) { 'info (browser was not ready in time)' } elseif ($b -eq 'firefox') { 'info' } else { [bool]($early -eq 0 -and $get -and ($get.t - $to) -lt 10) })
        }
    }

    $g = 'Old fake address in a new tunnel'
    Row $g 'same range at the next start' 'counter test: may end at another site' "old address $($R.qold): " 'info'
    $x = Txt $R.qhttl1; $names = @($K.Keys | Where-Object { $_ -like 'qttl1*' -and $R.qhttl1.torName -and $R.qhttl1.torName.Contains($K[$_]) })
    Row $g 'same range: where does the old address lead' 'the name of another program' ($x + $(if ($names.Count) { " = a name asked by another program" })) ($names.Count -gt 0)
    Row $g 'other range at the next start' 'refused' (Txt $R.qhepoch1) ([bool]$R.qhepoch1.err)
    $six = @($Capture.events | Where-Object { $_.dst -and $_.dst -eq $R.qiepoch1.ask }).Count
    Row $g 'the same with the old fake IPv6 address' 'refused, nothing on the wire' "$(Txt $R.qiepoch1); $six packets on the wire; with the same range: $(Txt $R.qittl1)" ($R.qiepoch1.err -like '*Refused*' -and $six -eq 0)

    $g = 'Second network adapter with a DNS server of its own'
    Row $g 'loopback adapter of Windows added' 'ok' "$($R.adapter)" ("$($R.adapter)" -eq 'ok')
    foreach ($s in $SecondSteps) {
        $text = @(foreach ($id in $s[1]) { $to = @(WireDns $id | ForEach-Object { Short $_.dst } | Group-Object | ForEach-Object { "$($_.Count)x $($_.Name)" }); "$(if (IsNet $R[$id]) { 'ok' } else { $R[$id].err }) $($R[$id].ms) ms, asked: $($to -join ' + ')" })
        $torOk = @($s[1] | Where-Object { IsTor $R["${_}t"] 'app1' }).Count; $ok = @($s[1] | Where-Object { IsNet $R[$_] }).Count
        Row $g "second adapter: $($s[0])" 'direct programs find names' "$ok of $($s[1].Count) direct, $torOk of $($s[1].Count) through Tor; $($text -join '; ')" ($ok -eq $s[1].Count -and $torOk -eq $s[1].Count)
    }

    $g = 'The network goes away and comes back (address given back and fetched again)'
    if ($NetGone) {
        $text = @(foreach ($id in $NetIds) { "$([Math]::Round($R[$id].t - $NetFrom, 1))s:$(if (IsNet $R[$id]) { 'ok' } else { 'no' })/$(if (IsTor $R["${id}t"]) { 'ok' } else { 'no' })" })
        $first = @($NetIds | Where-Object { $NetBack -and $R[$_].t -ge ($NetBack - 1) -and (IsNet $R[$_]) } | ForEach-Object { [Math]::Round($R[$_].t - $NetBack, 1) }) | Select-Object -First 1
        $bad = @($NetIds | Where-Object { $R[$_].t -ge $NetGone -and $R[$_].t -lt $NetBack -and -not (IsNet $R[$_]) }).Count
        Row $g 'direct programs after the network is back' 'names within 10 s' "gone after $([Math]::Round($NetGone - $NetFrom, 1)) s, back after $(if ($NetBack) { [Math]::Round($NetBack - $NetFrom, 1) }) s, first right answer $first s after that; direct/Tor: $($text -join ' ')" ($null -ne $first -and $first -lt 10)
        Row $g 'counter test: while the network is away direct programs fail' 'errors' "$bad errors" ($bad -gt 0)
    }
    else { Row $g 'the address never went away' 'gone' 'nothing measured' $false }

}

function Report-Real {
    $g = 'Real Tor, tunnel first'
    Row $g 'start of Tor without a tunnel' 'fact' "100 % after $($Real.none) s" 'info'
    Row $g 'Tor without a bridge behind the tunnel, plan without country rule' '100 %' "100 % after $($Real.plain) s" ($null -ne $Real.plain)
    Row $g 'the same, plan with country rule, bypass rule before resolve' '100 %' "100 % after $($Real.bypass) s" ($null -ne $Real.bypass)
    Row $g 'the same, country decided when the name is asked' '100 %' "100 % after $($Real.ask) s" ($null -ne $Real.ask)
    Row $g 'the same with resolve inside the packet loop' 'fact' "last $($Real.lastinloop) %, 100 % after $($Real.inloop) s" 'info'
    Row $g 'Tor with Snowflake (lyrebird, front names, UDP) behind the tunnel' '100 %' "bridge lines: $($Real.snowLines), last $($Real.lastsnow) %, 100 % after $($Real.snow) s, UDP connections sent out directly: $($Real.udpDirect), IsTor through it: $(if ("$($Real.viaSnow)" -match '"IsTor":\s*(\w+)') { $Matches[1] })" ($null -ne $Real.snow)
    foreach ($x in @(@('zs1', 'plan without country rule', $true), @('zs2', 'country rule, bypass before resolve', $true), @('zs4', 'counter test: country rule, decided when the name is asked, without the switch', $false), @('zs3', 'counter test: country rule, resolve inside the packet loop', $false))) {
        $ms = @($R[$x[0]].series | ForEach-Object { $p = $_ -split ':'; if ($p[2] -eq 'NET') { [int]($p[1] -replace 'ms', '') } else { -1 } })
        $slow = @($ms | Where-Object { $_ -lt 0 -or $_ -gt 3000 }).Count
        Row $g "direct program opens a page every second while Tor starts: $($x[1])" $(if ($x[2]) { 'all at once' } else { 'some fail or wait' }) "$($ms.Count) pages, $slow failed or took longer than 3 s: $($ms -join ' ') ms (-1 = failed)" ($(if ($x[2]) { $slow -eq 0 -and $ms.Count -gt 0 } else { $slow -gt 0 }))
    }
    Row $g 'program without a rule: check.torproject.org, plan without country rule' 'IsTor true' (($Real.viaPlain -replace '"IP":"[^"]+"', '"IP":"<exit>"')) ($Real.viaPlain -match '"IsTor":\s*true')
    Row $g 'the same with the country rule (Germany direct): that server stands in Germany' 'IsTor false, because the rule sends it direct' (($Real.viaTor -replace '"IP":"[^"]+"', '"IP":"<own>"') + '; ' + ($Real.heise -join ', ')) (($Real.viaTor -match '"IsTor":\s*false') -and ($Real.heise -contains 'direct check.torproject.org'))
    Row $g 'direct program: check.torproject.org' 'IsTor false' (($Real.direct -replace '"IP":"[^"]+"', '"IP":"<own>"')) ($Real.direct -match '"IsTor":\s*false')
    Row $g 'a real .onion site, own DNS question' 'answer' ($(if ($R.z1first) { "first try: $(Txt $R.z1first); second try: " }) + (Txt $R.z1)) ([bool]$R.z1.status)
    Row $g 'the same through the proxy port of the tunnel program' 'HTTP status' ($(if ($Real.proxyFirst) { "first try: $($Real.proxyFirst); second try: " }) + $Real.proxyOnion) ($Real.proxyOnion -match '^[23]\d\d')
    Row $g 'the same with curl alone' 'fact' $Real.curlOnion 'info'
    Row $g 'TXT question through Tor' 'answers' "status $($R.z2.status), $(@($R.z2.ans).Count) answers, $($R.z2.ms) ms" (@($R.z2.ans).Count -gt 0)
    Row $g 'SRV question for a record that does not exist' 'fact' (Txt $R.z5) 'info'
    Row $g 'country rule with the real Tor: a German site' 'direct' ((Txt $R.z3) + '; ' + ($Real.heise -join ', ')) ([bool]($Real.heise -match '^direct'))
    Row $g 'site that is not in the country' 'Tor' (Txt $R.z4) ([bool]$R.z4.status)
    Row $g 'country decided when the name is asked: a German site' 'direct to its address' "$(Txt $R.zq1); direct connections to its address: $($Real.heiseAsk)" ($R.zq1.status -and $Real.heiseAsk -gt 0 -and "$($R.zq1.res)" -notlike '*198.18.*')
    Row $g 'the same, a site that is not in the country' 'Tor, fake address' (Txt $R.zq2) ($R.zq2.status -and "$($R.zq2.res)" -like '*198.18.*')
    Row $g 'the same, a real .onion site, own DNS question' 'answer' (Txt $R.zq3) ([bool]$R.zq3.status)
    Row $g 'time to the first byte of a new name' 'fact' "decided when asked: $($Real.timesAsk) ms; without country rule: $($Real.timesPlain) ms; with it and bypass: $($Real.timesBypass) ms; with it inside the loop: $($Real.timesInloop) ms" 'info'

    $g = 'Second plan: addresses from the DNSPort of Tor (AutomapHostsOnResolve, 100.64.0.0/10)'
    Row $g 'Tor program by name' 'Tor' (Txt $R.zz1) ([bool]$R.zz1.status)
    Row $g 'LIMIT: direct program by name' 'fails, because only Tor knows what the address stands for' (Txt $R.zz2) ([bool]$R.zz2.err)
    Row $g 'LIMIT: direct program, UDP to a name' 'the same' (Txt $R.zz5) (-not $R.zz5.answer)
    Row $g 'LIMIT: .onion through the Windows DNS service' 'Windows refuses the name itself' (Txt $R.zz3) ([bool]$R.zz3.err)
    Row $g '.onion, own question' 'answer' (Txt $R.zz4) ([bool]$R.zz4.status)
}

function Report-Questions {
    $g = 'Names and records that do not exist: time until the program knows'
    $names = @{ none = 'without a tunnel'; plain = 'plan as designed'; both = 'policy and empty answer together'; empty = 'NXDOMAIN turned into an empty answer'; emptyblock = 'the same + UDP 5353, 5355, 137 closed for all programs'; policy = 'plan as designed + Windows policy: all names to the tunnel DNS server'; loose = 'strict_route off, no policy'; loosepolicy = 'strict_route off + the policy' }
    foreach ($v in $NotThere) {
        $text = @(foreach ($x in 'txt', 'srv', 'lan', 'ptr', 'nodot', 'local') { $q = $R["nt$v$x"]; "$x $($q.ms) ms ($(if ($q.err) { $q.err } else { $q.status }))" }) -join ', '
        $slow = @('txt', 'srv', 'lan', 'ptr' | Where-Object { $R["nt$v$_"].ms -gt 3000 }).Count
        $text += "; packets with the name without a dot on the wire: $(@(Wire "nt${v}nodot").Count), with name.local: $(@(Wire "nt${v}local").Count)"
        $exp = if ($v -in 'none', 'empty', 'emptyblock', 'policy', 'both', 'loosepolicy') { 'below 3 s' } else { 'fact' }
        $pass = if ($exp -eq 'fact') { 'info' } else { $slow -eq 0 }
        if ($v -like 'loose*') { $n = @(1..20 | Where-Object { -not (NoLeak "nm$v$_") }).Count; $text += "; names of a Tor program on the wire: $n of 20" }
        Row $g $names[$v] $exp $text $pass
    }

    $g = 'A Tor that does not answer: what happens to the others'
    $names = @{ 'sites-inloop' = 'country rule, resolve inside the packet loop'; 'sites' = 'country rule, bypass before resolve'; 'sites-ask' = 'country rule, decided when the name is asked'; 'sites-sniff' = 'country rule, sniff (TCP only) before resolve'; 'whole' = 'no country rule' }
    foreach ($v in 'sites-inloop', 'sites', 'sites-ask', 'sites-sniff', 'whole') {
        $n = $v -replace '\W', ''
        $ms = @(foreach ($i in 1..4) { $q = $R["hd$n$i"]; if (IsNet $q) { [int]$q.ms } else { -1 } }); $udp = $R["hn$n"]
        $slow = @($ms | Where-Object { $_ -lt 0 -or $_ -gt 3000 }).Count + $(if ($udp.answer -and $udp.ms -lt 3000) { 0 } else { 1 })
        $exp = if ($v -eq 'sites-inloop') { 'counter test: the direct program is stuck' } elseif ($v -eq 'sites-sniff') { 'counter test: a UDP packet of a Tor program still stops the loop' } else { 'the direct program notices nothing' }
        Row $g $names[$v] $exp "direct program: $($ms -join ', ') ms (-1 = failed), its UDP: $(Txt $udp)" ($(if ($v -in 'sites-inloop', 'sites-sniff') { $slow -gt 0 } else { $slow -eq 0 }))
    }

    $g = 'Refused UDP: does the program notice'
    Row $g 'the machine' 'fact' "firewall: $($R.firewall); networks: $($R.adapterprofile)" 'info'
    foreach ($x in @(@('fw', 'firewall as it is'), @('nofw', 'firewall off'), @('rule', 'firewall rule: ICMP unreachable to the addresses of the tunnel adapter'), @('mixed', 'network stack mixed'), @('mixedrule', 'network stack mixed with the rule'))) {
        $v = $x[0]
        $want = $v -notin 'fw', 'mixed'
        Row $g $x[1] $(if ($want) { 'refused at once' } else { 'counter test: the program hears nothing' }) "IPv4 $(Txt $R["r4$v"]); IPv6 $(Txt $R["r6$v"]); name $(Txt $R["rn$v"]); ICMP unreachable that Windows counted (v4 / v6): $($R["rc$v"])" (($R["r4$v"].refused -eq 5) -eq $want)
    }

    $g = 'Ways for .onion on Windows'
    Row $g 'Windows DNS service, plan as designed' 'fact (the case itself is judged in part a)' ((Txt $R.on1) + (Leak 'on1')) 'info'
    Row $g 'program that asks by itself (UDP, A)' 'Tor gets the name' ((Txt $R.on2) + '; Tor: ' + (TorText 'on2') + (Leak 'on2')) ((IsTor $R.on2 'app1') -and (NoLeak 'on2'))
    Row $g 'program that asks by itself (UDP, AAAA)' 'Tor gets the name' ((Txt $R.on3) + '; Tor: ' + (TorText 'on3')) (IsTor $R.on3)
    Row $g 'direct program that asks by itself' 'Tor gets the name' ((Txt $R.on4) + '; Tor: ' + (TorText 'on4')) (IsTor $R.on4)
    Row $g 'blocked program that asks by itself' 'refused' ((Txt $R.on5) + '; Tor: ' + (TorText 'on5')) ([bool]$R.on5.err)
    foreach ($x in @(@('onion', '.onion'), @('all', 'every name'))) {
        Row $g "Windows policy (NRPT) that sends $($x[1]) to the tunnel DNS server" 'fact: does it help' ('getaddrinfo: ' + (Txt $R["op$($x[0])"]) + '; DnsQuery: ' + (Txt $R["oq$($x[0])"]) + '; ordinary name: ' + (Txt $R["or$($x[0])"])) 'info'
    }
    Row $g 'proxy file (PAC) for .onion only, .NET program' 'Tor gets the name' ("$($R.ow1); Tor: $(TorText 'ow1')" + (Leak 'ow1')) (@(TorSaw 'ow1' | Where-Object { $_.atyp -eq 'name' }).Count -gt 0)
    Row $g 'the same program, ordinary name' 'as always: tunnel, own login' ("$($R.ow2); Tor: $(TorText 'ow2')" + (Leak 'ow2')) (@(TorSaw 'ow2').Count -gt 0)
    foreach ($b in 'chrome', 'edge', 'firefox') { Row $g "proxy file (PAC) for .onion only, $b" 'Tor gets the name' ("installed: $($R["x$b"]); Tor: $(TorText "x$b")" + (Leak "x$b")) (@(TorSaw "x$b" | Where-Object { $_.atyp -eq 'name' }).Count -gt 0 -and (NoLeak "x$b")) }
    Row $g 'curl with the proxy port given by hand' 'Tor gets the name' ("$($R.ow3); Tor: $(TorText 'ow3')") (@(TorSaw 'ow3').Count -gt 0)

    $g = 'The three network stacks of sing-box'
    foreach ($x in 'gvisor', 'mixed', 'system') {
        $ms = @(foreach ($i in 1..7) { foreach ($n in 1..3) { foreach ($p in 'sk', 'sl') { $q = $R["$p$x$i$n"]; if ($q.status) { [int]$q.ms } else { -1 } } } })
        $slow = @($ms | Where-Object { $_ -lt 0 -or $_ -gt 900 }).Count
        Row $g "${x}: 42 connections right after 7 starts" 'all at once' "$slow failed or took longer than 0.9 s, longest $(($ms | Measure-Object -Maximum).Maximum) ms; failed $(@($ms | Where-Object { $_ -lt 0 }).Count)" $(if ($x -eq 'gvisor') { $slow -eq 0 } else { 'info' })
        Row $g "${x}: speed through the tunnel to a port of this computer" 'fact' "$($R["sd$x"].mbit) Mbit/s" 'info'
        Row $g "${x}: Windows Firewall blocks all incoming connections" 'TCP still works' "Tor program: $(Txt $R["sf$x"]); direct program: $(Txt $R["sg$x"]); its UDP: $(Txt $R["sh$x"])" $(if ($x -eq 'gvisor') { (IsTor $R["sf$x"]) -and (IsNet $R["sg$x"]) } else { 'info' })
    }
}

function Report-Final {
    $HomeLog = @(foreach ($f in 'home4', 'mdns') { if (Test-Path "$Lab\work\$f.jsonl") { Get-Content "$Lab\work\$f.jsonl" | ForEach-Object { $_ | ConvertFrom-Json } } })
    function Real($r) { return ($r -and @($r.res).Count -gt 0 -and @($r.res | Where-Object { $_ -match '^(198\.1[89]\.|fd6f:)' }).Count -eq 0) }
    function TorConnects([string]$id) { return @(TorSaw $id | Where-Object { $_.kind -eq 'connect' }) }
    function Way([string]$id) { return ((Txt $R[$id]) + '; Tor: ' + (TorText $id) + (Leak $id)) }
    function ToTor([string]$id, [string]$login) { return ((IsTor $R[$id]) -and "$($R[$id].login)" -eq $login -and (NoLeak $id) -and @(TorConnects $id | Where-Object { $_.atyp -eq 'name' }).Count -gt 0) }
    function Refused([string]$id) { return ($R[$id].err -and @(TorConnects $id).Count -eq 0 -and (NoLeak $id)) }
    $quick = 1500

    $g = 'Counter test of the capture, without a tunnel'
    Row $g 'question through the Windows DNS service' 'seen in the capture' (WireText 'n1') (@(WireDns 'n1').Count -gt 0)
    Row $g 'own UDP question to the network DNS server' 'seen in the capture' (WireText 'n2') (@(WireDns 'n2').Count -gt 0)

    $g = 'Recommended plan, whole computer, switch: Tor cannot answer yet'
    Row $g 'Tor program, new name' 'Tor gets the name, own login, nothing on the wire' (Way 'fa1') (ToTor 'fa1' 'app1')
    Row $g 'direct program, new name' 'direct at once, Tor is not asked' (Way 'fa2') ((IsNet $R.fa2) -and $R.fa2.ms -lt $quick -and @(TorSaw 'fa2').Count -eq 0)
    Row $g 'bridge program, front name that is in EngineNames, through the Windows DNS service' "real address from the network's DNS, Tor is not asked" (Way 'fa3') ((IsNet $R.fa3) -and (Real $R.fa3) -and @(TorSaw 'fa3').Count -eq 0 -and @(WireDns 'fa3').Count -gt 0)
    Row $g 'bridge program, UDP from port 1024 on (STUN 19302)' 'answer' (Txt $R.fa4) ([bool]$R.fa4.answer)
    Row $g 'bridge program, UDP below port 1024 (NTP)' 'refused at once' (Txt $R.fa5) (-not $R.fa5.answer -and $R.fa5.ms -lt $quick)
    Row $g 'the check of OnionHop itself: a program that otherwise goes direct asks for the check name' 'Tor, login check' (Way 'fa6') (ToTor 'fa6' 'check')
    Row $g 'Tor program, site in the direct country' 'fact: the rule does not hold before Tor can answer' (Way 'fa7') 'info'
    Row $g 'the switch with a wrong secret / the right one' '401 / 204' "$($R.fsw) / $($R.fsr)" ("$($R.fsw)" -like '401*' -and "$($R.fsr)" -like '204*')

    $g = 'Recommended plan, whole computer, switch: ready'
    Row $g 'Tor program, site not in a list' 'Tor gets the name, own login, nothing on the wire' (Way 'fb1') (ToTor 'fb1' 'app1')
    foreach ($x in @(@('fb26', 'the same program started through its short 8.3 path', 'app1'), @('fb27', 'program named by its folder', 'app2'), @('fb28', 'program named by its file name, pattern of 3.13', 'app3'), @('fb29', 'program without a rule', ''))) { Row $g $x[1] "Tor, login $(if ($x[2]) { $x[2] } else { 'none' })" (Way $x[0]) (ToTor $x[0] $x[2]) }
    Row $g 'country direct, Tor program' "direct to the country's address, nothing else asked than Tor" (Way 'fb2') ((IsNet $R.fb2) -and @(TorConnects 'fb2').Count -eq 0 -and (NoLeak 'fb2'))
    Row $g 'country direct, direct program' 'direct' (Way 'fb3') (IsNet $R.fb3)
    Row $g 'country direct, bare address' 'direct' (Txt $R.fb13) (IsNet $R.fb13)
    Row $g 'direct program, new name that no rule by name covers' 'direct; Tor is asked for the address first' (Way 'fb4') ((IsNet $R.fb4) -and $R.fb4.ms -lt $quick -and @(TorConnects 'fb4').Count -eq 0 -and @(TorSaw 'fb4').Count -gt 0)
    Row $g 'range direct, by name' 'direct' (Way 'fb5') (IsNet $R.fb5)
    Row $g 'range blocked, by name' 'refused' (Way 'fb6') (Refused 'fb6')
    Row $g 'category blocked, Tor program' 'refused, nobody is asked' (Way 'fb7') ((Refused 'fb7') -and @(TorSaw 'fb7').Count -eq 0)
    Row $g 'category blocked, direct program' 'refused, nobody is asked' (Way 'fb8') ((Refused 'fb8') -and @(TorSaw 'fb8').Count -eq 0)
    Row $g 'site in both lists' 'blocked' (Way 'fb9') (Refused 'fb9')
    Row $g 'site direct by name, Tor program' "direct, asked at the network's DNS server only" (Way 'fb10') ((IsNet $R.fb10) -and @(TorSaw 'fb10').Count -eq 0)
    Row $g 'bare address, blocked name only in the request' 'refused' (Way 'fb11') (Refused 'fb11')
    Row $g 'bare address of a Tor program' 'Tor' (Txt $R.fb12) (IsTor $R.fb12 'app1')
    Row $g '.onion, own question' 'Tor gets the name, own login' (Way 'fb17') (ToTor 'fb17' 'app1')
    Row $g '.onion, TXT question' 'empty answer, nobody is asked' (Way 'fb18') ($R.fb18.rcode -eq 0 -and @($R.fb18.ans).Count -eq 0 -and @(TorSaw 'fb18').Count -eq 0 -and (NoLeak 'fb18'))
    Row $g 'TXT question' 'answered through Tor, login of its own for names' (Way 'fb19') (@($R.fb19.ans).Count -gt 0 -and (NoLeak 'fb19') -and @($TorLog | Where-Object { $_.port -eq 53 -and $_.login -ne 'names' }).Count -eq 0)
    Row $g 'TXT question for a name that does not exist' 'known at once, nothing on the wire' (Way 'fb20') ($R.fb20.ms -lt $quick -and @($R.fb20.ans).Count -eq 0 -and (NoLeak 'fb20'))
    Row $g 'IPv6 address of a name / HTTPS question' 'both empty' "$(Txt $R.fb21) / $(Txt $R.fb22)" ($R.fb21.rcode -eq 0 -and @($R.fb21.ans).Count -eq 0 -and $R.fb22.rcode -eq 0 -and @($R.fb22.ans).Count -eq 0)
    Row $g 'lifetime of a made-up address' '5 s' (Txt $R.fb33) ((Fake4 $R.fb33) -and "$(@($R.fb33.ttl)[0])" -eq '5')
    foreach ($x in @(@('fb23', 'blocked program, name'), @('fb24', 'blocked program, bare address'), @('fb25', 'blocked program started through its short 8.3 path'))) { Row $g $x[1] 'refused' (Way $x[0]) (Refused $x[0]) }
    Row $g 'UDP: Tor program / program without a rule' 'refused at once' "$(Txt $R.fb14) / $(Txt $R.fb15)" (-not $R.fb14.answer -and $R.fb14.ms -lt $quick -and -not $R.fb15.answer -and $R.fb15.ms -lt $quick)
    Row $g 'UDP: direct program' 'answer' (Txt $R.fb16) ([bool]$R.fb16.answer)
    $old = @($Capture.events | Where-Object { ($_.dst -eq '198.18.200.1' -or $_.dst -eq 'fd6f:6e69:6f6e:5::1') -and $_.src -notlike '172.19.*' -and $_.src -notlike 'fdfe:*' }).Count
    Row $g 'made-up addresses of an earlier start, IPv4 / IPv6' 'refused, nothing on the wire' "$(Txt $R.fb30) / $(Txt $R.fb31); packets on the wire: $old" ($R.fb30.err -like '*Refused*' -and $R.fb31.err -like '*Refused*' -and $old -eq 0)
    Row $g 'bridge program, front name in EngineNames' "real address from the network's DNS, Tor is not asked" (Way 'fb32') ((IsNet $R.fb32) -and (Real $R.fb32) -and @(TorSaw 'fb32').Count -eq 0)
    $all = @($R.fr.series); $slow = @($all | Where-Object { [int](($_ -split ':')[1] -replace 'ms', '') -gt 4500 }).Count
    $flood = @(Get-ChildItem "$Out\logs\*-final-whole.log" -ErrorAction SilentlyContinue | Select-String 'dropped due to flooding').Count
    Row $g '70 connections in a row to a blocked category' 'every one refused' "$($all.Count) tries, $(@($all | Where-Object { $_ -notlike '*:no' }).Count) got through, sing-box threw away $flood, $slow waited longer than 4.5 s" ($all.Count -eq 70 -and $slow -eq 0 -and $flood -eq 0 -and @($all | Where-Object { $_ -notlike '*:no' }).Count -eq 0)

    $g = 'Recommended plan, Tor stops answering'
    Row $g 'counter test: direct program, new name, Tor hangs, switch still on ready' 'waits 3 s, then direct' (Way 'fc1') ((IsNet $R.fc1) -and $R.fc1.ms -gt 2500 -and $R.fc1.ms -lt 5000)
    Row $g 'bridge program, front name in EngineNames, the same moment' 'at once' (Way 'fc2') ((IsNet $R.fc2) -and $R.fc2.ms -lt $quick)
    Row $g 'counter test: bridge program, front name that is not in EngineNames' 'waits 3 s' (Way 'fc3') ((IsNet $R.fc3) -and $R.fc3.ms -gt 2500)
    Row $g 'direct program after the switch was put back' 'at once' "switch: $($R.fsh); $(Way 'fc4')" ((IsNet $R.fc4) -and $R.fc4.ms -lt $quick)
    Row $g 'direct program, Tor gone, switch still on ready' 'fact' (Way 'fd1') 'info'
    Row $g 'direct program, Tor gone, switch put back' 'at once' (Way 'fd2') ((IsNet $R.fd2) -and $R.fd2.ms -lt $quick)

    $g = 'Recommended plan, names at home (127.0.0.1 stands for the router, search domain "lan" on the tunnel adapter, UDP 5353, 5355 and 137 closed)'
    function AtHome([string]$id) { return ((((Txt $R[$id]) -replace [regex]::Escape($RealIp), '<address of the printer>') + '; asked at home: ' + (HomeText $id) + '; Tor: ' + (TorText $id) + (Leak $id))) }
    foreach ($x in @(@('fe1', 'name.lan'), @('fe2', 'name without a dot'))) { Row $g $x[1] 'its address' (AtHome $x[0]) ((@($R[$x[0]].res) -contains $RealIp) -and @(TorSaw $x[0]).Count -eq 0 -and (NoLeak $x[0])) }
    Row $g 'name.sub.lan' 'not found, nobody is asked' (AtHome 'fe3') ($R.fe3.err -and @(HomeSaw 'fe3').Count -eq 0 -and @(TorSaw 'fe3').Count -eq 0 -and (NoLeak 'fe3'))
    Row $g 'name without a dot that does not exist' 'only the router is asked' (AtHome 'fe4') ($R.fe4.err -and @(TorSaw 'fe4').Count -eq 0 -and (NoLeak 'fe4'))
    Row $g 'printer service below a home name (SRV)' 'the router is asked' (AtHome 'fe5') (@(HomeSaw 'fe5').Count -gt 0 -and @(TorSaw 'fe5').Count -eq 0)
    Row $g 'TXT question for an ordinary name' 'the router is not asked' (AtHome 'fe6') (@(HomeSaw 'fe6').Count -eq 0 -and @($R.fe6.ans).Count -gt 0)
    Row $g 'TXT question for an ordinary name that does not exist' 'the router does not see the name with the search domain behind it' (AtHome 'fe7') (@(HomeSaw 'fe7').Count -eq 0 -and @($R.fe7.ans).Count -eq 0)
    Row $g 'printer.local that answers by multicast' 'its address' (AtHome 'fe8') (@($R.fe8.res) -contains $RealIp)
    $K['fe9'] = '5.77.1.10.in-addr.arpa'
    Row $g 'PTR question for a home address' 'the router is asked' (AtHome 'fe9') (@(HomeSaw 'fe9').Count -gt 0 -and @(TorSaw 'fe9').Count -eq 0)
    Row $g 'Tor program, ordinary name' 'Tor, the router is not asked' (AtHome 'fe10') ((IsTor $R.fe10 'app1') -and @(HomeSaw 'fe10').Count -eq 0)

    $g = 'Recommended plan, country both blocked and direct, switch: ready'
    Row $g 'Tor program, site in that country' 'refused' (Way 'fg1') (Refused 'fg1')
    Row $g 'direct program, site in that country' 'refused: rules for sites come before the ones for programs' (Way 'fg2') (Refused 'fg2')
    Row $g 'direct program, other site' 'direct' (Way 'fg3') (IsNet $R.fg3)
    Row $g 'direct program, bare address in that country' 'refused' (Txt $R.fg4) ([bool]$R.fg4.err)

    $g = 'Recommended plan, only some programs'
    Row $g 'other program, new name, Tor cannot answer yet' 'direct at once' (Way 'fh0') ((IsNet $R.fh0) -and $R.fh0.ms -lt $quick)
    Row $g 'chosen program, site not in a list' 'Tor gets the name, own login' (Way 'fh1') (ToTor 'fh1' 'app1')
    Row $g 'chosen program, country direct' 'direct' (Way 'fh2') (IsNet $R.fh2)
    Row $g 'other program, new name' 'direct; Tor is asked for the address first' (Way 'fh3') ((IsNet $R.fh3) -and @(TorSaw 'fh3').Count -gt 0)
    Row $g 'other program, country direct' 'direct' (Way 'fh4') (IsNet $R.fh4)
    Row $g 'other program, category blocked' 'refused' (Way 'fh5') (Refused 'fh5')
    Row $g 'other program, .onion, own question' 'Tor gets the name' (Way 'fh6') (ToTor 'fh6' '')
    Row $g 'chosen program, UDP' 'refused at once' (Txt $R.fh7) (-not $R.fh7.answer -and $R.fh7.ms -lt $quick)
    Row $g 'other program, UDP' 'answer' (Txt $R.fh8) ([bool]$R.fh8.answer)
    $out40 = @($Capture.events | Where-Object { $_.dst -eq '9.9.9.9' -and $_.proto -eq 'udp' -and $_.dport -eq 4481 -and $_.src -notlike '172.19.*' }).Count
    Row $g '40 UDP packets of a chosen program that closes its socket right after each one' 'nothing leaves' "$out40 of $($R.fh9.sent) left the computer" ($out40 -eq 0 -and $R.fh9.sent -eq 40)
    Row $g 'blocked program' 'refused' (Way 'fh10') (Refused 'fh10')
    Row $g 'other program, TXT question' 'through Tor' (Way 'fh11') (@(TorSaw 'fh11').Count -gt 0 -and (NoLeak 'fh11'))

    $echo = @($Capture.events | Where-Object { $_.proto -eq 'icmp' -and $_.src -eq $RealIp -and $_.dst -eq '1.0.0.1' }).Count
    $answer = { param($x) (($x -split '(?=Reply|Request|Ping request|PING)') | Where-Object { $_ -match '^(Reply|Request|Ping request)|transmit|General' } | Select-Object -First 1) }
    Row $g 'ping of a number by a program without a rule' 'fact' "$echo echo packets on the wire; $(& $answer $R.fp0)" 'info'
    Row $g 'ping of a name' 'fact' "$(& $answer $R.fp1)$(Leak 'fp1')" 'info'

    $g = 'Recommended plan with the real Tor: tunnel first, Germany direct, a category blocked'
    Row $g 'Tor without a bridge' '100 %' "100 % after $($Real.final) s; switch: $($R.fsz)" ($null -ne $Real.final)
    Row $g 'Tor with Snowflake at the same time' '100 %' "bridge lines: $($Real.snowLines), last $($Real.lastsnow) %, 100 % after $($Real.snow) s, UDP connections sent out directly: $($Real.udpDirect), IsTor through it: $(if ("$($Real.viaSnow)" -match '"IsTor":\s*(\w+)') { $Matches[1] })" ($null -ne $Real.snow)
    foreach ($x in @(@('zs5', 'while Tor starts and the switch goes to ready', $true), @('zs6', 'afterwards, switch on ready', $false), @('zs7', 'Tor was ended, switch still on ready', $false), @('zs8', 'Tor was ended, switch put back', $true))) {
        $ms = @($R[$x[0]].series | ForEach-Object { $p = $_ -split ':'; if ($p[2] -eq 'NET') { [int]($p[1] -replace 'ms', '') } else { -1 } })
        $slow = @($ms | Where-Object { $_ -lt 0 -or $_ -gt 3000 }).Count
        Row $g "direct program opens a new site every second, $($x[1])" $(if ($x[2]) { 'none waits' } else { 'fact' }) "$($ms.Count) sites, $slow failed or took longer than 3 s: $($ms -join ' ') ms (-1 = failed)" $(if ($x[2]) { $slow -eq 0 -and $ms.Count -gt 0 } else { 'info' })
    }
    Row $g 'Tor program, a German site' 'direct to its address' "$(Txt $R.zr1); direct connections to its address: $($Real.heiseFinal)" ($R.zr1.status -and $Real.heiseFinal -gt 0 -and "$($R.zr1.res)" -notmatch '198\.1[89]\.')
    Row $g 'Tor program, a site that is not in Germany' 'Tor, made-up address' ("$(Txt $R.zr2); connections to it with the program's login: $($Real.zr2tor)") ($R.zr2.status -and "$($R.zr2.res)" -match '198\.1[89]\.' -and $Real.zr2tor -gt 0)
    Row $g 'Tor program, a real .onion site, own question' 'answer' (Txt $R.zr3) ([bool]$R.zr3.status)
    Row $g 'the check of OnionHop itself' 'answer through Tor with the login of the check' "$(Txt $R.zr4); connections with that login: $($Real.checkFinal)" ($R.zr4.status -and $Real.checkFinal -gt 0)
    Row $g 'program without a rule' 'answer through Tor' "$(Txt $R.zr5); connections to it without a login: $($Real.zr5tor)" ($R.zr5.status -and $Real.zr5tor -gt 0)
    Row $g 'where a page comes out (Cloudflare says T1): Tor program' 'Tor' "$($Real.wayTor)" ($Real.wayTor -like 'Tor*')
    Row $g 'the same, program without a rule' 'Tor' "$($Real.wayOther)" ($Real.wayOther -like 'Tor*')
    Row $g 'the same, direct program' 'not Tor' "$($Real.wayDirect)" ($Real.wayDirect -like 'not Tor*')
    Row $g 'steps of the Tor with Snowflake (clock, percent, step)' 'fact' "$(@($Real.snowSteps) -join ', ')" 'info'
    Row $g 'time to the first byte of a new name' 'fact' "$($Real.timesFinal) ms" 'info'
}

function Report-FinalMore {
    function Real($r) { return ($r -and @($r.ans).Count -gt 0 -and -not (Fake4 $r)) }
    function TorConnects([string]$id) { return @(TorSaw $id | Where-Object { $_.kind -eq 'connect' }) }
    function Way([string]$id) { return ((Txt $R[$id]) + '; Tor: ' + (TorText $id) + (Leak $id)) }
    function ToTor([string]$id, [string]$login) { return ((IsTor $R[$id]) -and "$($R[$id].login)" -eq $login -and (NoLeak $id) -and @(TorConnects $id | Where-Object { $_.atyp -eq 'name' }).Count -gt 0) }
    function Refused([string]$id) { return ($R[$id].err -and @(TorConnects $id).Count -eq 0 -and (NoLeak $id)) }
    function Left([int]$port) { return @($Capture.events | Where-Object { $_.dst -eq '9.9.9.9' -and $_.proto -eq 'udp' -and $_.dport -eq $port }).Count }
    $quick = 1500
    $g = 'Counter test of the capture, without a tunnel'
    Row $g 'question through the Windows DNS service' 'seen in the capture' (WireText 'n1') (@(WireDns 'n1').Count -gt 0)
    Row $g 'own UDP question to the network DNS server' 'seen in the capture' (WireText 'n2') (@(WireDns 'n2').Count -gt 0)

    $g = 'Shared plan, whole computer: place of the DNS rule'
    Row $g 'bridge program, TCP to port 53 of a server outside' 'goes out untouched, real answer' (Way 'ga1') ((Real $R.ga1) -and @(Wire 'ga1').Count -gt 0)
    Row $g 'bridge program, UDP question to 8.8.8.8' 'caught' (Way 'ga2') ((Fake4 $R.ga2) -and (NoLeak 'ga2'))
    Row $g 'Tor program, TCP question to 8.8.8.8' 'caught' (Way 'ga5') ((Fake4 $R.ga5) -and (NoLeak 'ga5'))
    Row $g "question to the tunnel's own DNS server" 'answer' (Way 'ga3') ((Fake4 $R.ga3) -and (NoLeak 'ga3'))
    Row $g "address beside the tunnel's own one" 'refused' (Txt $R.ga4) ($R.ga4.err -like '*Refused*')
    Row $g 'blocked range, bare address, port 80 / port 81' 'nobody is reached' "$(Txt $R.ga6) / $(Txt $R.ga7)" ($R.ga6.err -and $R.ga7.err)
    Row $g 'counter test, DNS rule for all servers at the front: bridge program, TCP to port 53' 'caught by the tunnel' (Way 'gd1') ((Fake4 $R.gd1) -and (NoLeak 'gd1'))
    $late = @($Tunnels | Where-Object { $_.config -eq 'final-late' })[0]
    Row $g 'no rule for the own DNS server, its range refused by the rule for old addresses' 'answer all the same: the tunnel takes these questions before the rules' "names ready after $($late.readyMs) ms (-1 = never); own question: $(Txt $R.gd2); site: $(Txt $R.gd3)" ($late.started -and $late.readyMs -ge 0 -and (Fake4 $R.gd2) -and (IsTor $R.gd3))

    $g = 'Shared plan, whole computer, port for .onion in the same configuration'
    function Named([string]$id) { return @(TorSaw $id | Where-Object { $_.atyp -eq 'name' -and $_.host -like '*.onion' }) }
    Row $g 'proxy file (PAC) for .onion only, .NET program started afterwards' 'Tor gets the name' ("$($R.ow1); Tor: $(TorText 'ow1')" + (Leak 'ow1')) (@(Named 'ow1').Count -gt 0 -and (NoLeak 'ow1'))
    Row $g '.NET program that used the web before, only the registry value is written' 'fact' ("before: $($R.ow0); now: $($R.ow4); Tor: $(TorText 'ow4')" + (Leak 'ow4')) 'info'
    Row $g 'the same, after Windows was told about the change (InternetSetOption)' 'fact' ("told: $($R.pactoldok); $($R.ow5); Tor: $(TorText 'ow5')" + (Leak 'ow5')) 'info'
    foreach ($b in 'chrome', 'edge', 'firefox') {
        $first = @(Named "y$b" | Sort-Object t)[0]
        $when = if ($first) { "first .onion at Tor $([Math]::Round($first.t - $R.pacset, 1)) s after the registry value, $([Math]::Round($first.t - $R.pactold, 1)) s after Windows was told" } else { 'no .onion at Tor' }
        $used = @(TorSaw "y$b" | Where-Object { $_.host -like '*.names.example' }).Count -gt 0
        Row $g "$b that is open already and used the web before the proxy file was set" 'Tor gets the name' ("installed: $($R["y$b"]); used the tunnel before: $used; $when" + (Leak "y$b")) $(if ($R["y$b"] -and $used) { $first -and $first.t -gt $R.pacset -and (NoLeak "y$b") } else { 'info' })
    }
    Row $g 'ordinary name while the proxy file is set' 'as always: through the tunnel' ("$($R.ow2); Tor: $(TorText 'ow2')" + (Leak 'ow2')) (@(TorConnects 'ow2').Count -gt 0 -and (NoLeak 'ow2'))
    foreach ($b in 'chrome', 'edge', 'firefox') { Row $g "proxy file (PAC) for .onion only, $b" 'Tor gets the name' ("installed: $($R["x$b"]); Tor: $(TorText "x$b")" + (Leak "x$b")) $(if ($R["x$b"]) { @(TorSaw "x$b" | Where-Object { $_.atyp -eq 'name' }).Count -gt 0 -and (NoLeak "x$b") } else { 'info' }) }

    $g = 'Shared plan without a country rule'
    Row $g 'Tor program' 'Tor gets the name, own login' (Way 'gb1') (ToTor 'gb1' 'app1')
    Row $g 'the same, started through its short 8.3 path' 'the same' (Way 'gb17') (ToTor 'gb17' 'app1')
    Row $g 'Tor program, made-up IPv6 address' 'the same' (Way 'gb2') (ToTor 'gb2' 'app1')
    Row $g 'program without a rule' 'Tor, no login' (Way 'gb3') (ToTor 'gb3' '')
    Row $g 'direct program' 'direct, Tor is not asked' (Way 'gb4') ((IsNet $R.gb4) -and @(TorSaw 'gb4').Count -eq 0)
    Row $g 'blocked program' 'refused' (Way 'gb5') (Refused 'gb5')
    Row $g 'category blocked, direct program' 'refused' (Way 'gb6') (Refused 'gb6')
    Row $g 'site direct by name, Tor program' 'direct' (Way 'gb15') ((IsNet $R.gb15) -and @(TorSaw 'gb15').Count -eq 0)
    Row $g '.onion, own question' 'Tor gets the name, own login' (Way 'gb7') (ToTor 'gb7' 'app1')
    Row $g '.onion through the proxy port, curl' 'Tor gets the name' ("$($R.ow3); Tor: $(TorText 'ow3')") (@(TorSaw 'ow3' | Where-Object { $_.atyp -eq 'name' }).Count -gt 0)
    Row $g 'UDP: Tor program / direct program' 'refused at once / answer' "$(Txt $R.gb8) / $(Txt $R.gb9)" (-not $R.gb8.answer -and $R.gb8.ms -lt $quick -and $R.gb9.answer)
    Row $g 'bridge program, front name in EngineNames' 'direct, real address' (Way 'gb10') ((IsNet $R.gb10) -and "$($R.gb10.res)" -notmatch '198\.1[89]\.|fd6f:' -and @(TorSaw 'gb10').Count -eq 0)
    Row $g 'bridge program, name that is not in EngineNames' 'direct, made-up address in between' (Way 'gb11') ((IsNet $R.gb11) -and "$($R.gb11.res)" -match '198\.1[89]\.' -and @(TorSaw 'gb11').Count -eq 0)
    Row $g 'TXT question / TXT question for a name that does not exist' 'through Tor / known at once' "$(Way 'gb12') / $(Way 'gb13')" (@($R.gb12.ans).Count -gt 0 -and (NoLeak 'gb12') -and $R.gb13.ms -lt $quick -and @($R.gb13.ans).Count -eq 0 -and (NoLeak 'gb13'))
    Row $g 'HTTPS question' 'empty, nobody is asked' (Way 'gb16') ($R.gb16 -and @($R.gb16.ans).Count -eq 0 -and @(TorSaw 'gb16').Count -eq 0 -and (NoLeak 'gb16'))
    Row $g 'the check of OnionHop itself, asked by a program that goes direct' 'Tor, login check' (Way 'gb14') ((IsTor $R.gb14 'check') -and (NoLeak 'gb14'))

    $g = 'Shared plan, attached network and the network DNS server in route_address too, beside the quarters'
    Row $g 'blocked program, address in the attached network' 'refused' (Txt $R.gr1) ($R.gr1.err -like '*Refused*')
    Row $g 'direct program, site by name' 'direct' (Way 'gr3') ((IsNet $R.gr3) -and @(TorSaw 'gr3').Count -eq 0)
    Row $g 'Tor program, site by name' 'Tor gets the name, own login' (Way 'gr6') (ToTor 'gr6' 'app1')
    Row $g 'own question of a direct program to the network DNS server' 'caught' (Way 'gr4') ((Fake4 $R.gr4) -and (NoLeak 'gr4'))
    Row $g 'own question of a Tor program to the network DNS server' 'caught' (Way 'gr5') ((Fake4 $R.gr5) -and (NoLeak 'gr5'))

    $g = 'One packet per socket, 40 sockets: how many leave the computer'
    Row $g 'whole computer, Tor program' '0' "$(Left 4483) of $($R.gf2.sent)" ((Left 4483) -eq 0 -and $R.gf2.sent -eq 40)
    Row $g 'whole computer, direct program' 'fact' "$(Left 4482) of $($R.gf1.sent)" 'info'
    Row $g 'only some programs, chosen program' '0' "$(Left 4484) of $($R.gf3.sent)" ((Left 4484) -eq 0 -and $R.gf3.sent -eq 40)
    Row $g 'only some programs, blocked program' '0' "$(Left 4485) of $($R.gf4.sent)" ((Left 4485) -eq 0 -and $R.gf4.sent -eq 40)
    Row $g 'only some programs, program without a rule' 'fact' "$(Left 4486) of $($R.gf5.sent)" 'info'
    Row $g 'only some programs, direct program' 'fact' "$(Left 4487) of $($R.gf6.sent)" 'info'
    Row $g 'counter test, only some programs, no rule for programs that cannot be named: chosen program' 'they leave' "$(Left 4488) of $($R.gf7.sent)" ((Left 4488) -gt 0)
    Row $g 'the same, program without a rule' 'fact' "$(Left 4489) of $($R.gf8.sent)" 'info'
    Row $g 'only some programs: the check of OnionHop itself, asked by a program without a rule' 'Tor, login check' (Way 'gc1') (IsTor $R.gc1 'check')
}

function Report-Gateway {
    $g = 'Does Windows leave the tunnel when connections fail (dead gateway detection)'
    $why = @{ none = 'nothing happened before'; blocked = '40 connections of a blocked program refused'; five = '5 connections of a blocked program refused'; few = '12 connections of a blocked program refused, 10 a second'; slowly = '15 connections of a blocked program refused, one every 1.5 s'
        long = '120 connections of a blocked program refused, then Tor gone and 40 of a Tor program refused'
        gone = 'Tor gone, 40 connections of a Tor program refused'; hang = 'Tor does not answer, 40 connections of a Tor program wait'; blocked6 = '40 IPv6 connections of a blocked program refused, a second IPv6 way exists' }
    $cure = @{ '' = ''; off = ', dead gateway detection off'; late = ', detection switched off only afterwards'; six = ''; sixoff = ', dead gateway detection off' }
    $plan = @{ 'whole' = 'default route in two halves (the plan)'; 'whole-mixed' = 'two halves, stack mixed'; 'whole-one' = 'one default route (as sing-box sets it)'; 'final-plain' = 'shared plan, default route in quarters'; 'whole-one-mixed' = 'one default route, stack mixed'; 'whole-one-accept' = 'one default route, stack mixed, refused only after the connection was taken'
        'old-mixed' = 'as OnionHop 3.13: one default route, stack mixed, outbound "block" instead of reject'; 'old-gvisor' = 'the same with stack gvisor' }
    foreach ($v in $Gateway) {
        $n = $v[0]
        $all = @($R["gs$n"].series | Where-Object { $_ }); $slow = @($all | Where-Object { [int](($_ -split ':')[1] -replace 'ms', '') -gt 3500 }).Count
        $w = @($Capture.events | Where-Object { (Between $_ $v[4] $v[5]) -and $_.src -notlike '172.19.*' -and $_.src -notlike 'fdfe:*' })
        $fake = @($w | Where-Object { $_.dst -like '198.1[89].*' -or $_.dst -like 'fdfe:dcba:98*' -or $_.dst -like 'fd6f:*' }).Count
        $bare = @($w | Where-Object { $_.dst -eq $RangeIp }).Count
        $udp = @($w | Where-Object { $_.dst -eq '9.9.9.9' -and $_.proto -eq 'udp' }).Count
        $six = @($w | Where-Object { $_.dst -like '2606:*' }).Count
        $polls = @(foreach ($p in $v[6]) { "$($p[1]) s: $(if ($R[$p[0]].way) { $R[$p[0]].way } else { $R[$p[0]].err })" })
        $seen = "Tor program, bare IPv4 address: $(if ($R["ga$n"].way) { "way $($R["ga$n"].way)" } else { $R["ga$n"].err }); by name over IPv4: $(if ($R["gb$n"].way) { $R["gb$n"].way } else { $R["gb$n"].err }); over IPv6: $(if ($R["ge$n"].way) { $R["ge$n"].way } else { $R["ge$n"].err }); direct program over IPv4: $(if ($R["gd$n"].way) { $R["gd$n"].way } else { $R["gd$n"].err }); Windows takes for the target: $($R["gr$n"]); past the tunnel: $fake packets to fake addresses, $bare to the bare IPv4 address, $udp UDP of a Tor program, $six IPv6; series: $($all.Count) tries, $slow over 3.5 s"
        if ($polls.Count) { $seen += '; later (seconds after the start of the series): ' + ($polls -join ', ') }
        $ok = (IsTor $R["ga$n"]) -and (IsTor $R["gb$n"]) -and (IsTor $R["ge$n"]) -and (IsNet $R["gd$n"]) -and ($fake + $bare + $udp + $six) -eq 0 -and $R["gr$n"] -eq 'tunnel'
        $case = "$($plan[$v[1]]): $($why[$v[2]])$($cure[$v[3]])"
        if ($v[7] -eq 'stay') { Row $g $case 'everything stays in the tunnel' $seen ([bool]$ok) }
        elseif ($v[7] -eq 'leave') { Row $g "counter test, $case" 'Windows leaves the tunnel' $seen ($R["gr$n"] -eq 'NOT the tunnel') }
        else { Row $g $case 'fact' "$(if ($ok) { 'stays in the tunnel. ' } else { 'LEAVES the tunnel. ' })$seen" 'info' }
    }
}

function Write-Report {
    switch ($Part) {
        'a' { Report-Whole; Report-Sites }
        'b' { Report-Changes }
        'c' { Report-Real }
        'd' { Report-Questions }
        'e' { Report-Gateway }
        'f' { Report-Final }
        'g' { Report-FinalMore }
    }
    $left = @(Get-NetAdapter -ErrorAction SilentlyContinue | Where-Object { $_.Name -like 'OnionHopLab*' }).Count
    $fw = @(Get-NetFirewallRule -ErrorAction SilentlyContinue | Where-Object { $_.DisplayName -like 'sing-tun*' }).Count
    Row 'Left over at the end' 'adapters, firewall rules' 'no adapter' "$left adapters, $fw firewall rules 'sing-tun (path)'" ($left -eq 0)

    $l = New-Object System.Collections.ArrayList
    $no = @($Rows | Where-Object { $_.passed -eq 'NO' })
    [void]$l.Add("# E1 on Windows, part $Part"); [void]$l.Add('')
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
