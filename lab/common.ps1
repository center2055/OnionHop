# Shared parts of the scripts of experiment E2 (Windows). Only for GitHub's throwaway machines.
if ($env:ONIONHOP_DISPOSABLE_MACHINE -ne '1') { Write-Host 'This only runs on throwaway test machines.'; exit 0 }

$ErrorActionPreference = 'Continue'
$ProgressPreference = 'SilentlyContinue'
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
$env:WSL_UTF8 = '1'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'

$Source = $PSScriptRoot
$Repo = Split-Path $PSScriptRoot
$Out = Join-Path $Repo 'out'
$Lab = 'C:\onionhop-lab'
New-Item -ItemType Directory -Force $Out, $Lab, "$Lab\logs", "$Lab\get" | Out-Null
$Started = Get-Date

function Say([string]$text) {
    $line = '{0,6:F1}s {1}' -f ((Get-Date) - $Started).TotalSeconds, $text
    Write-Host $line
    Add-Content -Path "$Out\run.log" -Value $line -Encoding UTF8
}

function Now { return ([DateTime]::UtcNow - [DateTime]'1970-01-01').TotalSeconds }

# Runs a program with a time limit and gives back its output and exit code. Never throws.
function Run([string]$file, [string]$arguments, [int]$seconds = 60) {
    $info = New-Object Diagnostics.ProcessStartInfo $file, $arguments
    $info.UseShellExecute = $false; $info.RedirectStandardOutput = $true; $info.RedirectStandardError = $true; $info.CreateNoWindow = $true
    try { $process = [Diagnostics.Process]::Start($info) } catch { return @{ Code = -1; Text = "did not start: $($_.Exception.Message)" } }
    $stdout = $process.StandardOutput.ReadToEndAsync(); $stderr = $process.StandardError.ReadToEndAsync()
    if (-not $process.WaitForExit($seconds * 1000)) {
        & taskkill.exe /T /F /PID $process.Id 2>$null | Out-Null
        return @{ Code = -2; Text = "still running after $seconds s, ended" }
    }
    [void]$stdout.Wait(3000); [void]$stderr.Wait(3000)
    return @{ Code = $process.ExitCode; Text = ("$($stdout.Result)$($stderr.Result)").Trim() }
}

# A downloaded file counts only with the right SHA-256.
function Get-Checked([string[]]$urls, [string]$sha256, [string]$file) {
    foreach ($url in $urls) {
        for ($try = 1; $try -le 3; $try++) {
            & curl.exe -fsSL --retry 3 --max-time 180 -o $file $url
            if ($LASTEXITCODE -eq 0 -and (Get-FileHash $file -Algorithm SHA256).Hash -eq $sha256) { return $true }
        }
    }
    Say "download or checksum failed: $(Split-Path $file -Leaf)"
    return $false
}

# ---- the block program ----
$Block = "$Lab\block\block.exe"
function Block([string]$arguments) {
    $result = Run $Block $arguments 30
    Say "block $($arguments -replace '--lab-program "[^"]*" ?', '' -replace '\s+$', '') -> $($result.Code): $($result.Text -replace "`r?`n", ' | ')"
    return $result
}

# ---- programs of the test machine that must keep their connection, ONLY for the experiment ----
function Find-RunnerPrograms {
    $names = 'Runner\.Listener|Runner\.Worker|provjobd|provisioner|hosted-compute-agent|WaAppAgent|WindowsAzureGuestAgent|WaSecAgentProv'
    return @(Get-CimInstance Win32_Process | Where-Object { $_.ExecutablePath -and $_.Name -match $names } | ForEach-Object ExecutablePath | Sort-Object -Unique)
}

# ---- the normal user ----
$script:UserMode = ''
function New-LabUser {
    $script:UserName = 'labuser'
    $bytes = New-Object byte[] 18; [Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($bytes)
    $script:UserPassword = 'Aa1!' + [Convert]::ToBase64String($bytes)
    $secure = ConvertTo-SecureString $script:UserPassword -AsPlainText -Force
    New-LocalUser -Name $script:UserName -Password $secure -PasswordNeverExpires -ErrorAction Stop | Out-Null
    Add-LocalGroupMember -SID 'S-1-5-32-545' -Member $script:UserName -ErrorAction SilentlyContinue
    $script:UserCredential = New-Object Management.Automation.PSCredential ".\$($script:UserName)", $secure
    & icacls.exe $Lab /grant '*S-1-5-32-545:(OI)(CI)M' /Q | Out-Null
}

# Starts a program as the normal user. Nothing is redirected: every program here writes its own files.
function Start-AsUser([string]$file, [string]$arguments) {
    if ($script:UserMode -ne 'task') {
        try {
            $process = Start-Process -FilePath $file -ArgumentList $arguments -Credential $script:UserCredential -WorkingDirectory $Lab -WindowStyle Hidden -PassThru -ErrorAction Stop
            return $process
        } catch { Say "start as user failed: $($_.Exception.Message)" }
    }
    return $null
}

function Quote([string]$text) { return '"' + $text + '"' }

# ---- phases: the capture is counted between these marks ----
$PhaseFile = "$Lab\logs\phases.jsonl"
function Phase([string]$name, [double]$since = 0, [bool]$seconds = $false) {
    $entry = @{ name = $name; time = (Now) }
    if ($since) { $entry.since = $since }
    if ($seconds) { $entry.seconds = $true }
    Add-Content $PhaseFile ($entry | ConvertTo-Json -Compress) -Encoding UTF8
    Say "== $name"
}

# The moment that the block program printed after its transaction, as seconds since 1970.
function SetTime($result) {
    if ($result.Text -match 'at (\d{4}-\d\d-\d\dT[\d:.]+)Z') {
        return ([DateTime]::Parse($Matches[1], [Globalization.CultureInfo]::InvariantCulture, [Globalization.DateTimeStyles]'AssumeUniversal, AdjustToUniversal') - [DateTime]'1970-01-01').TotalSeconds
    }
    return 0
}

# Every change stands between two marks, so that no packet from before the change is counted as one from after it.
function Set-Block([string]$name, [string]$arguments) {
    Phase "(changing) $name"
    $script:LastSet = Block $arguments
    Phase $name (SetTime $script:LastSet)
}

# ---- results ----
$script:Rows = @()
function Case([string]$name, [string]$expected, [string]$seen, [bool]$passed) {
    $script:Rows += [pscustomobject]@{ Name = $name; Expected = $expected; Seen = $seen; Passed = $passed }
    Say "CASE $(if ($passed) { 'ok  ' } else { 'NOT ' }) $name | expected: $expected | seen: $seen"
}

function Write-Result([string]$title) {
    $lines = @("# $title", '', '| Case | Expected | Seen | Passed |', '|---|---|---|---|')
    foreach ($row in $script:Rows) { $lines += "| $($row.Name) | $($row.Expected) | $($row.Seen -replace '\|', '/') | $(if ($row.Passed) { 'yes' } else { '**no**' }) |" }
    $lines | Set-Content "$Out\result.md" -Encoding UTF8
}

# ---- the machine ----
function Get-Machine {
    $route = Get-NetRoute -DestinationPrefix '0.0.0.0/0' | Sort-Object RouteMetric | Select-Object -First 1
    return @{
        Index  = $route.ifIndex
        Router = $route.NextHop
        Own    = (Get-NetIPAddress -InterfaceIndex $route.ifIndex -AddressFamily IPv4).IPAddress
        Dns    = @((Get-DnsClientServerAddress -InterfaceIndex $route.ifIndex -AddressFamily IPv4).ServerAddresses)[0]
    }
}

# A route for a documentation range of IPv6, so that IPv6 packets really go to the adapter. The neighbour does not exist.
function Add-TestIPv6($machine) {
    New-NetIPAddress -InterfaceIndex $machine.Index -IPAddress '2001:db8:1::5' -PrefixLength 64 -ErrorAction SilentlyContinue | Out-Null
    New-NetNeighbor -InterfaceIndex $machine.Index -IPAddress 'fe80::77' -LinkLayerAddress '02-00-00-00-00-77' -State Permanent -ErrorAction SilentlyContinue | Out-Null
    foreach ($range in '2001:db8:77::/48', 'fd6f:6e69:6f6e:9::77/128') { New-NetRoute -InterfaceIndex $machine.Index -DestinationPrefix $range -NextHop 'fe80::77' -ErrorAction SilentlyContinue | Out-Null }
}

function Start-Capture {
    # Only the real adapters, found by their hardware address: the virtual ones of WSL show packets before the computer
    # decides about them.
    $real = @(Get-NetAdapter -IncludeHidden | Where-Object { $_.MacAddress -and $_.InterfaceDescription -match 'Hyper-V Network Adapter|Mellanox|Microsoft Azure Network|NetVsc' -and $_.InterfaceDescription -notmatch 'Virtual Ethernet' } | ForEach-Object { $_.MacAddress.ToUpper() } | Sort-Object -Unique)
    $list = @((Run pktmon.exe 'list' 30).Text -split "`r?`n")
    $list | ForEach-Object { Write-Host "  $($_ -replace '([0-9A-Fa-f]{2}-){5}[0-9A-Fa-f]{2}', 'MAC')" }
    $ids = @($list | ForEach-Object { if ($_ -match '^\s*(\d+)\s+([0-9A-Fa-f]{2}(-[0-9A-Fa-f]{2}){5})\s' -and $real -contains $Matches[2].ToUpper() -and $_ -notmatch 'vEthernet|Virtual Ethernet') { $Matches[1] } })
    [void](Run pktmon.exe 'stop' 20)
    $result = Run pktmon.exe "start --capture --comp $($ids -join ' ') --pkt-size 160 --file-name $Lab\logs\capture.etl --file-size 2048" 30
    Say "capture on the adapters $($ids -join ', '): $($result.Code)"
}

function Stop-Capture {
    [void](Run pktmon.exe 'stop' 60)
    $result = Run pktmon.exe "etl2pcap $Lab\logs\capture.etl --out $Lab\logs\capture.pcapng" 180
    Say "capture ended: $($result.Text -replace "`r?`n", ' ')"
}

function Read-Capture($machine) {
    $result = Run python.exe "`"$Source\capture.py`" $Lab\logs\capture.pcapng $PhaseFile $Lab\logs\owners.log $($machine.Own) $($machine.Router) $($machine.Dns) $Out\capture.json" 240
    Say "counted: $($result.Code)"
    Write-Host $result.Text
    if (Test-Path "$Out\capture.json") { return Get-Content "$Out\capture.json" -Raw | ConvertFrom-Json }
    return $null
}

# The counts of one phase as text, and only the kinds that match.
function Counts($capture, [string]$phase, [string]$kinds = '.', [string]$not = '^$') {
    $entry = $capture.phases | Where-Object name -eq $phase
    if (-not $entry) { return $null }
    $found = @($entry.marker.PSObject.Properties | Where-Object { $_.Name -match $kinds -and $_.Name -notmatch $not })
    return @{ Sum = [int]($found | Measure-Object Value -Sum).Sum; Kinds = @($found | ForEach-Object Name); Text = $(if ($found.Count) { ($found | ForEach-Object { "$($_.Name) $($_.Value)" }) -join ', ' } else { "0 of $($entry.out) packets that left in $($entry.seconds) s" }); Entry = $entry }
}

# Two watchdogs that know nothing of each other. In run 5 the spare routes could not be removed by the block program and
# the machine was cut off for good, so the second one uses only what Windows has.
function Start-Watchdogs([int]$seconds) {
    $first = Start-Process $Block "watchdog --after $seconds" -WindowStyle Hidden -PassThru -RedirectStandardOutput "$Lab\logs\watchdog.log"
    $command = "Start-Sleep $($seconds + 15); Get-NetRoute -InterfaceIndex 1 | Where-Object DestinationPrefix -like '*/1' | Remove-NetRoute -Confirm:`$false; Get-Process sing-box | Stop-Process -Force; & $Block off"
    $second = Start-Process powershell.exe "-NoProfile -Command $command" -WindowStyle Hidden -PassThru
    return @($first, $second)
}

# ---- Tor, sing-box ----
$Core = "$Lab\core"
function Get-Programs {
    # The same versions and checksums as download-deps.ps1 of 3.13. The checksum of the Tor bundle is the one in
    # Tor's own list sha256sums-signed-build.txt for this version, 3.13 has none.
    $tor = 'tor-expert-bundle-windows-x86_64-16.0.4.tar.gz'
    $a = Get-Checked @("https://dist.torproject.org/torbrowser/16.0.4/$tor", "https://archive.torproject.org/tor-package-archive/torbrowser/16.0.4/$tor") 'a604c095282582fb7a466a47c945715f0ea148cbe8bbfe71a070970c702dbbd9' "$Lab\get\tor.tar.gz"
    $b = Get-Checked @('https://github.com/SagerNet/sing-box/releases/download/v1.14.9/sing-box-1.14.9-windows-amd64.zip') '51fe912f6b357aca1863a747e9e521603c922fdc1557eecbef5f1271186c76f1' "$Lab\get\sing-box.zip"
    $base = 'https://raw.githubusercontent.com/center2055/OnionHop/421dba37d4f5e2db551aba89f824e7296e25fb44/android/app/src/main/assets/bridges'
    $c = Get-Checked @("$base/builtin.txt") '802475d1d5210ad800f17d262c9d831b724e7d043a927afe23eadc7a2d76ee87' "$Lab\get\builtin.txt"
    $d = Get-Checked @("$base/obfs4.txt") '6826dcc416ad2d3723c154bc663d3cbfbc5ddcd272fe6e1d53c2978939695c04' "$Lab\get\obfs4.txt"
    $e = Get-Checked @("$base/webtunnel.txt") '8ce3bf06c049942684f45b3784e2bda4d1cabe57b33e0b46eff109529fe0f248' "$Lab\get\webtunnel.txt"
    New-Item -ItemType Directory -Force $Core | Out-Null
    & "$env:SystemRoot\System32\tar.exe" -xf "$Lab\get\tor.tar.gz" -C $Core
    & "$env:SystemRoot\System32\tar.exe" -xf "$Lab\get\sing-box.zip" -C $Core --strip-components 1
    Say "programs: tor bundle=$a sing-box=$b bridges=$($c -and $d -and $e), tor.exe $(Test-Path "$Core\tor\tor.exe"), lyrebird $(Test-Path "$Core\tor\pluggable_transports\lyrebird.exe"), sing-box $(Test-Path "$Core\sing-box.exe")"
}

$Ports = @{ direct = 19051; obfs4 = 19052; webtunnel = 19053; snowflake = 19054 }
function Write-Torrc([string]$way) {
    $slash = $Lab -replace '\\', '/'
    New-Item -ItemType Directory -Force "$Lab\data\$way" | Out-Null
    $lines = @('ClientOnly 1', "SocksPort 127.0.0.1:$($Ports[$way])", "DataDirectory $slash/data/$way", "GeoIPFile $slash/core/data/geoip", "GeoIPv6File $slash/core/data/geoip6", "Log notice file $slash/logs/tor-$way.log")
    if ($way -ne 'direct') {
        $file = if ($way -eq 'snowflake') { 'builtin' } else { $way }
        $bridges = @(Get-Content "$Lab\get\$file.txt" | Where-Object { $_ -match "^$way " })
        if ($way -eq 'snowflake') { $bridges = @($bridges | Select-Object -First 2) } else { $bridges = @($bridges | Get-Random -Count 12) }
        $lines += 'UseBridges 1', "ClientTransportPlugin $way exec $slash/core/tor/pluggable_transports/lyrebird.exe"
        $lines += $bridges | ForEach-Object { "Bridge $_" }
    }
    [IO.File]::WriteAllLines("$Lab\data\$way.torrc", $lines)
}

# The names that the bridge programs look up themselves: fronts, brokers and helpers for calls. The list is never printed.
function Write-Names {
    $names = foreach ($file in Get-ChildItem "$Lab\data\*.torrc") {
        foreach ($line in Get-Content $file.FullName | Where-Object { $_ -match '^Bridge ' }) {
            [regex]::Matches($line, '(?:url|ampcache)=https?://([^/:\s,]+)') | ForEach-Object { $_.Groups[1].Value }
            [regex]::Matches($line, '(?:fronts?|servername|sni)=(\S+)') | ForEach-Object { $_.Groups[1].Value -split ',' }
            [regex]::Matches($line, 'stuns?:([^:,\s]+)') | ForEach-Object { $_.Groups[1].Value }
        }
    }
    $names = @($names | Where-Object { $_ -match '[a-zA-Z]' } | ForEach-Object { $_.ToLowerInvariant() } | Sort-Object -Unique)
    [IO.File]::WriteAllLines("$Lab\names.txt", [string[]]$names)
    Say "names that the bridge programs look up: $($names.Count)"
}

# Percent and seconds since the start of this Tor, from its own log. The log itself has addresses and is not published.
function Get-Bootstrap([string]$way) {
    $lines = @(Get-Content "$Lab\logs\tor-$way.log" -ErrorAction SilentlyContinue | Where-Object { $_ -match 'Bootstrapped (\d+)%' })
    if (-not $lines.Count) { return 0 }
    [void]($lines[-1] -match 'Bootstrapped (\d+)%')
    return [int]$Matches[1]
}

function Get-Luid([string]$name) {
    $adapter = Get-NetAdapter -Name $name -IncludeHidden -ErrorAction SilentlyContinue
    if ($adapter) { return "0x{0:x}" -f $adapter.NetLuid }
    return 'none'
}

# Starts the tunnel program with its final rules and waits until the adapter carries routes.
function Start-Tunnel([string]$strict, [string]$stack, [int]$epoch, [string]$routes = 'split', [string]$adapter = 'OnionHop', [string]$rules = '') {
    $config = "$Lab\tunnel-$epoch.json"
    Say (Run python.exe "`"$Source\singbox_config.py`" $config $Core $strict $stack $epoch $Lab\logs\sing-box-$epoch.log $adapter $routes $rules" 20).Text
    $check = Run "$Core\sing-box.exe" "check -c $config" 20
    if ($check.Code -ne 0) { Say "config refused: $($check.Text)" }
    Remove-Item "$Lab\logs\sing-box-$epoch.log" -ErrorAction SilentlyContinue
    $watch = [Diagnostics.Stopwatch]::StartNew()
    $script:Tunnel = Start-Process "$Core\sing-box.exe" "run -c $config -D $Lab\data" -WindowStyle Hidden -PassThru -RedirectStandardError "$Lab\logs\sing-box-$epoch.err"
    $ready = $false
    while ($watch.Elapsed.TotalSeconds -lt 40 -and -not $script:Tunnel.HasExited) {
        if ((Test-Path "$Lab\logs\sing-box-$epoch.log") -and (Select-String -Path "$Lab\logs\sing-box-$epoch.log" -Pattern 'sing-box started' -Quiet)) { $ready = $true; break }
        Start-Sleep -Milliseconds 100
    }
    Say "tunnel program (strict_route $strict, stack $stack$(if ($rules) { ", rules $rules" })): ready=$ready after $([int]$watch.ElapsedMilliseconds) ms, adapter $adapter $(Get-Luid $adapter)"
    if (-not $ready) { Get-Content "$Lab\logs\sing-box-$epoch.err", "$Lab\logs\sing-box-$epoch.log" -Tail 8 -ErrorAction SilentlyContinue | Write-Host }
    return $ready
}

# How often sing-box reported which kind of error. The text itself has names and addresses in it and is not printed.
function Show-TunnelLog([int]$epoch) {
    $file = "$Lab\logs\sing-box-$epoch.log"
    if (-not (Test-Path $file)) { return }
    Get-Content $file | Where-Object { $_ -cmatch '\b(ERROR|WARN|FATAL)\b' } | ForEach-Object {
        $part = if ($_ -match '\b(dns|router|connection|inbound/\w+|outbound/\w+): ') { $Matches[1] } else { 'other' }
        $kind = if ($_ -match 'deadline exceeded|timeout') { 'no answer in time' } elseif ($_ -match 'request rejected') { 'Tor has no way yet' } elseif ($_ -match 'refused') { 'refused' } elseif ($_ -match 'unreachable') { 'unreachable' } elseif ($_ -match 'closed|reset') { 'closed' } else { 'other' }
        $question = if ($_ -match ' IN (\w+)') { " ($($Matches[1]) question)" } else { '' }
        "$part`: $kind$question"
    } | Group-Object | Sort-Object Count -Descending | ForEach-Object { Write-Host "  sing-box $epoch`: $($_.Count) x $($_.Name)" }
}

# Which program went out by which outbound, from the log of the tunnel program. Only connections to the check page are counted.
function Get-Ways([int]$epoch) {
    $file = "$Lab\logs\sing-box-$epoch.log"
    $programs = @{}; $count = @{}
    if (-not (Test-Path $file)) { return $count }
    $reader = New-Object IO.StreamReader([IO.File]::Open($file, 'Open', 'Read', 'ReadWrite'))
    while ($null -ne ($line = $reader.ReadLine())) {
        if ($line -notmatch '\[(\d+) [^\]]*\] (.*)$') { continue }
        $id = $Matches[1]; $text = $Matches[2]
        if ($text -match 'found process path: .*\\([^\\]+)\.exe') { $programs[$id] = $Matches[1] }
        elseif ($text -match '^outbound/\w+\[([\w-]+)\]: outbound connection to check\.torproject\.org') {
            $out = $Matches[1]; $who = if ($programs.ContainsKey($id)) { $programs[$id] } else { 'program not found' }
            $count["$who by $out"] = 1 + $count["$who by $out"]
        }
    }
    $reader.Close()
    return $count
}
function Test-Ways([string]$when, [int]$epoch) {
    $count = Get-Ways $epoch
    $wrong = @($count.Keys | Where-Object { $_ -notmatch '^page-(\w+) by tor-\1$' })
    $text = ($count.GetEnumerator() | Sort-Object Name | ForEach-Object { "$($_.Name) $($_.Value)" }) -join ', '
    Case "Each page went through the Tor of its own way: $when" 'page-X only by tor-X, all four' $text ($count.Count -eq 4 -and -not $wrong.Count)
}

# ---- before and after ----
function Save-Filters([string]$name) { [void](Run netsh.exe "wfp show filters file=$Lab\logs\filters-$name.xml verbose=on" 90) }
function Get-FirewallRules {
    $key = Get-ItemProperty 'HKLM:\SYSTEM\CurrentControlSet\Services\SharedAccess\Parameters\FirewallPolicy\FirewallRules'
    $rules = @{}
    foreach ($property in $key.PSObject.Properties) { if ($property.Name -notlike 'PS*') { $rules[$property.Name] = [string]$property.Value } }
    return $rules
}
function Compare-FirewallRules($before, $after) {
    $came = @($after.Keys | Where-Object { -not $before.ContainsKey($_) } | ForEach-Object { if ($after[$_] -match 'Name=([^|]*)') { $Matches[1] } else { $_ } })
    $went = @($before.Keys | Where-Object { -not $after.ContainsKey($_) })
    $changed = @($before.Keys | Where-Object { $after.ContainsKey($_) -and $after[$_] -ne $before[$_] })
    return @{ Same = ($came.Count + $went.Count + $changed.Count) -eq 0; Came = $came; Went = $went; Changed = $changed; Text = "$($before.Count) rules before, $($after.Count) after, new $($came.Count), gone $($went.Count), changed $($changed.Count)" }
}
function Get-NetworkState {
    $lines = @(Get-NetRoute | ForEach-Object { "route $($_.ifIndex) $($_.DestinationPrefix) $($_.NextHop) $($_.RouteMetric) $($_.Protocol)" })
    $lines += Get-DnsClientServerAddress | ForEach-Object { "dns $($_.InterfaceAlias) $($_.AddressFamily) $($_.ServerAddresses -join ',')" }
    $lines += Get-NetAdapter -IncludeHidden | Where-Object Status -eq 'Up' | ForEach-Object { "adapter $($_.Name)" }
    $lines += Get-NetIPInterface | ForEach-Object { "interface $($_.ifIndex) $($_.AddressFamily) weak-send=$($_.WeakHostSend) forwarding=$($_.Forwarding)" }
    return @($lines | Sort-Object -Unique)
}
