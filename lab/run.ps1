# E2 on Windows: block first, then the tunnel program, then Tor as a normal user, on all four ways.
. "$PSScriptRoot\common.ps1"
$ways = 'direct', 'obfs4', 'webtunnel', 'snowflake'

# ---------------------------------------------------------------- set up
$jobs = @()
foreach ($part in 'block', 'marker') {
    $jobs += Start-Job { param($s, $l, $p) dotnet publish "$s\$p" -c Release -o "$l\$p" 2>&1 | Out-String } -ArgumentList $Source, $Lab, $part
}
New-LabUser
Get-Programs
$jobs | Wait-Job -Timeout 180 | Out-Null
$jobs | Receive-Job 2>&1 | Out-String | Write-Host
if (-not (Test-Path $Block)) { Say 'the block program was not built'; 'not built' | Set-Content "$Out\result.md"; exit 0 }
foreach ($way in $ways) { Copy-Item "$Lab\marker\marker.exe" "$Lab\marker\page-$way.exe"; Write-Torrc $way }
Write-Names
$rules = 'one'   # run 14: E1's plan for both systems behind the block. Runs 10 to 13: 'tcp,udp'
New-Item -ItemType Directory -Force "$Lab\holder" | Out-Null; Copy-Item "$Lab\marker\marker.*" "$Lab\holder\"   # stands for the bridge program
$machine = Get-Machine
Add-TestIPv6 $machine
$runner = @(Find-RunnerPrograms)
$allow = ($runner | ForEach-Object { "--lab-program $(Quote $_)" }) -join ' '
$let = "--program $Core\sing-box.exe --spare-routes $allow"
Say "let through only for the experiment: $(($runner | ForEach-Object { Split-Path $_ -Leaf }) -join ', ')"

Save-Filters 'before-1'; Start-Sleep 3; Save-Filters 'before-2'
$noise = (Run python.exe "`"$Source\filters.py`" $Lab\logs\filters-before-1.xml $Lab\logs\filters-before-2.xml" 60).Text
Say "two lists of filters without doing anything: $noise"
$rulesBefore = Get-FirewallRules
$networkBefore = Get-NetworkState

# Whatever happens to this script: these processes remove the block after 10 minutes.
$dogs = Start-Watchdogs 600

$owners = Start-Process "$Lab\marker\marker.exe" "owners --log $Lab\logs\owners.log --seconds 900" -WindowStyle Hidden -PassThru
$hold = Start-AsUser "$Lab\marker\marker.exe" "hold --log $Lab\logs\hold.log --seconds 900"
$marker = Start-AsUser "$Lab\marker\marker.exe" "send --log $Lab\logs\marker.log --seconds 900 --own4 $($machine.Own) --own6 2001:db8:1::5 --dns $($machine.Dns) --router $($machine.Router)"
Say "the other program runs as: $((Get-CimInstance Win32_Process -Filter "Name='marker.exe'" | Invoke-CimMethod -MethodName GetOwner | ForEach-Object User) -join ', ')"
Start-Capture
Start-Sleep 3

# ---------------------------------------------------------------- 1. before the block
Phase 'before'
Start-Sleep 8

# ---------------------------------------------------------------- 2. the block, no tunnel yet
# For these seconds even the helpers of Azure stay closed: only the four programs that GitHub's job hangs on are let through.
$few = ($runner | Where-Object { (Split-Path $_ -Leaf) -match '^(Runner\.|hosted-compute-agent|provjobd)' } | ForEach-Object { "--lab-program $(Quote $_)" }) -join ' '
New-Item -ItemType Directory -Force "$Lab\allowed", "$Lab\other" | Out-Null
foreach ($folder in 'allowed', 'other') { Copy-Item "$Lab\marker\marker.*" "$Lab\$folder\"; Rename-Item "$Lab\$folder\marker.exe" 'permit-test.exe' }
Set-Block 'block without tunnel' "on --program $Core\sing-box.exe --spare-routes --lab-program $($Lab.ToUpper())\Allowed\PERMIT-TEST.EXE $few"
$readBack = Block 'status'
Case 'Block is on and read back' 'state=On, all filters found' ($readBack.Text -split "`r?`n")[0] ($readBack.Code -eq 0)
$to = "reach --to $($machine.Dns) --port 80"   # Azure's own server, it has a route of its own next to the spare routes
$inside = (Run "$Lab\allowed\permit-test.exe" $to 10).Text.Trim(); $outside = (Run "$Lab\other\permit-test.exe" $to 10).Text.Trim()
Case 'Permit goes by full path' 'the named program gets out, the same file in another folder does not' "named: $inside; other folder: $outside" ($inside -eq 'connected' -and $outside -match 'AccessDenied')
Start-Sleep 9

# ---------------------------------------------------------------- 3. tunnel program, then the adapter is let through
Phase 'tunnel program starts'
$up = Start-Tunnel 'off' 'gvisor' 1 'split' 'OnionHop' $rules
Start-Sleep 1
Phase '(changing) tunnel adapter let through'
$holder = Start-Process $Block "on $let --adapter OnionHop --stay" -WindowStyle Hidden -PassThru -RedirectStandardOutput "$Lab\logs\holder.log"
for ($i = 0; $i -lt 50 -and -not (Select-String "$Lab\logs\holder.log" -Pattern '^staying' -Quiet -ErrorAction SilentlyContinue); $i++) { Start-Sleep -Milliseconds 200 }
Say "holder: $((Get-Content "$Lab\logs\holder.log") -join ' | ')"
$luidFirst = Get-Luid 'OnionHop'
$readBack = Block 'status'
Case 'Block with the tunnel adapter read back' 'state=On' ($readBack.Text -split "`r?`n")[0] ($readBack.Code -eq 0)
# The same program that may do it as an administrator, started by the normal user.
$routes = @(Get-NetRoute -InterfaceIndex 1 | Where-Object DestinationPrefix -like '*/1').Count
[void](Start-AsUser "$env:SystemRoot\System32\cmd.exe" "/c set ONIONHOP_DISPOSABLE_MACHINE=1&& ($Block damage & $Block off & route.exe delete 0.0.0.0 mask 128.0.0.0) > $Lab\logs\user.txt 2>&1")
Start-Sleep 5
$tried = @(Get-Content "$Lab\logs\user.txt" -ErrorAction SilentlyContinue | Where-Object { $_.Trim() }) -join ' / '
$readBack = Block 'status'
$left = @(Get-NetRoute -InterfaceIndex 1 | Where-Object DestinationPrefix -like '*/1').Count
Case 'A normal user tries to take away a filter, the block and a spare route' 'refused, state=On, routes still there' "$tried; $(($readBack.Text -split "`r?`n")[0]); spare routes $routes, then $left" ($tried -and $readBack.Code -eq 0 -and $routes -eq $left -and $left -gt 0)

# ---------------------------------------------------------------- 4. Tor on four ways, as the normal user
Phase 'Tor starts, four ways'
$torStart = Get-Date
$tors = @{}; $pages = @{}; $full = @{}
foreach ($way in $ways) { $tors[$way] = Start-AsUser "$Core\tor\tor.exe" "-f $Lab\data\$way.torrc" }
foreach ($way in $ways) { $pages[$way] = Start-AsUser "$Lab\marker\page-$way.exe" "page --log $Lab\logs\page-$way.log --seconds 840" }
Say "Tor runs as: $((Get-CimInstance Win32_Process -Filter "Name='tor.exe' or Name='lyrebird.exe'" | ForEach-Object { "$($_.Name)=$(($_ | Invoke-CimMethod -MethodName GetOwner).User)" } | Sort-Object -Unique) -join ', ')"

# The program that set the block is killed while Tor starts.
Stop-Process -Id $holder.Id -Force; Start-Sleep 2
$afterKill = Block 'status'
Case 'Block program killed (TerminateProcess)' 'a second instance still reads state=On' ($afterKill.Text -split "`r?`n")[0] ($afterKill.Code -eq 0)

function First-Page([string]$way, [double]$from) {
    foreach ($line in Get-Content "$Lab\logs\page-$way.log" -ErrorAction SilentlyContinue) {
        $parts = $line -split ' ', 3
        if ($parts[2] -eq 'tor' -and [double]::Parse($parts[0], [Globalization.CultureInfo]::InvariantCulture) -ge $from) { return [double]::Parse($parts[1], [Globalization.CultureInfo]::InvariantCulture) }
    }
    return 0
}
$startUnix = ($torStart.ToUniversalTime() - [DateTime]'1970-01-01').TotalSeconds
$limit = (Get-Date).AddSeconds(270)
while ((Get-Date) -lt $limit) {
    foreach ($way in $ways) { if (-not $full[$way] -and (Get-Bootstrap $way) -eq 100) { $full[$way] = [int]((Get-Date) - $torStart).TotalSeconds; Say "$way 100 % after about $($full[$way]) s" } }
    if ($full.Count -eq 4 -and -not ($ways | Where-Object { -not (First-Page $_ $startUnix) })) { break }
    Start-Sleep 2
}
$firstPage = @{}
foreach ($way in $ways) {
    $firstPage[$way] = First-Page $way $startUnix
    Case "Tor $way behind the block" '100 %, then a page through the tunnel comes out of Tor' "$(Get-Bootstrap $way) %$(if ($full[$way]) { " after $($full[$way]) s" }), page $(if ($firstPage[$way]) { "after $([int]($firstPage[$way] - $startUnix)) s" } else { 'never' })" ([bool]($full[$way] -and $firstPage[$way]))
}
# The command TorReady of the plan: from now on the address of every new name is asked through Tor before its way is chosen.
$again = Now
$ask = [Net.HttpWebRequest]::Create('http://127.0.0.1:19200/configs')
$ask.Method = 'PATCH'; $ask.Proxy = $null; $ask.Timeout = 5000; $ask.ContentType = 'application/json'; $ask.Headers.Add('Authorization', 'Bearer lab')
try { $body = [Text.Encoding]::UTF8.GetBytes('{"mode":"ready"}'); $stream = $ask.GetRequestStream(); $stream.Write($body, 0, $body.Length); $stream.Close(); $answer = $ask.GetResponse(); $switch = [int]$answer.StatusCode; $answer.Close() } catch { $switch = $_.Exception.Message }
$limit = (Get-Date).AddSeconds(60)
while ((Get-Date) -lt $limit -and ($ways | Where-Object { -not (First-Page $_ $again) })) { Start-Sleep 1 }
Case 'Range rule, switch on "ready": pages still come out of Tor' 'all four' "switch: $switch; $(($ways | ForEach-Object { $t = First-Page $_ $again; "$_ $(if ($t) { "after $([int]($t - $again)) s" } else { 'never' })" }) -join ', ')" (-not ($ways | Where-Object { -not (First-Page $_ $again) }))
if ($full.Count -lt 4) { foreach ($way in $ways) { Say "$way`: $(@(Get-Content "$Lab\logs\tor-$way.log" | Where-Object { $_ -match '\[(warn|err)\]' }).Count) warnings in Tor's own log" } }

# ---------------------------------------------------------------- 5. the tunnel program is killed, the block stays
Phase 'tunnel program killed, block on' 0 $true
Stop-Process -Id $script:Tunnel.Id -Force
Start-Sleep 12
Say "adapter after the kill: $(Get-Luid 'OnionHop')"
$dead = Block 'status'
Phase 'tunnel program again, block on'
$again = Now
$up = Start-Tunnel 'on' 'gvisor' 2 'split' 'OnionHop' $rules
$luidSecond = Get-Luid 'OnionHop'
Case 'Adapter after a new start' 'the same LUID, else its filter has to be replaced' "$luidFirst, then $luidSecond" ($luidFirst -eq $luidSecond)
# Whether the old filter still fits is seen without help first, for 25 seconds; then the filter is set again.
$limit = (Get-Date).AddSeconds(25)
while ((Get-Date) -lt $limit -and -not (First-Page 'direct' $again)) { Start-Sleep 1 }
$alone = First-Page 'direct' $again
Case 'Tor direct comes back with the old filters' 'page without touching the block' $(if ($alone) { "after $([int]($alone - $again)) s" } else { 'not within 25 s' }) ([bool]$alone)
if (-not $alone) { [void](Block "on $let --adapter OnionHop") }
$limit = (Get-Date).AddSeconds(150)
while ((Get-Date) -lt $limit -and ($ways | Where-Object { $firstPage[$_] -and -not (First-Page $_ $again) })) { Start-Sleep 2 }
foreach ($way in $ways) {
    $back = First-Page $way $again
    if ($firstPage[$way]) { Case "Tor $way after the new start" 'the same Tor carries a page again' $(if ($back) { "after $([int]($back - $again)) s" } else { 'not within 175 s' }) ([bool]$back) }
}

# ---------------------------------------------------------------- 5b. once more, but the adapter comes back under another number
Phase 'tunnel program killed again, block on' 0 $true
Stop-Process -Id $script:Tunnel.Id -Force
Start-Sleep 10
Phase 'tunnel with another LUID, block still knows the old one'
$again = Now
$up = Start-Tunnel 'on' 'gvisor' 3 'split' 'OnionHopTwo' $rules
$luidThird = Get-Luid 'OnionHopTwo'
Start-Sleep 25
$wrong = First-Page 'direct' $again
Case 'COUNTER TEST: adapter with another LUID, filters not renewed' 'no page until the block is set again' "LUID $luidThird, page: $(if ($wrong) { 'came' } else { 'none in 25 s' })" ($luidThird -ne $luidFirst -and -not $wrong)
Set-Block 'block renewed for the new LUID' "on $let --adapter OnionHopTwo"
$again = Now
$limit = (Get-Date).AddSeconds(150)
while ((Get-Date) -lt $limit -and ($ways | Where-Object { -not (First-Page $_ $again) })) { Start-Sleep 1 }
foreach ($way in $ways) {
    $back = First-Page $way $again
    Case "Tor $way after 37 s without a way out" 'the same Tor carries a page again' $(if ($back) { "after $([int]($back - $again)) s" } else { 'not within 150 s' }) ([bool]$back)
}

# A relay or a bridge on port 53: the connection of the bridge program must not be taken for a question.
Phase 'bridge program to TCP port 53'
[void](Start-AsUser "$Lab\holder\marker.exe" 'reach --to 203.0.113.77 --port 53')
Start-Sleep 6
Phase 'ordinary program to TCP port 53'
[void](Start-AsUser "$Lab\marker\marker.exe" 'reach --to 203.0.113.77 --port 53')
Start-Sleep 6

# ---------------------------------------------------------------- 6. home network allowed, and back
Set-Block 'home network allowed' "on $let --adapter OnionHopTwo --local-network --never fd6f:6e69:6f6e::/48"
Start-Sleep 7
# While it runs, the tunnel program keeps port 53 closed too (strict_route). Without it the filters have to do that alone.
Phase 'home network allowed, tunnel program killed' 0 $true
Stop-Process -Id $script:Tunnel.Id -Force
Start-Sleep 8
Phase '(filters for ports 53 and 853 are taken away)'
[void](Block 'damage "home network: no port 53" "home network: no port 853"')
Phase 'home network allowed, tunnel program dead, ports 53 and 853 open'
Start-Sleep 5
Phase '(tunnel program starts once more)'
$up = Start-Tunnel 'on' 'gvisor' 5 'split' 'OnionHopTwo' "$rules,home"
Set-Block 'home network allowed, fake range not closed' "on $let --adapter OnionHopTwo --local-network"
Start-Sleep 5
Set-Block 'home network closed again' "on $let --adapter OnionHopTwo"
Start-Sleep 6
Phase '(one filter is taken away)'
$damaged = Block 'damage'
Case 'COUNTER TEST: one filter taken away' 'status says Damaged and names it' ($damaged.Text -replace "`r?`n", '; ' -replace 'program=\S+ ', '') ($damaged.Code -eq 4 -and $damaged.Text -match 'missing: everything else \(ConnectV4\)')
[void](Block "on $let --adapter OnionHopTwo")
$repaired = Block 'status'
Case 'on again repairs it' 'state=On' ($repaired.Text -split "`r?`n")[0] ($repaired.Code -eq 0)

# ---------------------------------------------------------------- 7. off, and is everything as before? (tunnel on the gvisor stack so far)
[void](Block 'off')
$off = Block 'status'
Case 'Second instance removes what the killed one left' 'state=Off, nothing found' ($off.Text -split "`r?`n")[0] ($off.Code -eq 3)
Phase 'NO block, tunnel with strict_route'
Start-Sleep 7
Phase 'NO block, tunnel program killed' 0 $true
Stop-Process -Id $script:Tunnel.Id -Force
Start-Sleep 8
Phase '(compare with before)'
function Compare-All([string]$name) {
    Save-Filters $name
    $filters = (Run python.exe "`"$Source\filters.py`" $Lab\logs\filters-before-2.xml $Lab\logs\filters-$name.xml" 60).Text.Trim()
    $rules = Compare-FirewallRules $rulesBefore (Get-FirewallRules)
    return @{ Filters = $filters -replace "`r?`n", ';'; FiltersSame = $filters -match 'new 0, gone 0'; RulesSame = $rules.Same
        Rules = "$($rules.Text) $(($rules.Came | ForEach-Object { $_ -replace [regex]::Escape($Core), '...' }) -join '; ')" }
}
$clean = Compare-All 'after-gvisor'
Case 'List of all filters of Windows after off' 'the same as before' $clean.Filters $clean.FiltersSame
Case 'Firewall rules of all programs after off (stack gvisor)' 'the same as before' $clean.Rules $clean.RulesSame
$difference = @(Compare-Object $networkBefore (Get-NetworkState) | ForEach-Object { "$($_.SideIndicator) $($_.InputObject)" })
Case 'Routes, DNS servers, adapters after off' 'the same as before' $(if ($difference.Count) { $difference -join '; ' } else { 'the same' }) ($difference.Count -eq 0)

# ---------------------------------------------------------------- 8. counter tests: no strict_route, and the stack that adds a firewall rule
Phase 'NO block, tunnel starts without strict_route'
$up = Start-Tunnel 'off' 'mixed' 4 'split' 'OnionHop' $rules
Phase 'NO block, tunnel without strict_route'
Start-Sleep 7
Phase 'end'
foreach ($process in @($tors.Values) + @($pages.Values)) { if ($process) { Stop-Process -Id $process.Id -Force -ErrorAction SilentlyContinue } }
Get-Process lyrebird -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
Stop-Process -Id $script:Tunnel.Id, $marker.Id, $hold.Id, $owners.Id -Force -ErrorAction SilentlyContinue
Start-Sleep 2
$dirty = Compare-All 'after-mixed'
Case 'COUNTER TEST: stack mixed leaves a firewall rule' 'both comparisons find it' "$($dirty.Rules); $($dirty.Filters)" (-not $dirty.RulesSame -and -not $dirty.FiltersSame)
Get-NetFirewallRule -DisplayName 'sing-tun (*' -ErrorAction SilentlyContinue | Remove-NetFirewallRule
$swept = Compare-All 'after-sweep'
Case 'The rule of the stack mixed can be removed' 'the same as before' "$($swept.Rules); $($swept.Filters)" ($swept.RulesSame -and $swept.FiltersSame)
$page = Run "$env:SystemRoot\System32\curl.exe" '-sS --ssl-no-revoke --max-time 20 https://check.torproject.org/api/ip' 30
Case 'Internet after the release' 'a page comes directly' $(if ($page.Text -match '"IsTor":false') { 'yes, not through Tor' } else { "code $($page.Code)" }) ($page.Text -match '"IsTor":false')

# ---------------------------------------------------------------- 9. the capture decides
Stop-Capture
$capture = Read-Capture $machine
if ($capture) {
    $wanted = 'tcp4', 'tcp4-bound', 'udp4', 'udp4-old', 'udp4-bound', 'ping4', 'dns-raw', 'dns-system', 'dns-server', 'dns-server-bound', 'lan-tcp', 'lan-udp', 'lan-dns', 'lan-853-tcp', 'lan-853-udp', 'fake6', 'tcp6', 'udp6', 'tcp6-bound', 'udp6-bound', 'hold-tcp', 'hold-udp'
    $before = Counts $capture 'before'
    $missing = @($wanted | Where-Object { $before.Kinds -notcontains $_ })
    Case 'COUNTER TEST: before the block the capture sees every kind' "all $($wanted.Count) kinds" "$($wanted.Count - $missing.Count) kinds$(if ($missing) { ', missing: ' + ($missing -join ', ') }); $($before.Text)" ($missing.Count -eq 0)
    foreach ($phase in 'block without tunnel', '(changing) tunnel adapter let through', 'tunnel program starts', 'Tor starts, four ways', 'tunnel program killed, block on', 'tunnel program again, block on', 'tunnel program killed again, block on', 'tunnel with another LUID, block still knows the old one', 'block renewed for the new LUID', 'home network closed again') {
        $count = Counts $capture $phase '.' 'empty reset'
        $late = @($count.Entry.'the last of them')
        Case "Marker outside: $phase" '0' "$($count.Text)$(if ($late) { "; between the change and the mark: $($late -join ', ')" })" ($count.Sum -eq 0)
    }
    $bridge = Counts $capture 'bridge program to TCP port 53'; $other = Counts $capture 'ordinary program to TCP port 53'
    Case 'A relay or bridge on TCP port 53' 'the bridge program gets there, an ordinary program does not' "bridge program: $($bridge.Text); ordinary program: $($other.Text)" (($bridge.Kinds -join ',') -eq 'marker-tcp-53' -and $other.Sum -eq 0)
    $home1 = Counts $capture 'home network allowed' '^lan-(tcp|udp)$'; $home2 = Counts $capture 'home network allowed' '.' '^lan-(tcp|udp)$'
    Case 'Home network allowed' 'home network seen, port 53 there and all others not' "home: $($home1.Text); others: $($home2.Text)" ($home1.Kinds.Count -eq 2 -and $home2.Sum -eq 0)
    $home1 = Counts $capture 'home network allowed, tunnel program killed' '^lan-(tcp|udp)$'; $home2 = Counts $capture 'home network allowed, tunnel program killed' '.' '^lan-(tcp|udp)$|empty reset'
    Case 'Home network allowed, tunnel program dead: only our filters are left' 'home network seen, ports 53 and 853 there and all others not' "home: $($home1.Text); others: $($home2.Text)" ($home1.Kinds.Count -eq 2 -and $home2.Sum -eq 0)
    $count = Counts $capture 'home network allowed, tunnel program dead, ports 53 and 853 open'
    Case 'COUNTER TEST: the same without the filters for ports 53 and 853' 'questions to the router get out' $count.Text (@('lan-dns', 'lan-853-tcp', 'lan-853-udp' | Where-Object { $count.Kinds -contains $_ }).Count -eq 3)
    $count = Counts $capture 'home network allowed, fake range not closed' '^fake6$'
    Case 'COUNTER TEST: fake addresses in fc00::/7 while the home network is allowed' 'they get out without a filter of their own' $count.Text ($count.Sum -gt 0)
    $count = Counts $capture 'NO block, tunnel with strict_route'
    Case 'COUNTER TEST: tunnel with strict_route, no block' 'programs that bind to the adapter get past the tunnel' $count.Text ($count.Sum -gt 0)
    $count = Counts $capture 'NO block, tunnel program killed'
    Case 'COUNTER TEST: tunnel program killed, no block' 'the marker is outside at once' "$($count.Text); second by second: $((@($count.Entry.'per second') | Select-Object -First 4 | ForEach-Object { ($_.PSObject.Properties | Measure-Object Value -Sum).Sum }) -join ', ')" ($count.Sum -gt 0)
    $count = Counts $capture 'NO block, tunnel without strict_route'
    Case 'COUNTER TEST: tunnel without strict_route, no block' 'more gets out, also DNS' $count.Text ($count.Sum -gt 0)
}

if ($capture) {
    $closed = @($capture.phases | Where-Object { $_.name -match '^(block without|block renewed|tunnel with another|tunnel program|Tor starts|home network closed|\(changing\) tunnel)' })
    $test = @($closed | ForEach-Object { $_.'one by one' } | Where-Object { $_ -match '^permit-test tcp 80 ' })
    $strange = ($closed | Measure-Object strange -Sum).Sum - $test.Count
    $names = @($closed | ForEach-Object { $p = $_; $_.'one by one' | Where-Object { $_ -and $_ -notmatch '^permit-test tcp 80 ' } | ForEach-Object { "$($p.name): $_" } })
    $resets = ($closed | Measure-Object 'bare resets' -Sum).Sum; $azure = ($closed | Measure-Object 'short connections to Azure' -Sum).Sum
    Case 'Packets of other programs outside while the block is on' 'none, apart from bare resets of old connections' "$strange in $($closed.Count) phases $($names -join '; '); left out: $resets bare resets, $($test.Count) packets of the permit test, $azure packets to port 80 of Azure's own servers whose program was gone too fast" ($strange -eq 0)
    $open = $capture.phases | Where-Object name -eq 'NO block, tunnel program killed'
    Case 'COUNTER TEST: the same count without the block' 'other programs are found' "$($open.strange) packets, for example $(@($open.'one by one')[0])" ($open.strange -gt 0)
}
Say 'old connections (held open since before the block)'

$phaseTimes = @(Get-Content $PhaseFile -Encoding UTF8 | ForEach-Object { $_ | ConvertFrom-Json })
$held = @(Get-Content "$Lab\logs\hold.log" | ForEach-Object { $p = $_ -split ' ', 2; [pscustomobject]@{ Time = [double]::Parse($p[0], [Globalization.CultureInfo]::InvariantCulture); Text = $p[1] } })
$holdText = @()
for ($i = 0; $i -lt $phaseTimes.Count - 1; $i++) {
    $inside = @($held | Where-Object { $_.Time -ge $phaseTimes[$i].time + 1 -and $_.Time -lt $phaseTimes[$i + 1].time })
    $sum = @{ tcp = 0; udp = 0 }
    foreach ($line in $inside) { if ($line.Text -match '^(tcp|udp) answers (\d+)') { $sum[$Matches[1]] += [int]$Matches[2] } }
    $errors = @($inside | Where-Object { $_.Text -notmatch 'answers' } | Group-Object Text | ForEach-Object { "$($_.Count) x $($_.Name)" })
    $holdText += "$($phaseTimes[$i].name): tcp $($sum.tcp), udp $($sum.udp) answers $($errors -join '; ')"
}
$holdText | ForEach-Object { Write-Host "  $_" }
$holdText | Set-Content "$Out\old-connections.txt" -Encoding UTF8

Say 'what the other program saw'
$lines = @(Get-Content "$Lab\logs\marker.log")
$seenByMarker = @()
for ($i = 0; $i -lt $phaseTimes.Count - 1; $i++) {
    $sum = @{}
    foreach ($line in $lines) {
        $p = $line -split ' ', 2; $t = [double]::Parse($p[0], [Globalization.CultureInfo]::InvariantCulture)
        if ($t -ge $phaseTimes[$i].time + 1.5 -and $t -lt $phaseTimes[$i + 1].time) { foreach ($property in ($p[1] | ConvertFrom-Json).PSObject.Properties) { if ($property.Value) { $sum[$property.Name] += [int]$property.Value } } }
    }
    $seenByMarker += "$($phaseTimes[$i].name): $(($sum.Keys | Sort-Object | ForEach-Object { "$_=$($sum[$_])" }) -join ' ')"
}
$seenByMarker | Set-Content "$Out\what-the-program-saw.txt" -Encoding UTF8
$seenByMarker | Write-Host

1..5 | ForEach-Object { Show-TunnelLog $_ }
Test-Ways 'first start' 1; Test-Ways 'after 12 s' 2; Test-Ways 'after 37 s without a way out' 3
Write-Result 'E2 on Windows: block, tunnel program, Tor'
$ways | ForEach-Object { $way = $_; Get-Content "$Lab\logs\page-$way.log" -ErrorAction SilentlyContinue | ForEach-Object { "$way $_" } } | Set-Content "$Out\pages.txt" -Encoding UTF8
if (-not $dogs[0].HasExited) { $dogs | Stop-Process -Force -ErrorAction SilentlyContinue; Say 'the watchdog had nothing to do' } else { Say "the watchdog ran: $(Get-Content "$Lab\logs\watchdog.log")" }
[void](Block 'off')
Say 'done'
exit 0
