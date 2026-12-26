# Experiment E1 on Windows: names and rules inside the tunnel. Runs only on a throwaway machine.
# The outcome is out/result.md. It never ends with an error code: a failed case is a result.
param([string]$Part = 'a')
if ($env:ONIONHOP_DISPOSABLE_MACHINE -ne '1') { Write-Host 'This is not a throwaway machine. Nothing was done.'; exit 0 }
$ErrorActionPreference = 'Continue'
$ProgressPreference = 'SilentlyContinue'
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
$Here = $PSScriptRoot
$Out = Join-Path (Split-Path $Here) 'out'
$Lab = 'C:\lab'
New-Item -ItemType Directory -Force $Out, "$Out\logs", "$Out\configs", $Lab, "$Lab\work", "$Lab\configs", "$Lab\dl", "$Lab\srs" | Out-Null
$R = @{}; $K = @{}; $Apps = @{}
$Tokens = New-Object System.Collections.ArrayList
$Tunnels = New-Object System.Collections.ArrayList
$Rows = New-Object System.Collections.ArrayList
$BatchNo = 0; $TunnelNo = 0; $FakeTor = $null
$Notes = New-Object System.Collections.ArrayList
. "$Here\lib.ps1"
. "$Here\phases.ps1"
. "$Here\report.ps1"
[IO.File]::WriteAllText("$Out\result.md", "The script did not reach its end.`n")

try {
    # ---- set up ------------------------------------------------------------------------------------
    Say 'set up'
    # On ARM the adapter driver has to fit the system, so sing-box is the ARM build there. Tor has no ARM build and is translated.
    $Arm = [Runtime.InteropServices.RuntimeInformation]::OSArchitecture -eq 'Arm64'
    $sing = if ($Arm) { @('arm64', '6b7e7f617d02b80d62ea6c8feac940cfa476fd6c3006d75365caa38014a07d2d') } else { @('amd64', '51fe912f6b357aca1863a747e9e521603c922fdc1557eecbef5f1271186c76f1') }
    $downloads = @(
        @('sing-box.zip', "https://github.com/SagerNet/sing-box/releases/download/v1.14.9/sing-box-1.14.9-windows-$($sing[0]).zip", $sing[1]),
        @('tor.tar.gz', 'https://dist.torproject.org/torbrowser/16.0.4/tor-expert-bundle-windows-x86_64-16.0.4.tar.gz', 'a604c095282582fb7a466a47c945715f0ea148cbe8bbfe71a070970c702dbbd9'),
        @('geoip-de.srs', 'https://raw.githubusercontent.com/SagerNet/sing-geoip/rule-set/geoip-de.srs', $null),
        @('geosite-category-ads-all.srs', 'https://raw.githubusercontent.com/SagerNet/sing-geosite/rule-set/geosite-category-ads-all.srs', $null),
        @('geosite-github.srs', 'https://raw.githubusercontent.com/SagerNet/sing-geosite/rule-set/geosite-github.srs', $null)
    )
    $jobs = foreach ($d in $downloads) { Start-Hidden "$env:SystemRoot\System32\curl.exe" "-sSfL --retry 3 --max-time 120 -o `"$Lab\dl\$($d[0])`" $($d[1])" }
    $csc = "$env:SystemRoot\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
    if (-not (Test-Path $csc)) { $csc = "$env:SystemRoot\Microsoft.NET\FrameworkArm64\v4.0.30319\csc.exe" }
    & $csc /nologo /platform:$(if ($Arm) { 'anycpu' } else { 'x64' }) /optimize+ "/out:$Lab\probe.exe" "$Here\probe.cs" | Out-Host
    $u = [string][char]0xFC
    $places = @{
        tor = "$Lab\Tor App $u\TorApp.exe"; direct = "$Lab\direct\DirectApp.exe"; blocked = "$Lab\Blocked App\BlockedApp.exe"
        folder = "$Lab\Folder App\bin\HelperInside.exe"; named = "$Lab\elsewhere\NamedApp.exe"
        other = "$Lab\other\OtherApp.exe"; engine = "$Lab\engine\pluggable_transports\lyrebird-lab.exe"
        faketor = "$Lab\engine\faketor.exe"; watchdog = "$Lab\tools\watchdog.exe"
    }
    foreach ($k1 in $places.Keys) {
        New-Item -ItemType Directory -Force (Split-Path $places[$k1]) | Out-Null
        Copy-Item "$Lab\probe.exe" $places[$k1]
        $Apps[$k1] = $places[$k1]
    }
    New-Item -ItemType Directory -Force "$Lab\curl", "$Lab\tor" | Out-Null
    Copy-Item "$env:SystemRoot\System32\curl.exe" "$Lab\curl\DirectCurl.exe"
    Copy-Item "$env:SystemRoot\System32\curl.exe" "$Lab\curl\TorCurl.exe"
    foreach ($j in $jobs) { [void]$j.WaitForExit(130000) }
    $bad = $false
    foreach ($d in $downloads) {
        $f = "$Lab\dl\$($d[0])"
        $h = if (Test-Path $f) { (Get-FileHash $f -Algorithm SHA256).Hash.ToLowerInvariant() } else { 'missing' }
        if ($d[2] -and $h -ne $d[2]) { Say "WRONG SHA-256 of $($d[0]): $h"; $bad = $true }
        if (-not $d[2]) { Copy-Item $f "$Lab\srs\" -ErrorAction SilentlyContinue }
    }
    if ($bad) { throw 'a download is not the expected file' }
    Expand-Archive "$Lab\dl\sing-box.zip" "$Lab\sb" -Force
    New-Item -ItemType Directory -Force "$Lab\vpn" | Out-Null
    Copy-Item (Get-ChildItem "$Lab\sb" -Recurse -Filter sing-box.exe | Select-Object -First 1).FullName "$Lab\vpn\sing-box.exe"
    $SingBox = "$Lab\vpn\sing-box.exe"
    & "$env:SystemRoot\System32\tar.exe" -xzf "$Lab\dl\tor.tar.gz" -C "$Lab\tor"
    $TorExe = "$Lab\tor\tor\tor.exe"
    $Lyrebird = "$Lab\tor\tor\pluggable_transports\lyrebird.exe"
    # every host name in the lines of the real bridges: the server, fronts, the cache, the STUN servers
    $EngineNames = @(([IO.File]::ReadAllText("$Lab\tor\tor\pluggable_transports\pt_config.json") | ConvertFrom-Json).bridges.snowflake | ForEach-Object {
            [regex]::Matches($_, '(?:url|ampcache)=https?://([^/:\s]+)') | ForEach-Object { $_.Groups[1].Value }
            [regex]::Matches($_, 'fronts?=(\S+)') | ForEach-Object { $_.Groups[1].Value -split ',' }
            [regex]::Matches($_, 'stuns?:([^:,\s]+)') | ForEach-Object { $_.Groups[1].Value } } | Where-Object { $_ -match '^[A-Za-z0-9._-]+$' } | Sort-Object -Unique)
    [void]$Notes.Add("host names in the lines of the real bridges: $($EngineNames.Count)")
    [void]$Notes.Add("sing-box folder holds: $((Get-ChildItem "$Lab\vpn").Name -join ', ') (no wintun.dll beside it)")

    # ---- the machine -------------------------------------------------------------------------------
    $route = Get-NetRoute -DestinationPrefix '0.0.0.0/0' | Sort-Object { $_.RouteMetric + $_.InterfaceMetric } | Select-Object -First 1
    $IfIndex = $route.ifIndex
    $ipInfo = Get-NetIPAddress -InterfaceIndex $IfIndex -AddressFamily IPv4 | Select-Object -First 1
    $RealIp = $ipInfo.IPAddress
    $NetDns = @((Get-DnsClientServerAddress -InterfaceIndex $IfIndex -AddressFamily IPv4).ServerAddresses)[0]
    $Suffix = (Get-DnsClient -InterfaceIndex $IfIndex).ConnectionSpecificSuffix
    $ownRoute = @(Get-NetRoute -InterfaceIndex $IfIndex -AddressFamily IPv4 | Where-Object { $_.DestinationPrefix -eq "$NetDns/32" }).Count -gt 0
    $adapters = Get-NetAdapter | ForEach-Object { "$($_.Name) [$($_.InterfaceDescription)] $($_.Status)" }
    $withDns = Get-DnsClientServerAddress -AddressFamily IPv4 | Where-Object { $_.ServerAddresses.Count } | ForEach-Object { "$($_.InterfaceAlias): $($_.ServerAddresses.Count) server(s)" }
    $os = Get-CimInstance Win32_OperatingSystem
    [void]$Notes.Add("Windows: $($os.Caption) $($os.Version), adapters: $($adapters -join '; ')")
    [void]$Notes.Add("adapters with a DNS server: $($withDns -join '; '); the network's DNS server has a route of its own on the real adapter: $ownRoute; attached network /$($ipInfo.PrefixLength); search domain present: $([bool]$Suffix)")
    # The programs that keep this machine connected to GitHub: they must go direct, by path.
    $owners = @(Get-NetTCPConnection -State Established -ErrorAction SilentlyContinue | Where-Object { $_.RemoteAddress -notmatch '^(127\.|::1)' } | Select-Object -ExpandProperty OwningProcess -Unique)
    $runner = @(Get-Process | Where-Object { $_.Path -and ($_.Id -in $owners -or $_.Name -like 'Runner.*' -or $_.Name -match 'provisioner|provjob|hosted-compute|WaAppAgent|GuestAgent') } | ForEach-Object { $_.Path } |
        Where-Object { $_ -notlike "$env:SystemRoot\System32\*" } | Sort-Object -Unique)
    [void]$Notes.Add("programs of the test machine that go direct: $(@($runner | ForEach-Object { Split-Path $_ -Leaf }) -join ', ')")
    # the attached network cut in two halves, plus the own route of the DNS server (for the case 'lan-routed')
    $net = ($RealIp -split '\.')
    $bits = [int]$ipInfo.PrefixLength
    $num = [uint32]0; foreach ($o in $net) { $num = [uint32]($num * 256 + [int]$o) }
    $mask = [uint32]([Math]::Pow(2, 32) - [Math]::Pow(2, 32 - $bits))
    $base = [uint32]($num -band $mask)
    $half = [uint32]($base + [Math]::Pow(2, 31 - $bits))
    function Dot([uint32]$n) { return ((24, 16, 8, 0 | ForEach-Object { [Math]::Floor($n / [Math]::Pow(2, $_)) % 256 }) -join '.') }
    $lan = @("$(Dot $base)/$($bits + 1)", "$(Dot $half)/$($bits + 1)", "$NetDns/32")
    $CountryIp = '193.99.144.80'; $RangeIp = '1.0.0.1'
    $Apps['torshort'] = Get-ShortPath $Apps.tor; $Apps['blockedshort'] = Get-ShortPath $Apps.blocked
    $envFile = @{
        apps = @{ tor = @($Apps.tor, $Apps.torshort, "$Lab\curl\TorCurl.exe"); direct = @($Apps.direct, "$Lab\curl\DirectCurl.exe"); blocked = @($Apps.blocked, $Apps.blockedshort)
            folder = @('(?i)^' + [regex]::Escape("$Lab\Folder App\")); name = @('NamedApp.exe') }
        engine = @($Apps.engine, $Apps.faketor, $TorExe, $Lyrebird); runner = $runner; srs = "$Lab\srs"; suffix = $Suffix
        countryIp = $CountryIp; rangeIp = $RangeIp; lanRoutes = $lan
    }
    [IO.File]::WriteAllText("$Lab\env.json", ($envFile | ConvertTo-Json -Depth 5), (New-Object Text.UTF8Encoding $false))
    & python "$Here\configs.py" "$Lab\env.json" "$Lab\configs" 2>&1 | Out-Host
    foreach ($c in Get-ChildItem "$Lab\configs\*.json") {
        $e = & $SingBox check --disable-color -c $c.FullName 2>&1
        if ($LASTEXITCODE -ne 0) { Say "sing-box refuses $($c.Name): $e" }
        $clean = [IO.File]::ReadAllText($c.FullName, [Text.Encoding]::UTF8)
        if ($Suffix) { $clean = $clean.Replace($Suffix, 'network.example') }
        [IO.File]::WriteAllText("$Out\configs\$($c.Name)", $clean, (New-Object Text.UTF8Encoding $false))
    }
    [void]$Notes.Add("$CountryIp is in the list geoip-de: $([bool](& $SingBox rule-set match -f binary "$Lab\srs\geoip-de.srs" $CountryIp 2>&1 | Select-String 'match rules'))")

    # ---- capture on the real adapters --------------------------------------------------------------
    & pktmon stop 2>&1 | Out-Null
    & pktmon filter remove 2>&1 | Out-Null
    & pktmon start --capture --comp nics --pkt-size 0 --file-size 1024 --file-name "$Lab\work\cap.etl" 2>&1 | Out-Host
    Start-Sleep -Milliseconds 700
    $CaptureFrom = Epoch

    Invoke-Phases
}
catch { Say "STOPPED: $($_.Exception.Message) at $($_.InvocationInfo.PositionMessage)"; [void]$Notes.Add("the script stopped early: $($_.Exception.Message)") }
finally {
    Say 'cleaning up'
    $CaptureTo = Epoch
    Get-Process -Name 'sing-box' -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
    Stop-FakeTor
    Get-Process -Name 'tor', 'lyrebird' -ErrorAction SilentlyContinue | Where-Object { $_.Path -like "$Lab\*" } | Stop-Process -Force -ErrorAction SilentlyContinue
    Get-DnsClientNrptRule -ErrorAction SilentlyContinue | Remove-DnsClientNrptRule -Force -ErrorAction SilentlyContinue
    if ($FirewallBefore) { foreach ($f in $FirewallBefore) { Set-NetFirewallProfile -Name $f.Name -Enabled $f.Enabled -ErrorAction SilentlyContinue } }
    if ($IfIndex) { Set-DnsClientServerAddress -InterfaceIndex $IfIndex -ResetServerAddresses -ErrorAction SilentlyContinue }
    Set-NetIPv4Protocol -DeadGatewayDetection Enabled -ErrorAction SilentlyContinue; Set-NetIPv6Protocol -DeadGatewayDetection Enabled -ErrorAction SilentlyContinue
    & pktmon stop 2>&1 | Out-Null
}

try {
    Say 'reading the capture'
    & pktmon etl2pcap "$Lab\work\cap.etl" --out "$Lab\work\cap.pcapng" 2>&1 | Out-Host
    [IO.File]::WriteAllText("$Lab\work\want.json", (@{ tokens = @($Tokens); addresses = @($CountryIp, $RangeIp, '192.53.103.108', '10.77.0.53', '9.9.9.9', '2606:4700:4700::1111') } | ConvertTo-Json), (New-Object Text.UTF8Encoding $false))
    & python "$Here\capture.py" "$Lab\work\cap.pcapng" "$Lab\work\want.json" "$Out\capture.json" 2>&1 | Out-Host
    $Capture = [IO.File]::ReadAllText("$Out\capture.json") | ConvertFrom-Json
    $TorLog = @(); if (Test-Path "$Lab\work\tor.jsonl") { $TorLog = @(Get-Content "$Lab\work\tor.jsonl" | ForEach-Object { $_ | ConvertFrom-Json }); Copy-Item "$Lab\work\tor.jsonl" $Out }
    Write-Report
}
catch { Say "the report failed: $($_.Exception.Message) at $($_.InvocationInfo.PositionMessage)" }
($R | ConvertTo-Json -Depth 6) | Out-File "$Out\raw.json" -Encoding utf8
($K | ConvertTo-Json) | Out-File "$Out\names.json" -Encoding utf8
($Tunnels | Select-Object config, iface, started, startMs, readyMs, how, stopMs, goneMs, from, to | ConvertTo-Json) | Out-File "$Out\tunnels.json" -Encoding utf8
Say 'done'
exit 0
