# Helpers of the experiment. Loaded by run.ps1 only.

function Say([string]$text) { Write-Host ('{0:HH:mm:ss} {1}' -f [DateTime]::UtcNow, $text) }
function Epoch { return ([DateTime]::UtcNow - [DateTime]'1970-01-01').TotalSeconds }

function New-Token([string]$prefix) {
    $t = '{0}z{1}' -f $prefix.ToLowerInvariant(), ([Guid]::NewGuid().ToString('N').Substring(0, 7))
    [void]$script:Tokens.Add($t)
    return $t
}

# A case: id, program, command. {t} becomes a made-up name that is used nowhere else.
function Case([string]$id, [string]$app, [string]$command) {
    if ($command.Contains('{t}')) {
        $script:K[$id] = New-Token ($id -replace '[^a-zA-Z0-9]', '')
        $command = $command.Replace('{t}', $script:K[$id])
    }
    return New-Object psobject -Property @{ id = $id; app = $app; command = $command }
}

function Start-Hidden([string]$file, [string]$arguments, [string]$folder = $script:Lab) {
    $i = New-Object System.Diagnostics.ProcessStartInfo $file, $arguments
    $i.UseShellExecute = $false
    $i.CreateNoWindow = $true          # an own, invisible console, so that Ctrl+C can be sent to it alone
    $i.WorkingDirectory = $folder
    return [System.Diagnostics.Process]::Start($i)
}

# What a program writes, without PowerShell turning its error text into error records.
function Read-Program([string]$file, [string]$arguments, [int]$seconds = 60) {
    $i = New-Object System.Diagnostics.ProcessStartInfo $file, $arguments
    $i.UseShellExecute = $false; $i.CreateNoWindow = $true; $i.RedirectStandardOutput = $true; $i.RedirectStandardError = $true
    $p = [System.Diagnostics.Process]::Start($i)
    $o = $p.StandardOutput.ReadToEndAsync(); $e = $p.StandardError.ReadToEndAsync()
    if (-not $p.WaitForExit($seconds * 1000)) { try { $p.Kill() } catch { } }
    return (("$($o.Result) $($e.Result)") -replace '\s+', ' ').Trim()
}

# A Windows policy (NRPT): every name goes to the DNS server of the tunnel and to no other adapter.
function Add-NamePolicy { Add-DnsClientNrptRule -Namespace '.' -NameServers '172.19.0.2'; & $script:Apps.other flush | Out-Null; Start-Sleep -Seconds 1 }
function Remove-NamePolicy { Get-DnsClientNrptRule | Remove-DnsClientNrptRule -Force; & $script:Apps.other flush | Out-Null }

# Names without a dot also go out to the local network by mDNS, LLMNR and NetBIOS: closes these ports for all programs.
function Add-NameBlock { New-NetFirewallRule -Name 'e1names' -DisplayName 'e1names' -Direction Outbound -Protocol UDP -RemotePort 5353, 5355, 137 -Action Block | Out-Null }
function Remove-NameBlock { Remove-NetFirewallRule -Name 'e1names' -ErrorAction SilentlyContinue }

# The switch "Tor can answer" (command TorReady): sing-box listens for it on 127.0.0.1, with a secret.
function Set-TorReady([bool]$ready, [string]$secret = 'lab') {
    $w = [Diagnostics.Stopwatch]::StartNew()
    try {
        $q = [Net.HttpWebRequest]::Create('http://127.0.0.1:19090/configs')
        $q.Method = 'PATCH'; $q.Proxy = $null; $q.Timeout = 5000; $q.ContentType = 'application/json'
        $q.Headers.Add('Authorization', "Bearer $secret")
        $b = [Text.Encoding]::ASCII.GetBytes('{"mode":"' + $(if ($ready) { 'ready' } else { 'waiting' }) + '"}')
        $s = $q.GetRequestStream(); $s.Write($b, 0, $b.Length); $s.Close()
        $a = $q.GetResponse(); $code = [int]$a.StatusCode; $a.Close()
    }
    catch [Net.WebException] { $code = if ($_.Exception.Response) { [int]$_.Exception.Response.StatusCode } else { "$($_.Exception.Status)" } }
    return "$code after $($w.ElapsedMilliseconds) ms"
}

function Get-ShortPath([string]$path) { return (New-Object -ComObject Scripting.FileSystemObject).GetFile($path).ShortPath }

# All cases at the same time, one process per program. The answers go into $R.
function Invoke-Cases($cases, [int]$seconds = 30) {
    $running = @()
    foreach ($g in ($cases | Group-Object app)) {
        $script:BatchNo++
        $in = "$Lab\work\b$BatchNo.in"; $res = "$Lab\work\b$BatchNo.out"
        [IO.File]::WriteAllLines($in, [string[]]@($g.Group | ForEach-Object { $_.id + '|' + $_.command }))
        $exe = $script:Apps[$g.Name]
        try { $running += , @((Start-Hidden $exe "batch `"$in`" `"$res`""), $res) } catch { Say "cannot start $($g.Name): $($_.Exception.Message)" }
    }
    $end = [DateTime]::UtcNow.AddSeconds($seconds)
    foreach ($x in $running) {
        $left = [int]($end - [DateTime]::UtcNow).TotalMilliseconds
        if (-not $x[0].WaitForExit([Math]::Max($left, 1))) { try { $x[0].Kill() } catch { } }
        if (Test-Path $x[1]) {
            foreach ($line in [IO.File]::ReadAllLines($x[1])) { $o = $line | ConvertFrom-Json; $script:R[$o.id] = $o.r }
        }
    }
}

function Ask([string]$app, [string]$arguments) {
    $o = & $script:Apps[$app] $arguments.Split('|') 2>$null
    try { return ($o | ConvertFrom-Json) } catch { return $null }
}

function Start-FakeTor {
    if ($script:FakeTor -and -not $script:FakeTor.HasExited) { return }
    Remove-Item "$Lab\work\tor.jsonl.hang" -ErrorAction SilentlyContinue
    $script:FakeTor = Start-Hidden $script:Apps['faketor'] "faketor 19050 `"$Lab\work\tor.jsonl`""
    Start-Sleep -Milliseconds 400
}
function Stop-FakeTor { if ($script:FakeTor -and -not $script:FakeTor.HasExited) { $script:FakeTor.Kill(); $script:FakeTor.WaitForExit(3000) | Out-Null } }

function Test-Adapter([string]$name) {
    return [bool](@([System.Net.NetworkInformation.NetworkInterface]::GetAllNetworkInterfaces() | Where-Object { $_.Name -eq $name }).Count)
}

function Start-Tunnel([string]$config, [int]$limit, [bool]$publicLog = $true) {
    $script:TunnelNo++
    $iface = "OnionHopLab$TunnelNo"
    $log = if ($publicLog) { "$Out\logs\$TunnelNo-$config.log" } else { "$Lab\work\$TunnelNo-$config.log" }
    $text = [IO.File]::ReadAllText("$Lab\configs\$config.json", [Text.Encoding]::UTF8)
    $text = $text.Replace('@IFACE@', $iface).Replace('@LOG@', $log.Replace('\', '\\'))
    # the names of the real bridges are only in the file that sing-box reads, never in what is kept
    if ($script:EngineNames) { $text = $text.Replace('"@ENGINENAMES@"', (@($script:EngineNames | ForEach-Object { '"' + $_ + '"' }) -join ', ')) }
    $file = "$Lab\work\$TunnelNo-$config.json"
    [IO.File]::WriteAllText($file, $text, (New-Object Text.UTF8Encoding $false))
    $w = [Diagnostics.Stopwatch]::StartNew()
    $p = Start-Hidden $SingBox "run -D `"$Lab\work`" -c `"$file`"" "$Lab\work"
    [void](Start-Hidden $script:Apps['watchdog'] "watchdog $($p.Id) $limit `"$Out\watchdog.txt`"")
    $started = $false
    while ($w.Elapsed.TotalSeconds -lt 20 -and -not $p.HasExited) {
        if (Test-Path $log) {
            try {
                $s = New-Object IO.StreamReader ([IO.File]::Open($log, 'Open', 'Read', 'ReadWrite'))
                $started = $s.ReadToEnd().Contains('sing-box started'); $s.Close()
            } catch { }
            if ($started) { break }
        }
        Start-Sleep -Milliseconds 100
    }
    $startMs = $w.ElapsedMilliseconds
    $ready = -1
    while ($started -and $w.Elapsed.TotalSeconds -lt 30) {
        $a = Ask 'other' "svc|ready$TunnelNo-$($w.ElapsedMilliseconds).names.example|A"
        if ($a -and @($a.ans).Count -and "$($a.ans[0])" -like 'A 198.1*') { $ready = $w.ElapsedMilliseconds; break }
        Start-Sleep -Milliseconds 100
    }
    Say "tunnel $TunnelNo ($config): started=$started after $startMs ms, names ready after $ready ms"
    $t = New-Object psobject -Property @{ config = $config; process = $p; iface = $iface; log = $log; started = $started; startMs = $startMs; readyMs = $ready; from = (Epoch); to = 0; stopMs = -1; goneMs = -1; how = '' }
    [void]$script:Tunnels.Add($t)
    $script:Now = $t
    return $t
}

function Stop-Tunnel($t, [string]$how = 'ctrlc') {
    $w = [Diagnostics.Stopwatch]::StartNew()
    $t.how = $how
    if ($how -eq 'ctrlc') {
        $c = Start-Hidden $script:Apps['watchdog'] "ctrlc $($t.process.Id)"
        [void]$c.WaitForExit(3000)
        if ($c.HasExited -and $c.ExitCode -ne 0) { $t.how = "ctrlc failed with $($c.ExitCode)" }
        if (-not $t.process.WaitForExit(8000)) { $t.how = 'ctrlc, then killed'; try { $t.process.Kill() } catch { } }
    }
    else { try { $t.process.Kill() } catch { } }
    [void]$t.process.WaitForExit(5000)
    $t.stopMs = $w.ElapsedMilliseconds
    $t.to = Epoch
    while ((Test-Adapter $t.iface) -and $w.Elapsed.TotalSeconds -lt 12) { Start-Sleep -Milliseconds 50 }
    $t.goneMs = $w.ElapsedMilliseconds
    Say "tunnel ended ($($t.how)) after $($t.stopMs) ms, adapter gone after $($t.goneMs) ms"
}

# What the DNS server at home was asked for (127.0.0.1 stands for the router).
function HomeSaw([string]$id) { $k = $K[$id]; return @($HomeLog | Where-Object { $_.name -and $_.name.ToLowerInvariant().Contains($k) }) }
function HomeText([string]$id) {
    $l = @(HomeSaw $id | ForEach-Object { "$(($_.name -replace $K[$id], '<name>')) type $($_.type)" } | Group-Object | ForEach-Object { "$($_.Count)x $($_.Name)" })
    if ($l.Count) { return $l -join '; ' } else { return 'nothing' }
}

# ---- reading the results -------------------------------------------------------------------------
function TorSaw([string]$id) { $k = $K[$id]; if (-not $k) { return @() }; return @($TorLog | Where-Object { ($_.host -and $_.host.ToLowerInvariant().Contains($k)) -or ($_.name -and $_.name.ToLowerInvariant().Contains($k)) }) }
function TorText([string]$id) {
    $l = @(TorSaw $id | ForEach-Object { if ($_.kind -eq 'dns') { "DNS question type $($_.type)" } else { "$($_.atyp) $(($_.host -replace $K[$id], '<name>')):$($_.port) login $($_.login)" } } | Select-Object -Unique)
    if ($l.Count) { return $l -join '; ' } else { return 'nothing' }
}
function Wire([string]$id) { $k = $K[$id]; if (-not $k) { return @() }; return @($Capture.events | Where-Object { $_.token -eq $k -and $_.src -ne $null }) }
function WireDns([string]$id) { return @(Wire $id | Where-Object { $_.proto -eq 'udp' -and $_.response -eq $false }) }
function WireText([string]$id) {
    $l = @(Wire $id | Where-Object { $_.response -ne $true } | ForEach-Object { if ($_.name) { "$($_.proto)/$($_.dport) to $(Short $_.dst) type $($_.type)" } else { "$($_.proto)/$($_.dport) to $(Short $_.dst)" } } | Group-Object | ForEach-Object { "$($_.Count)x $($_.Name)" })
    if ($l.Count) { return $l -join '; ' } else { return 'nothing' }
}
function Short([string]$ip) {
    if ($ip -eq '10.77.0.53') { return 'DNS server of the second adapter' }
    if ($ip -eq $NetDns) { return 'network DNS server' }
    if ($ip -eq $RealIp) { return 'this machine' }
    return $ip
}
function Txt($r) {
    if ($null -eq $r) { return 'no result' }
    $p = @()
    if ($r.mbit) { $p += "$($r.mbit) Mbit/s" }
    if ($r.series) { $p += (@($r.series) -join ' ') }
    if ($null -ne $r.refused) { $p += "to $($r.addr): refused $($r.refused) ($($r.kind)), silent $($r.silent)" }
    if ($r.res) { $p += 'got ' + (@($r.res | Select-Object -First 3) -join ', ') }
    if ($null -ne $r.status -and $r.status -is [string]) { $p += "way $($r.way)"; $p += $r.status; if ($r.login) { $p += "login $($r.login)" }; if ($r.torName) { $p += 'Tor was asked for ' + ($r.torName -replace 'z[0-9a-f]{7}', '') } }
    elseif ($null -ne $r.status) { $p += "status $($r.status)" }
    if ($null -ne $r.rcode) { $p += "rcode $($r.rcode)" }
    if ($null -ne $r.ans) { $p += 'answers [' + (@($r.ans) -join ', ') + ']' + $(if (@($r.ttl).Count) { ' ttl ' + (@($r.ttl) -join ',') }) }
    if ($null -ne $r.answer) { $p += "UDP answer $($r.answer)" }
    if ($r.err) { $p += $r.err }
    if ($null -ne $r.ms) { $p += "$($r.ms) ms" }
    return ($p -join ', ')
}
function Row([string]$group, [string]$case, [string]$expected, [string]$seen, $passed) {
    $p = if ($passed -is [bool]) { if ($passed) { 'yes' } else { 'NO' } } else { "$passed" }
    [void]$script:Rows.Add((New-Object psobject -Property @{ group = $group; case = $case; expected = $expected; seen = $seen; passed = $p }))
}
