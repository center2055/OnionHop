# The whole computer through the real Tor on a real Windows:
#   powershell -File ci/tunnel-real.ps1 <folder with the helper> <folder with the programs> <folder with the command line>
# It installs the helper as the setup will do it, uses the command line as people do, runs RealTunnelTests, and records what
# goes over the network adapter. So it runs only on machines of GitHub that are thrown away afterwards. The machine keeps
# its contact because its own programs are set to direct, and a clock takes everything away when the time is up.
# Never fails, because every failed run sends a mail: the result stands in artifacts/tunnel-real.txt and in the summary.
param([Parameter(Mandatory)][string]$Helper, [Parameter(Mandatory)][string]$Programs, [Parameter(Mandatory)][string]$CommandLine, [int]$Minutes = 36)
if ($env:ONIONHOP_DISPOSABLE_MACHINE -ne '1' -or $env:GITHUB_ACTIONS -ne 'true') { Write-Host 'This is not a machine that is thrown away. Nothing was done.'; exit 0 }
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

# Else no IPv6 would ever leave this machine, whatever the tunnel does. Nobody is at the other end. Windows takes IPv4 first
# for all sites that have both, because this address is a local one.
function Add-IPv6 {
    $card = (Get-NetRoute -DestinationPrefix '0.0.0.0/0' | Sort-Object RouteMetric | Select-Object -First 1).ifIndex
    New-NetIPAddress -InterfaceIndex $card -IPAddress 'fd77:77::5' -PrefixLength 64 | Out-Null
    New-NetNeighbor -InterfaceIndex $card -IPAddress 'fe80::77' -LinkLayerAddress '02-00-00-00-00-77' -State Permanent | Out-Null
    New-NetRoute -InterfaceIndex $card -DestinationPrefix '::/0' -NextHop 'fe80::77' | Out-Null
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
    & python.exe "$PSScriptRoot\packets.py" "$Lab\wire.pcapng" $Marks $Times "$Lab\packets.txt"
    $lines = @(Get-Content "$Lab\packets.txt" -Encoding UTF8)
    $script:Wrong += @($lines | Where-Object { $_ -like 'WRONG*' }).Count
    $lines | ForEach-Object { Say $_ }
}

# If a test hangs, or the machine has lost its contact, everything goes back all the same.
function Start-Clock {
    [IO.File]::WriteAllText("$Lab\clock.ps1", @"
Start-Sleep -Seconds $($Minutes * 60)
Get-Process OnionHopV3.Cli, OnionHop.Tests, OnionHopHelper, sing-box, tor, lyrebird -ErrorAction SilentlyContinue | Stop-Process -Force
& netsh.exe advfirewall firewall delete rule 'name=OnionHop tunnel'
& netsh.exe advfirewall firewall delete rule 'name=held by the test'
Get-NetAdapter | Where-Object Name -ne 'OnionHop' | Set-DnsClientServerAddress -ResetServerAddresses
Set-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Internet Settings' ProxyEnable 0
Set-Content '$Lab\clock.txt' 'The time was up.'
"@)
    return Start-Process powershell.exe "-NoProfile -ExecutionPolicy Bypass -File $Lab\clock.ps1" -WindowStyle Hidden -PassThru
}

# ---- the programs of the test ------------------------------------------------------------------------------------------
function Get-Page([string]$program) {
    for ($try = 0; $try -lt 5; $try++) {
        $text = & $program --silent --noproxy '*' --max-time 30 https://check.torproject.org/api/ip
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
function Send-Marks([string]$who, [string]$program, [string]$rule) {
    & $program --silent --noproxy '*' --max-time 10 "https://$(Add-Mark $rule "the name of a site, $who").example.com/" | Out-Null
    & $program --silent --noproxy '*' --max-time 4 "http://$(Add-Mark $rule "an address, $who" '192.0.2.{0}')/" | Out-Null
    & $program --silent --noproxy '*' --max-time 4 "tftp://$(Add-Mark $rule "UDP, $who" '198.51.100.{0}')/file" | Out-Null
    & $program --silent --noproxy '*' --max-time 4 "http://[$(Add-Mark $rule "IPv6, $who" '2001:db8:77::{0:x}')]/" | Out-Null
}

# ---- the command line --------------------------------------------------------------------------------------------------
# What it says goes into files, and what somebody would type comes from here.
function Start-Cli([string]$options) {
    Remove-Item "$Lab\out.txt", "$Lab\err.txt" -ErrorAction SilentlyContinue
    $info = New-Object Diagnostics.ProcessStartInfo "$env:SystemRoot\System32\cmd.exe", "/c `"`"$Cli`" $options > $Lab\out.txt 2> $Lab\err.txt`""
    $info.UseShellExecute = $false
    $info.RedirectStandardInput = $true
    return [Diagnostics.Process]::Start($info)
}
function Get-Said { return (@(Get-Content "$Lab\out.txt", "$Lab\err.txt" -Encoding UTF8 -ErrorAction SilentlyContinue) -join "`n") }
function Wait-Said([string]$pattern, [int]$seconds) {
    for ($i = 0; $i -lt $seconds * 2; $i++) {
        if ((Get-Said) -match $pattern) { return $true }
        Start-Sleep -Milliseconds 500
    }
    return $false
}
function Show-Said([string]$why) {
    Say "What the command line said ${why}:"
    Get-Said | ForEach-Object { $_ -split "`n" } | Select-Object -Last 40 | ForEach-Object { Say "    $_" }
}

function Test-CommandLine {
    Say '== The command line: connect --mode tun at the prompt'
    $prompt = Start-Cli ''
    $prompt.StandardInput.WriteLine('connect --mode tun --smart off')
    $isThere = Wait-Said 'The tunnel leads all programs into Tor' 240
    Check 'it connects, and says what the tunnel covers' $isThere
    if ($isThere) {
        Check 'a program that knows no proxy goes through Tor' ((Get-Page $TorCurl) -eq 'true')
        Check 'a program set to direct does not' ((Get-Page $DirectCurl) -eq 'false')
        Send-Marks 'a program in Tor, connected by the command line' $TorCurl 'never'
        $prompt.StandardInput.WriteLine('status')
        $prompt.StandardInput.WriteLine('newnym')
        Check 'a new route' (Wait-Said 'New connections take another route now' 60)
        Check 'then a page through Tor again' ((Get-Page $TorCurl) -eq 'true')
    }
    $prompt.StandardInput.WriteLine('disconnect')
    Check 'it disconnects' (Wait-Said '(?m)^Disconnected\.' 60)
    $prompt.StandardInput.WriteLine('quit')
    Check 'and ends with 0' ($prompt.WaitForExit(30000) -and $prompt.ExitCode -eq 0) "$($prompt.ExitCode)"
    Show-Said 'until then'
    Test-AsBefore 'after a disconnect'
    Check 'the same program is not in Tor any more' ((Get-Page $TorCurl) -eq 'false')

    Say '== The command line is killed while the tunnel stands'
    $hold = Start-Cli 'connect --mode tun --smart off'
    Check 'it connects' (Wait-Said 'Press Ctrl\+C' 240)
    Get-Process OnionHopV3.Cli | Stop-Process -Force
    $killed = Get-Date
    while ((Get-Process OnionHopHelper, sing-box -ErrorAction SilentlyContinue) -and ((Get-Date) - $killed).TotalSeconds -lt 30) { Start-Sleep -Milliseconds 200 }
    Check "the helper ends by itself within 5 s, it took $([Math]::Round(((Get-Date) - $killed).TotalSeconds, 1)) s" (((Get-Date) - $killed).TotalSeconds -le 6)
    Test-AsBefore 'after the end of the command line, but for the search for a proxy' 'proxy (DefaultConnection|SavedLegacy)Settings'
    $next = Start-Cli 'disconnect'
    Check 'the next start ends with 0' ($next.WaitForExit(30000) -and $next.ExitCode -eq 0) "$($next.ExitCode) $(Get-Said)"
    Test-AsBefore 'after the next start'

    Say '== The helper is killed while the tunnel stands'
    $hold = Start-Cli 'connect --mode tun --smart off'
    Check 'it connects' (Wait-Said 'Press Ctrl\+C' 240)
    Get-Process OnionHopHelper | Stop-Process -Force
    Check 'the command line ends with 1' ($hold.WaitForExit(60000) -and $hold.ExitCode -eq 1) "$($hold.ExitCode)"
    Check 'and says how to take away what is left' ((Get-Said) -match 'disconnect` takes it away')
    Show-Said 'after the end of the helper'
    $repair = Start-Cli 'disconnect'
    Check 'disconnect ends with 0' ($repair.WaitForExit(90000) -and $repair.ExitCode -eq 0) "$($repair.ExitCode) $(Get-Said)"
    Test-AsBefore 'after that disconnect'
}

# In a school or an office. Nothing may start before the answer is known.
function Test-WithoutRights {
    Say '== Somebody who is no administrator'
    $bytes = New-Object byte[] 18
    [Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($bytes)
    $password = ConvertTo-SecureString ('Aa1!' + [Convert]::ToBase64String($bytes)) -AsPlainText -Force
    New-LocalUser -Name 'normal' -Password $password | Out-Null
    Add-LocalGroupMember -SID 'S-1-5-32-545' -Member 'normal' -ErrorAction SilentlyContinue
    & icacls.exe $CommandLine /grant '*S-1-5-32-545:(OI)(CI)RX' /T /Q | Out-Null
    & icacls.exe $Lab /grant '*S-1-5-32-545:(OI)(CI)M' /T /Q | Out-Null
    [IO.File]::WriteAllLines("$Lab\normal.cmd", @('@echo off', "cd /d $Lab", "`"$Cli`" connect --mode tun > $Lab\out.txt 2> $Lab\err.txt", "> $Lab\code.txt echo %ERRORLEVEL%"))
    Remove-Item "$Lab\out.txt", "$Lab\err.txt" -ErrorAction SilentlyContinue
    $user = New-Object Management.Automation.PSCredential '.\normal', $password
    $process = Start-Process "$env:SystemRoot\System32\cmd.exe" "/c $Lab\normal.cmd" -Credential $user -LoadUserProfile -WorkingDirectory $Lab -WindowStyle Hidden -PassThru
    for ($i = 0; $i -lt 180 -and -not (Test-Path "$Lab\code.txt"); $i++) { Start-Sleep -Seconds 1 }
    if (-not (Test-Path "$Lab\code.txt")) { & taskkill.exe /PID $process.Id /T /F | Out-Null }
    $code = "$(Get-Content "$Lab\code.txt" -ErrorAction SilentlyContinue)".Trim()
    Check 'it ends with 1' ($code -eq '1') $code
    Check 'and says what to do' ((Get-Said) -match 'or use --mode proxy')
    Show-Said "after $i s"
    Test-AsBefore 'after that'
}

try {
    # Else a mark stands before the first word that is sent to a program.
    [Console]::InputEncoding = New-Object Text.UTF8Encoding $false
    New-Item -ItemType Directory -Force (Split-Path $Result), $Lab, "$Lab\tor", "$Lab\direct" | Out-Null
    Set-Content $Result @() -Encoding UTF8
    Set-Content $Marks 'never onionhop-not-there nothing, to see that the search works' -Encoding UTF8
    Set-Content $Times @() -Encoding UTF8
    $clock = Start-Clock

    # As the setup will do it.
    $version = [Reflection.AssemblyName]::GetAssemblyName("$Desktop\artifacts\bin\OnionHop.Tests\release\OnionHop.Tunnel.dll").Version.ToString(3)
    $core = "$env:ProgramFiles\OnionHop\core\$version"
    New-Item -ItemType Directory -Force $core | Out-Null
    Copy-Item "$Helper\OnionHopHelper.exe", "$Programs\vpn\sing-box.exe" $core
    Copy-Item "$Programs\tor" $CommandLine -Recurse -Force
    Copy-Item "$env:SystemRoot\System32\curl.exe" $TorCurl
    Copy-Item "$env:SystemRoot\System32\curl.exe" $DirectCurl
    $ofTheMachine = 'Runner.Worker.exe', 'Runner.Listener.exe', 'hosted-compute-agent.exe', 'provjobd.exe', 'WindowsAzureGuestAgent.exe', 'WaAppAgent.exe'
    New-Item -ItemType Directory -Force "$env:APPDATA\OnionHop-preview" | Out-Null
    [IO.File]::WriteAllText("$env:APPDATA\OnionHop-preview\preferences.json", (@{ 'apps.rules' = @("direct path:$DirectCurl") + @($ofTheMachine | ForEach-Object { "direct name:$_" }) } | ConvertTo-Json))

    Add-IPv6
    Start-Capture
    $script:Before = @(Machine state)
    Say "the state of the machine has $($script:Before.Count) lines"
    Say '== Without a tunnel, to see that the capture finds what goes out'
    Send-Marks 'a program without a tunnel' $TorCurl 'must'
    Test-AsBefore 'after nothing at all'
    Test-CommandLine
    Test-WithoutRights

    Say '== The tests'
    $env:ONIONHOP_REAL_TOR = $Programs
    $env:ONIONHOP_TUNNEL_LAB = $Lab
    foreach ($tests in '*RealTorTests.What_the_tunnel_asks_for*', '*RealTunnelTests*') {
        & "$Desktop\artifacts\bin\OnionHop.Tests\release\OnionHop.Tests.exe" -noLogo -noColor -showLiveOutput -method $tests | Where-Object { $_.Trim() } | ForEach-Object { Say $_ }
        Check "$tests is green" ($LASTEXITCODE -eq 0)
    }
    Test-AsBefore 'after the tests'
} catch {
    Check 'the script reached its end' $false "$($_.Exception.Message) $($_.InvocationInfo.PositionMessage)"
}

try {
    Say '== What went over the network adapter'
    Read-Capture
    Check 'the clock did not have to put anything back' (-not (Test-Path "$Lab\clock.txt"))
    $clock | Stop-Process -Force -ErrorAction SilentlyContinue
} catch {
    Check 'the capture was read' $false $_.Exception.Message
}

$color = if ($script:Wrong) { "RED, $($script:Wrong) wrong" } else { 'GREEN' }
Say $color
if ($env:GITHUB_STEP_SUMMARY) { @("## $color, the tunnel with the real Tor on Windows", '```') + @(Get-Content $Result -Encoding UTF8) + '```' | Add-Content $env:GITHUB_STEP_SUMMARY -Encoding UTF8 }
exit 0
