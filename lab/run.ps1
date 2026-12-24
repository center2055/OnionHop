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

# Whatever happens to this script: this process removes the block after 14 minutes.
$dog = Start-Process $Block 'watchdog --after 840' -WindowStyle Hidden -PassThru -RedirectStandardOutput "$Lab\logs\watchdog.log"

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
foreach ($folder in 'allowed', 'other') { Copy-Item "$Lab\marker\marker.*" "$Lab\$folder\" }
Set-Block 'block without tunnel' "on --program $Core\sing-box.exe --spare-routes --lab-program $($Lab.ToUpper())\Allowed\MARKER.EXE $few"
$readBack = Block 'status'
Case 'Block is on and read back' 'state=On, all filters found' ($readBack.Text -split "`r?`n")[0] ($readBack.Code -eq 0)
$to = "reach --to $($machine.Dns) --port 80"   # Azure's own server, it has a route of its own next to the spare routes
$inside = (Run "$Lab\allowed\marker.exe" $to 10).Text.Trim(); $outside = (Run "$Lab\other\marker.exe" $to 10).Text.Trim()
Case 'Permit goes by full path' 'the named program gets out, the same file in another folder does not' "named: $inside; other folder: $outside" ($inside -eq 'connected' -and $outside -match 'AccessDenied')
Start-Sleep 9

# ---------------------------------------------------------------- 3. tunnel program, then the adapter is let through
Phase 'tunnel program starts'
$up = Start-Tunnel 'off' 'gvisor' 1
Start-Sleep 1
Phase '(changing) tunnel adapter let through'
$holder = Start-Process $Block "on $let --adapter OnionHop --stay" -WindowStyle Hidden -PassThru -RedirectStandardOutput "$Lab\logs\holder.log"
for ($i = 0; $i -lt 50 -and -not (Select-String "$Lab\logs\holder.log" -Pattern '^staying' -Quiet -ErrorAction SilentlyContinue); $i++) { Start-Sleep -Milliseconds 200 }
Say "holder: $((Get-Content "$Lab\logs\holder.log") -join ' | ')"
$luidFirst = Get-Luid 'OnionHop'
$readBack = Block 'status'
Case 'Block with the tunnel adapter read back' 'state=On' ($readBack.Text -split "`r?`n")[0] ($readBack.Code -eq 0)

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
if ($full.Count -lt 4) { foreach ($way in $ways) { Get-Content "$Lab\logs\tor-$way.log" -Tail 60 | Where-Object { $_ -match 'warn|err' } | ForEach-Object { ($_ -replace '^.*?\[', '[' -replace '(\d{1,3}\.){3}\d{1,3}(:\d+)?', 'IP' -replace '\$?[0-9A-F]{40}\S*', 'ID' -replace '\[[0-9a-f:]{6,}\]\S*', 'IP6' -replace '"[^"]*"', '"..."') } | Group-Object | ForEach-Object { Write-Host "  tor $way`: $($_.Count) x $($_.Name)" } } }

# ---------------------------------------------------------------- 5. the tunnel program is killed, the block stays
Phase 'tunnel program killed, block on' 0 $true
Stop-Process -Id $script:Tunnel.Id -Force
Start-Sleep 12
Say "adapter after the kill: $(Get-Luid 'OnionHop')"
$dead = Block 'status'
Phase 'tunnel program again, block on'
$again = Now
$up = Start-Tunnel 'on' 'gvisor' 2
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

# ---------------------------------------------------------------- 5b. once more, but another program takes the number of the adapter, and Tor gets a push
Phase 'tunnel program killed again, block on' 0 $true
Stop-Process -Id $script:Tunnel.Id -Force
[IO.File]::WriteAllText("$Lab\other.json", '{"inbounds":[{"type":"tun","interface_name":"OtherVpn","address":["172.20.0.1/30"],"auto_route":false,"stack":"gvisor"}],"outbounds":[{"type":"direct"}]}')
Start-Sleep 2
$otherVpn = Start-Process "$Core\sing-box.exe" "run -c $Lab\other.json -D $Lab\data" -WindowStyle Hidden -PassThru -RedirectStandardError "$Lab\logs\other.err"
Start-Sleep 8
Phase 'tunnel with another LUID, block still knows the old one'
$again = Now
$up = Start-Tunnel 'on' 'gvisor' 3
$luidThird = Get-Luid 'OnionHop'
Say "another adapter has $(Get-Luid 'OtherVpn'), ours now $luidThird"
Start-Sleep 12
$wrong = First-Page 'direct' $again
Case 'COUNTER TEST: our adapter has another LUID, filters not renewed' 'nothing goes until the block is set again' "LUID $luidThird, page: $(if ($wrong) { 'came' } else { 'none in 12 s' })" ($luidThird -ne $luidFirst -and -not $wrong)
Set-Block 'block renewed for the new LUID' "on $let --adapter OnionHop"
$again = Now
foreach ($way in $ways) { Say "$way`: $(Send-Tor $way @('SETCONF DisableNetwork=1', 'SETCONF DisableNetwork=0'))" }
$limit = (Get-Date).AddSeconds(120)
while ((Get-Date) -lt $limit -and ($ways | Where-Object { -not (First-Page $_ $again) })) { Start-Sleep 1 }
foreach ($way in $ways) {
    $back = First-Page $way $again
    Case "Tor $way, network switched off and on" 'a page comes sooner than without the push' $(if ($back) { "after $([int]($back - $again)) s" } else { 'not within 120 s' }) ([bool]$back)
}
Stop-Process -Id $otherVpn.Id -Force -ErrorAction SilentlyContinue
$ways | ForEach-Object { Show-TorLog $_ }

# ---------------------------------------------------------------- 6. home network allowed, and back
Set-Block 'home network allowed' "on $let --adapter OnionHop --local-network --never fc00::/16"
Start-Sleep 7
Set-Block 'home network allowed, fake range not closed' "on $let --adapter OnionHop --local-network"
Start-Sleep 5
Set-Block 'home network closed again' "on $let --adapter OnionHop"
Start-Sleep 6
Phase '(one filter is taken away)'
$damaged = Block 'damage'
Case 'COUNTER TEST: one filter taken away' 'status says Damaged and names it' ($damaged.Text -replace "`r?`n", '; ' -replace 'program=\S+ ', '') ($damaged.Code -eq 4 -and $damaged.Text -match 'missing: everything else \(ConnectV4\)')
[void](Block "on $let --adapter OnionHop")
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
$up = Start-Tunnel 'off' 'mixed' 4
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
    $wanted = 'tcp4', 'tcp4-bound', 'udp4', 'udp4-old', 'udp4-bound', 'ping4', 'dns-raw', 'dns-system', 'dns-server', 'dns-server-bound', 'lan-tcp', 'lan-udp', 'lan-dns', 'fake6', 'tcp6', 'udp6', 'tcp6-bound', 'udp6-bound', 'hold-tcp', 'hold-udp'
    $before = Counts $capture 'before'
    $missing = @($wanted | Where-Object { $before.Kinds -notcontains $_ })
    Case 'COUNTER TEST: before the block the capture sees every kind' 'all 20 kinds' "$($wanted.Count - $missing.Count) kinds$(if ($missing) { ', missing: ' + ($missing -join ', ') }); $($before.Text)" ($missing.Count -eq 0)
    foreach ($phase in 'block without tunnel', '(changing) tunnel adapter let through', 'tunnel program starts', 'Tor starts, four ways', 'tunnel program killed, block on', 'tunnel program again, block on', 'tunnel program killed again, block on', 'tunnel with another LUID, block still knows the old one', 'block renewed for the new LUID', 'home network closed again') {
        $count = Counts $capture $phase '.' 'empty reset'
        $late = @($count.Entry.'the last of them')
        Case "Marker outside: $phase" '0' "$($count.Text)$(if ($late) { "; between the change and the mark: $($late -join ', ')" })" ($count.Sum -eq 0)
    }
    $home1 = Counts $capture 'home network allowed' '^lan-(tcp|udp)$'; $home2 = Counts $capture 'home network allowed' '.' '^lan-(tcp|udp)$'
    Case 'Home network allowed' 'home network seen, port 53 there and all others not' "home: $($home1.Text); others: $($home2.Text)" ($home1.Kinds.Count -eq 2 -and $home2.Sum -eq 0)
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
    $strange = @($capture.phases | Where-Object { $_.name -match '^(block without|block renewed|tunnel with another|tunnel program|Tor starts|home network closed|\(changing\) tunnel)' } | ForEach-Object { $p = $_; $_.'one by one' | ForEach-Object { "$($p.name): $_" } })
    $withData = @($strange | Where-Object { $_ -notmatch ' RA? 0 bytes of data ' })
    Case 'Packets of other programs outside while the block is on' 'none, apart from the bare reset when Windows ends an old connection' $(if ($strange) { $strange -join '; ' } else { 'none' }) ($withData.Count -eq 0)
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

1..4 | ForEach-Object { Show-TunnelLog $_ }
Write-Result 'E2 on Windows: block, tunnel program, Tor'
$ways | ForEach-Object { $way = $_; Get-Content "$Lab\logs\page-$way.log" -ErrorAction SilentlyContinue | ForEach-Object { "$way $_" } } | Set-Content "$Out\pages.txt" -Encoding UTF8
if (-not $dog.HasExited) { Stop-Process -Id $dog.Id -Force -ErrorAction SilentlyContinue; Say 'the watchdog had nothing to do' } else { Say "the watchdog ran: $(Get-Content "$Lab\logs\watchdog.log")" }
[void](Block 'off')
Say 'done'
exit 0
