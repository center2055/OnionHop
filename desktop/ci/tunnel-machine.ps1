# What the real runs of the tunnel need from the machine of GitHub, for the scripts here and for RealTunnelBench.cs:
#   state             all that OnionHop has to leave as it was, one line each
#   hold <program>    this program gets nothing out any more, as if its network were gone
#   let go            it gets out again
#   other names       the network has another server for names from now on
#   old names         it has the first one again
#   damage <part>     somebody takes a part of the block away: the filters with this name, "all filters" or "a route"
#   take the block away
#                     all of it, without the helper
#   put back          everything goes, without any program of OnionHop, whatever has happened before
#   clock <minutes> <file>
#                     the same if a test hangs, or if the machine has lost its contact for five minutes. The file says why.
#                     Whoever starts it ends it.
param([Parameter(Mandatory)][string]$What, [string]$Program, [string]$File)
if ($env:ONIONHOP_DISPOSABLE_MACHINE -ne '1' -or $env:GITHUB_ACTIONS -ne 'true') { Write-Host 'This is not a machine that is thrown away. Nothing was done.'; exit 0 }
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
[Console]::OutputEncoding = New-Object Text.UTF8Encoding $false
$Netsh = "$env:SystemRoot\System32\netsh.exe"
$OfOnionHop = 'sing-box', 'OnionHopHelper', 'tor', 'lyrebird', 'conjure-client', 'OnionHopV3', 'OnionHopV3.Cli'

# Of FilterEngine.cs in the helper.
$Provider = '9f88b3f9-2025-4172-aee0-77e004b603fb'
$SubLayer = 'd1cb59f1-caac-4b22-a3a3-ecca980f43f1'

function Get-Card { return (Get-NetRoute -DestinationPrefix '0.0.0.0/0' | Where-Object InterfaceAlias -ne 'OnionHop' | Sort-Object RouteMetric | Select-Object -First 1).ifIndex }

# ---- the block ---------------------------------------------------------------------------------------------------------
function Get-Filters {
    $file = [IO.Path]::GetTempFileName()
    & $Netsh wfp show filters "file=$file" verbose=on | Out-Null
    $list = New-Object Xml.XmlDocument
    $list.Load($file)
    Remove-Item $file
    # Below other names there are the groups of the filters, with the same provider.
    $list.SelectNodes("//filters/item[providerKey='{$Provider}']") | ForEach-Object { [pscustomobject]@{ Name = $_.SelectSingleNode('displayData/name').InnerText; Key = [Guid]$_.SelectSingleNode('filterKey').InnerText } }
}
function Remove-Filters($filters, [switch]$withTheRest) {
    Add-Type -Namespace Lab -Name Filters -MemberDefinition @'
[DllImport("fwpuclnt.dll")] public static extern uint FwpmEngineOpen0(IntPtr server, uint service, IntPtr identity, IntPtr session, out IntPtr engine);
[DllImport("fwpuclnt.dll")] public static extern uint FwpmFilterDeleteByKey0(IntPtr engine, ref Guid key);
[DllImport("fwpuclnt.dll")] public static extern uint FwpmSubLayerDeleteByKey0(IntPtr engine, ref Guid key);
[DllImport("fwpuclnt.dll")] public static extern uint FwpmProviderDeleteByKey0(IntPtr engine, ref Guid key);
[DllImport("fwpuclnt.dll")] public static extern uint FwpmEngineClose0(IntPtr engine);
'@
    $engine = [IntPtr]::Zero
    $code = [Lab.Filters]::FwpmEngineOpen0([IntPtr]::Zero, 10, [IntPtr]::Zero, [IntPtr]::Zero, [ref]$engine)
    if ($code -ne 0) { throw "The filters cannot be opened: $code" }
    $gone = @($filters | Where-Object { [Guid]$key = $_.Key; [Lab.Filters]::FwpmFilterDeleteByKey0($engine, [ref]$key) -eq 0 }).Count
    if ($withTheRest) {
        [Guid]$key = $SubLayer; [Lab.Filters]::FwpmSubLayerDeleteByKey0($engine, [ref]$key) | Out-Null
        [Guid]$key = $Provider; [Lab.Filters]::FwpmProviderDeleteByKey0($engine, [ref]$key) | Out-Null
    }
    [Lab.Filters]::FwpmEngineClose0($engine) | Out-Null
    "$gone filters are gone"
}
function Get-SpareRoutes { Get-NetRoute -InterfaceIndex 1 | Where-Object DestinationPrefix -like '*/1' }
function Break-Block([string]$part) {
    switch ($part) {
        'all filters' { Remove-Filters @(Get-Filters) }
        'a route' { Get-SpareRoutes | Select-Object -First 1 | Remove-NetRoute -Confirm:$false; 'a route is gone' }
        'the sign' { Remove-Item 'HKLM:\SOFTWARE\OnionHopBlock'; 'the sign is gone' }
        default { Remove-Filters @(Get-Filters | Where-Object Name -eq "OnionHop: $part") }
    }
}

# ---- what has to be as before ------------------------------------------------------------------------------------------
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
    # Every rule with all that it says, also whether it is switched on. In front stands only the version that wrote it.
    $rules = Get-Item 'HKLM:\SYSTEM\CurrentControlSet\Services\SharedAccess\Parameters\FirewallPolicy\FirewallRules'
    $rules.Property | ForEach-Object { "firewall rule $_ $($rules.GetValue($_) -replace '^v[\d.]+\|')" }
    if (Get-Command Get-NetFirewallHyperVRule -ErrorAction SilentlyContinue) { Get-NetFirewallHyperVRule -PolicyStore ActiveStore | ForEach-Object { "firewall for machines $($_.Name) $($_.Enabled) $($_.Action)" } }

    $filters = @(Get-Filters).Count
    if ($filters) { "block of $filters filters" }
    $sign = Get-ItemProperty 'HKLM:\SOFTWARE\OnionHopBlock' -ErrorAction SilentlyContinue
    if ($sign) { "block sign, only apps $($sign.OnlyApps)" }
    if (Test-Path "$env:ProgramData\OnionHop\tor-only-mode.json") { 'file of the Tor-only mode' }

    Get-Process $OfOnionHop -ErrorAction SilentlyContinue | ForEach-Object { "program $($_.ProcessName)" }
    # The lock is empty and stays, so that the next helper finds out whether another one is at work.
    Get-ChildItem "$env:ProgramFiles\OnionHop\helper" -Recurse -File -Exclude helper.lock -ErrorAction SilentlyContinue | ForEach-Object { "file of the helper $($_.Name)" }
}

# ---- the way back and the clock ---------------------------------------------------------------------------------------------------------
# A program that is always set to direct. Only a machine that is cut off gets no answer there.
function Test-Contact {
    & C:\lab\contact\Contact.exe --silent --head --noproxy '*' --max-time 15 --output NUL https://github.com
    return $LASTEXITCODE -eq 0
}
function Remove-Block {
    $ErrorActionPreference = 'SilentlyContinue'
    Remove-Filters @(Get-Filters) -withTheRest
    Get-SpareRoutes | Remove-NetRoute -Confirm:$false -ErrorAction SilentlyContinue
    Remove-Item 'HKLM:\SOFTWARE\OnionHopBlock'
    Get-NetFirewallHyperVRule -PolicyStore ActiveStore | Where-Object Name -like 'OnionHop*' | Remove-NetFirewallHyperVRule
}
function Restore-Machine {
    $ErrorActionPreference = 'SilentlyContinue'
    # First, because each of these would put up again what is taken away here.
    Get-Process ($OfOnionHop + 'OnionHop.Tests') | Stop-Process -Force
    Start-Sleep -Seconds 1
    Remove-Block
    & $Netsh advfirewall import C:\lab\firewall.wfw
    Get-DnsClientNrptRule | Where-Object Comment -eq 'OnionHopV3-OnionDnsProxy' | Remove-DnsClientNrptRule -Force
    # An adapter without an address has no servers for names, and the command does not care for the preference above.
    Get-NetAdapter | Where-Object Name -ne 'OnionHop' | Set-DnsClientServerAddress -ResetServerAddresses -ErrorAction SilentlyContinue
    Set-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Internet Settings' ProxyEnable 0
}
function Wait-Clock([int]$minutes, [string]$file) {
    $ErrorActionPreference = 'SilentlyContinue'
    $end = (Get-Date).AddMinutes($minutes)
    $lastContact = Get-Date
    $why = 'The time was up.'
    while ((Get-Date) -lt $end) {
        if (Test-Contact) { $lastContact = Get-Date }
        elseif (((Get-Date) - $lastContact).TotalMinutes -gt 5) { $why = 'The machine had no contact for five minutes.'; break }
        Start-Sleep -Seconds 10
    }

    Restore-Machine
    Set-Content $file $why
}

switch ($What) {
    'state' { Get-State | Sort-Object }
    'hold' { & $Netsh advfirewall firewall add rule 'name=held by the test' dir=out action=block "program=$Program" }
    'let go' { & $Netsh advfirewall firewall delete rule 'name=held by the test' }
    'other names' { Set-DnsClientServerAddress -InterfaceIndex (Get-Card) -ServerAddresses '9.9.9.9', '149.112.112.112' }
    'old names' { Set-DnsClientServerAddress -InterfaceIndex (Get-Card) -ResetServerAddresses }
    'damage' { Break-Block $Program }
    'take the block away' { Remove-Block }
    'put back' { Restore-Machine }
    'clock' { Wait-Clock $Program $File }
    default { throw "Nobody knows what '$What' is." }
}
exit 0
