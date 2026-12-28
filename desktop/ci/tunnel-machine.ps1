# What the real runs of the tunnel need from the machine of GitHub, for tunnel-real.ps1, app-tunnel.ps1 and
# RealTunnelTests.cs:
#   state             all that OnionHop has to leave as it was, one line each
#   hold <program>    this program gets nothing out any more, as if its network were gone
#   let go            it gets out again
#   other names       the network has another server for names from now on
#   old names         it has the first one again
#   clock <minutes> <file>
#                     if a test hangs, or the machine has lost its contact, everything goes back all the same when the time
#                     is up, and the file says so. Whoever starts it ends it.
param([Parameter(Mandatory)][string]$What, [string]$Program, [string]$File)
if ($env:ONIONHOP_DISPOSABLE_MACHINE -ne '1' -or $env:GITHUB_ACTIONS -ne 'true') { Write-Host 'This is not a machine that is thrown away. Nothing was done.'; exit 0 }
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
[Console]::OutputEncoding = New-Object Text.UTF8Encoding $false
$Netsh = "$env:SystemRoot\System32\netsh.exe"
$OfOnionHop = 'sing-box', 'OnionHopHelper', 'tor', 'lyrebird', 'conjure-client', 'OnionHopV3', 'OnionHopV3.Cli'

function Get-Card { return (Get-NetRoute -DestinationPrefix '0.0.0.0/0' | Where-Object InterfaceAlias -ne 'OnionHop' | Sort-Object RouteMetric | Select-Object -First 1).ifIndex }

function Get-State {
    Get-NetRoute | ForEach-Object { "route $($_.DestinationPrefix) by $($_.NextHop) on $($_.InterfaceAlias), $($_.RouteMetric)" }
    Get-NetIPInterface | ForEach-Object { "interface $($_.InterfaceAlias) $($_.AddressFamily), metric $($_.InterfaceMetric), forwarding $($_.Forwarding)" }
    Get-NetAdapter -IncludeHidden | ForEach-Object { "adapter $($_.Name), $($_.Status)" }
    Get-DnsClientServerAddress | Where-Object ServerAddresses | ForEach-Object { "names from $($_.ServerAddresses -join ' ') on $($_.InterfaceAlias)" }
    Get-DnsClient | Where-Object ConnectionSpecificSuffix | ForEach-Object { "ending $($_.ConnectionSpecificSuffix) on $($_.InterfaceAlias)" }
    Get-DnsClientNrptRule | ForEach-Object { "rule for names $($_.Namespace) $($_.NameServers)" }

    $key = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Internet Settings'
    $proxy = Get-ItemProperty $key
    foreach ($name in 'ProxyEnable', 'ProxyServer', 'ProxyOverride', 'AutoConfigURL') { "proxy $name $($proxy.$name)" }
    foreach ($name in 'DefaultConnectionSettings', 'SavedLegacySettings') {
        # The second number counts the changes, so it is always another one.
        $bytes = (Get-ItemProperty "$key\Connections" -ErrorAction SilentlyContinue).$name
        if ($bytes) { "proxy $name $(($bytes[0..3] + $bytes[8..($bytes.Length - 1)] | ForEach-Object { $_.ToString('x2') }) -join '')" }
    }
    & $Netsh winhttp show proxy | Where-Object { $_.Trim() } | ForEach-Object { "proxy of services $($_.Trim())" }

    Get-NetFirewallProfile | ForEach-Object { "firewall $($_.Name) $($_.Enabled), out $($_.DefaultOutboundAction)" }
    & $Netsh advfirewall firewall show rule name=all | Where-Object { $_ -match '^Rule Name:\s+(.+)$' } | ForEach-Object { $Matches[1].Trim() } | Group-Object | ForEach-Object { "firewall rule $($_.Name), $($_.Count) times" }
    Get-Process $OfOnionHop -ErrorAction SilentlyContinue | ForEach-Object { "program $($_.ProcessName)" }
    # The lock is empty and stays, so that the next helper finds out whether another one is at work.
    Get-ChildItem "$env:ProgramFiles\OnionHop\helper" -Recurse -File -Exclude helper.lock -ErrorAction SilentlyContinue | ForEach-Object { "file of the helper $($_.Name)" }
}

function Wait-Clock([int]$minutes, [string]$file) {
    Start-Sleep -Seconds ($minutes * 60)
    $ErrorActionPreference = 'SilentlyContinue'
    Get-Process ($OfOnionHop + 'OnionHop.Tests') | Stop-Process -Force
    & $Netsh advfirewall firewall delete rule 'name=OnionHop tunnel'
    & $Netsh advfirewall firewall delete rule 'name=held by the test'
    Get-NetAdapter | Where-Object Name -ne 'OnionHop' | Set-DnsClientServerAddress -ResetServerAddresses
    Set-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Internet Settings' ProxyEnable 0
    Set-Content $file 'The time was up.'
}

switch ($What) {
    'state' { Get-State | Sort-Object }
    'hold' { & $Netsh advfirewall firewall add rule 'name=held by the test' dir=out action=block "program=$Program" }
    'let go' { & $Netsh advfirewall firewall delete rule 'name=held by the test' }
    'other names' { Set-DnsClientServerAddress -InterfaceIndex (Get-Card) -ServerAddresses '9.9.9.9', '149.112.112.112' }
    'old names' { Set-DnsClientServerAddress -InterfaceIndex (Get-Card) -ResetServerAddresses }
    'clock' { Wait-Clock $Program $File }
    default { throw "Nobody knows what '$What' is." }
}
exit 0
