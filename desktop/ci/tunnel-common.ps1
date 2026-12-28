# What the real runs of the tunnel on Windows have in common, for tunnel-real.ps1, tor-only-real.ps1 and machines-real.ps1:
#   . "$PSScriptRoot\tunnel-common.ps1"
# Whoever takes it has set $Helper, $Programs, $CommandLine, $Minutes and $Title. It only holds functions: whoever takes it
# has made sure before that this machine is thrown away afterwards.
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

$Desktop = Split-Path $PSScriptRoot
$Lab = 'C:\lab'
$Marks = "$Lab\marks.txt"
$Times = "$Lab\times.txt"
$Result = "$Desktop\artifacts\tunnel-real.txt"
$Cli = "$CommandLine\OnionHopV3.Cli.exe"
$TorCurl = "$Lab\tor\TorCurl.exe"
$DirectCurl = "$Lab\direct\DirectCurl.exe"
$Began = Get-Date
$script:Wrong = 0

# ---- words -------------------------------------------------------------------------------------------------------------
# These results are public. Only the addresses of the test itself may stand in them.
function Hide([string]$text) {
    $text = $text -replace '(?<![\d.])(?!(127|192\.0\.2|198\.51\.100|0\.0\.0|198\.1[89])\.)\d{1,3}(\.\d{1,3}){3}(?![\d.])', '[address]'
    return $text -replace '(?<![0-9A-Za-z:])(?!2001:db8|fdfe:dcba|::/0)([0-9a-fA-F]{0,4}:){2,}[0-9a-fA-F:.]*(%\w+)?', '[address]'
}
function Say([string]$text) {
    $line = '{0,5:F0} s  {1}' -f ((Get-Date) - $Began).TotalSeconds, (Hide $text)
    Write-Host $line
    Add-Content $Result $line -Encoding UTF8
}
function Check([string]$what, [bool]$isRight, [string]$seen = '') {
    if (-not $isRight) { $script:Wrong++ }
    Say "$(if ($isRight) { 'ok   ' } else { 'WRONG' }) $what$(if ($seen -and -not $isRight) { ": $seen" })"
}

# ---- the machine -------------------------------------------------------------------------------------------------------
function Machine { & "$PSScriptRoot\tunnel-machine.ps1" @args }
function Test-AsBefore([string]$after, [string]$butFor = '^$') {
    for ($try = 0; $try -lt 6; $try++) {
        $now = @(Machine state)
        $difference = @(Compare-Object $script:Before $now | Where-Object InputObject -NotMatch $butFor)
        if (-not $difference) { break }
        Start-Sleep -Seconds 2
    }
    Check "$after, everything is as before after $($try * 2) s or less" (-not $difference) (($difference | ForEach-Object { "$(if ($_.SideIndicator -eq '=>') { 'new' } else { 'gone' }) $($_.InputObject)" }) -join ', ')
}
# Its filters, its sign and its routes, as somebody else reads them.
function Get-Block { return @(Machine state | Where-Object { $_ -match '^(block |route (0\.0\.0\.0|128\.0\.0\.0)/1 )' }) }

# Else no IPv6 would ever leave this machine, whatever the tunnel does. Nobody is at the other end. Windows takes IPv4 first
# for all sites that have both, because this address is a local one.
function Add-IPv6 {
    $card = (Get-NetRoute -DestinationPrefix '0.0.0.0/0' | Sort-Object RouteMetric | Select-Object -First 1).ifIndex
    New-NetIPAddress -InterfaceIndex $card -IPAddress 'fd77:77::5' -PrefixLength 64 | Out-Null
    # Windows first looks whether another computer has it, and only then come its routes. They belong to the state before.
    for ($try = 0; $try -lt 30 -and -not (Get-NetRoute -DestinationPrefix 'fd77:77::5/128' -ErrorAction SilentlyContinue); $try++) { Start-Sleep -Seconds 1 }
    New-NetNeighbor -InterfaceIndex $card -IPAddress 'fe80::77' -LinkLayerAddress '02-00-00-00-00-77' -State Permanent | Out-Null
    New-NetRoute -InterfaceIndex $card -DestinationPrefix '::/0' -NextHop 'fe80::77' | Out-Null
    $script:HasIPv6 = $true
}

# Only the real adapters. That of the tunnel comes later and is not looked at.
function Start-Capture {
    $real = @(Get-NetAdapter | Where-Object { $_.Name -notlike 'vEthernet*' } | ForEach-Object MacAddress)
    $ids = @(& pktmon.exe list | ForEach-Object { if ($_ -match '^\s*(\d+)\s+([0-9A-F]{2}(-[0-9A-F]{2}){5})\s' -and $real -contains $Matches[2]) { $Matches[1] } })
    & pktmon.exe start --capture --comp @ids --pkt-size 700 --file-name "$Lab\wire.etl" --file-size 2048 | Out-Null
    Check "the capture runs on $($ids.Count) adapters" ($LASTEXITCODE -eq 0 -and $ids.Count -gt 0)
}
function Read-Capture {
    & pktmon.exe stop | Out-Null
    & pktmon.exe etl2pcap "$Lab\wire.etl" --out "$Lab\wire.pcapng" | Out-Null
    $cannot = @(if (-not $script:HasIPv6) { 'IPv6' })
    & python.exe "$PSScriptRoot\packets.py" "$Lab\wire.pcapng" $Marks $Times "$Lab\packets.txt" @cannot
    $lines = @(Get-Content "$Lab\packets.txt" -Encoding UTF8)
    $script:Wrong += @($lines | Where-Object { $_ -like 'WRONG*' }).Count
    $lines | ForEach-Object { Say $_ }
}

# ---- the programs of the test ------------------------------------------------------------------------------------------
function Get-Page([string]$program, [int]$tries = 5) {
    for ($try = 0; $try -lt $tries; $try++) {
        $text = & $program --silent --noproxy '*' --max-time $(if ($tries -eq 1) { 6 } else { 30 }) https://check.torproject.org/api/ip
        if ($LASTEXITCODE -eq 0 -and $text -match '"IsTor":(true|false)') { return $Matches[1] }
        Start-Sleep -Seconds 1
    }
    return 'no page'
}
function Add-Mark([string]$rule, [string]$what, [string]$address) {
    $number = @(Get-Content $Marks).Count + 1
    $word = if ($address) { $address -f $number } else { "onionhop${number}x$(Get-Random -Minimum 100000 -Maximum 999999)" }
    Add-Content $Marks "$rule $word $what" -Encoding UTF8
    return $word
}
function Send-Marks([string]$who, [string]$program, [string]$rule, [string]$ofNames = $rule) {
    & $program --silent --noproxy '*' --max-time 10 "https://$(Add-Mark $ofNames "the name of a site, $who").example.com/" | Out-Null
    & $program --silent --noproxy '*' --max-time 4 "http://$(Add-Mark $rule "an address, $who" '192.0.2.{0}')/" | Out-Null
    & $program --silent --noproxy '*' --max-time 4 "tftp://$(Add-Mark $rule "UDP, $who" '198.51.100.{0}')/file" | Out-Null
    & $program --silent --noproxy '*' --max-time 4 "http://[$(Add-Mark $rule "IPv6, $who" '2001:db8:77::{0:x}')]/" | Out-Null
}

# The program that never stops sending. From "in" on nothing of it may be on the network adapter, from "out" on it may.
function Set-Sender([string]$rule, [string]$what) { Add-Content $Times "$([DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()) $rule $what" -Encoding UTF8 }
function Start-Sender {
    Remove-Item "$Lab\no-more.txt" -ErrorAction SilentlyContinue
    Set-Sender 'out' 'before the first tunnel'
    $script:Sender = Start-Process powershell.exe "-NoProfile -ExecutionPolicy Bypass -File `"$PSScriptRoot\tunnel-sender.ps1`" $Lab\no-more.txt" -WindowStyle Hidden -PassThru
    Start-Sleep -Seconds 6
}
function Stop-Sender {
    Set-Content "$Lab\no-more.txt" ''
    if ($script:Sender -and -not $script:Sender.WaitForExit(10000)) { $script:Sender | Stop-Process -Force }
}

# ---- the command line --------------------------------------------------------------------------------------------------
# What it says goes into files, and what somebody would type comes from here.
function Start-Cli([string]$options, [string]$program = $Cli) {
    Remove-Item "$Lab\out.txt", "$Lab\err.txt" -ErrorAction SilentlyContinue
    $info = New-Object Diagnostics.ProcessStartInfo "$env:SystemRoot\System32\cmd.exe", "/c `"`"$program`" $options > $Lab\out.txt 2> $Lab\err.txt`""
    $info.UseShellExecute = $false
    $info.RedirectStandardInput = $true
    return [Diagnostics.Process]::Start($info)
}
function Get-Said { return (@(Get-Content "$Lab\out.txt", "$Lab\err.txt" -Encoding UTF8 -ErrorAction SilentlyContinue) -join "`n") }
function Wait-Said([string]$pattern, [int]$seconds) {
    for ($i = 0; $i -lt $seconds * 5; $i++) {
        if ((Get-Said) -match $pattern) { return $true }
        Start-Sleep -Milliseconds 200
    }
    return $false
}
function Show-Said([string]$why) {
    Say "What the command line said ${why}:"
    Get-Said | ForEach-Object { $_ -split "`n" } | Select-Object -Last 40 | ForEach-Object { Say "    $_" }
}
# From the block on nothing of a program in Tor may leave, so the sender is watched from here. An old block stands already.
function Connect-Cli([string]$what, [switch]$hasOldBlock) {
    $hold = Start-Cli 'connect --mode tun --smart off'
    if (-not $hasOldBlock) {
        Check 'the block stands before Tor starts' ((Wait-Said 'The block stands' 60) -and -not (Get-Process tor -ErrorAction SilentlyContinue))
        Set-Sender 'in' "$what, from the block on"
    }

    Check 'it connects' (Wait-Said 'Press Ctrl\+C' 240)
    return $hold
}
function Connect-Prompt([string]$what) {
    $prompt = Start-Cli ''
    $prompt.StandardInput.WriteLine('connect --mode tun --smart off')
    Check 'the block stands before Tor starts' ((Wait-Said 'The block stands: nothing reaches the internet past the tunnel' 60) -and -not (Get-Process tor -ErrorAction SilentlyContinue))
    Set-Sender 'in' "$what, from the block on"
    Check 'it connects, and says what the tunnel covers' (Wait-Said 'The tunnel leads all programs into Tor' 240)
    return $prompt
}
function Disconnect-Prompt($prompt) {
    Set-Sender 'out' 'disconnected at the prompt'
    $prompt.StandardInput.WriteLine('disconnect')
    Check 'it disconnects and lifts the block' ((Wait-Said '(?m)^Disconnected\.' 60) -and (Get-Said) -match 'The block is lifted')
    $prompt.StandardInput.WriteLine('quit')
    Test-Ends $prompt 0 'the prompt'
}
function Test-Ends($process, [int]$code, [string]$what, [int]$seconds = 90) {
    Check "$what ends with $code" ($process.WaitForExit($seconds * 1000) -and $process.ExitCode -eq $code) "$($process.ExitCode) $(Get-Said)"
}

# ---- begin and end -----------------------------------------------------------------------------------------------------
$OfTheMachine = 'Runner.Worker.exe', 'Runner.Listener.exe', 'hosted-compute-agent.exe', 'provjobd.exe', 'WindowsAzureGuestAgent.exe', 'WaAppAgent.exe', 'Contact.exe'
function Set-Choices([hashtable]$more = @{}) {
    New-Item -ItemType Directory -Force "$env:APPDATA\OnionHop-preview" | Out-Null
    $choices = @{ 'apps.rules' = @("direct path:$DirectCurl") + @($OfTheMachine | ForEach-Object { "direct name:$_" }) } + $more
    [IO.File]::WriteAllText("$env:APPDATA\OnionHop-preview\preferences.json", ($choices | ConvertTo-Json))
}

# The helper as the setup will install it, the programs of the test, and a clock that takes everything away when the time is
# up or when the machine has lost its contact.
function Install-Everything {
    # Else a mark stands before the first word that is sent to a program.
    [Console]::InputEncoding = New-Object Text.UTF8Encoding $false
    New-Item -ItemType Directory -Force (Split-Path $Result), $Lab, "$Lab\tor", "$Lab\direct", "$Lab\contact" | Out-Null
    Set-Content $Result @() -Encoding UTF8
    Set-Content $Marks 'never onionhop-not-there nothing, to see that the search works' -Encoding UTF8
    Set-Content $Times @() -Encoding UTF8
    foreach ($copy in $TorCurl, $DirectCurl, "$Lab\contact\Contact.exe") { Copy-Item "$env:SystemRoot\System32\curl.exe" $copy }
    & "$env:SystemRoot\System32\netsh.exe" advfirewall export "$Lab\firewall.wfw" | Out-Null
    $script:Clock = Start-Process powershell.exe "-NoProfile -ExecutionPolicy Bypass -File `"$PSScriptRoot\tunnel-machine.ps1`" clock $Minutes $Lab\clock.txt" -WindowStyle Hidden -PassThru

    $version = [Reflection.AssemblyName]::GetAssemblyName("$CommandLine\OnionHop.Tunnel.dll").Version.ToString(3)
    $core = "$env:ProgramFiles\OnionHop\core\$version"
    New-Item -ItemType Directory -Force $core | Out-Null
    Copy-Item "$Helper\OnionHopHelper.exe", "$Programs\vpn\sing-box.exe" $core
    Copy-Item "$Programs\tor" $CommandLine -Recurse -Force
    Set-Choices
}

# Never fails, because every failed run sends a mail: the result stands in artifacts/tunnel-real.txt and in the summary.
function Complete-Run {
    try {
        Say '== What went over the network adapter'
        Stop-Sender
        Read-Capture
        Check 'the clock did not have to put anything back' (-not (Test-Path "$Lab\clock.txt")) "$(Get-Content "$Lab\clock.txt" -ErrorAction SilentlyContinue)"
    } catch {
        Check 'the capture was read' $false $_.Exception.Message
    }

    # Whatever went wrong: a machine that stays cut off cannot even tell GitHub that it is done.
    $script:Clock | Stop-Process -Force -ErrorAction SilentlyContinue
    try { Machine 'put back' | Out-Null } catch { Check 'the machine was put back' $false $_.Exception.Message }
    $color = if ($script:Wrong) { "RED, $($script:Wrong) wrong" } else { 'GREEN' }
    Say $color
    if ($env:GITHUB_STEP_SUMMARY) { @("## $color, $Title", '```') + @(Get-Content $Result -Encoding UTF8) + '```' | Add-Content $env:GITHUB_STEP_SUMMARY -Encoding UTF8 }
}
