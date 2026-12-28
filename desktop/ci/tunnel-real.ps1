# The whole computer and some apps through the real Tor on a real Windows, with the block:
#   powershell -File ci/tunnel-real.ps1 <folder with the helper> <folder with the programs> <folder with the command line>
# It installs the helper as the setup will do it, uses the command line as people do, runs RealTunnelTests and
# RealBlockTests, and records what goes over the network adapter. So it runs only on machines of GitHub that are thrown away
# afterwards. The machine keeps its contact because its own programs are set to direct. While the tunnel program is away the block closes them too, so a
# clock takes everything away when the time is up, or when the machine is cut off for too long.
# Never fails, because every failed run sends a mail: the result stands in artifacts/tunnel-real.txt and in the summary.
param([Parameter(Mandatory)][string]$Helper, [Parameter(Mandatory)][string]$Programs, [Parameter(Mandatory)][string]$CommandLine, [int]$Minutes = 45)
if ($env:ONIONHOP_DISPOSABLE_MACHINE -ne '1' -or $env:GITHUB_ACTIONS -ne 'true') { Write-Host 'This is not a machine that is thrown away. Nothing was done.'; exit 0 }
$Title = 'the tunnel and the block with the real Tor on Windows'
. "$PSScriptRoot\tunnel-common.ps1"

# The block is all that keeps this computer closed now: nothing of a program in Tor leaves, and nothing of one that is set
# to direct either, because the program that would carry it is gone.
function Test-Closed([string]$after) {
    $block = @(Get-Block)
    Check "$after, the block stands with its filters, its sign and its routes" (@($block -match '^block of').Count -eq 1 -and @($block -match '^block sign, only apps 0').Count -eq 1 -and @($block -match '^route').Count -eq 2) ($block -join ', ')
    Check "$after, no program gets a page" ((Get-Page $TorCurl 1) -eq 'no page' -and (Get-Page $DirectCurl 1) -eq 'no page')
    Send-Marks "a program in Tor, $after" $TorCurl 'never'
    Send-Marks "a program set to direct, $after" $DirectCurl 'never'
}

function Test-CommandLine {
    Say '== The command line: connect --mode tun at the prompt'
    $prompt = Connect-Prompt 'the command line connects'
    Check 'and what the block does' (Wait-Said 'Nothing reaches the internet past the tunnel, also while it is away or after a failure' 5)
    Check 'a program that knows no proxy goes through Tor' ((Get-Page $TorCurl) -eq 'true')
    Check 'a program set to direct does not' ((Get-Page $DirectCurl) -eq 'false')
    Send-Marks 'a program in Tor, connected by the command line' $TorCurl 'never'
    Send-Marks 'a program set to direct, behind the block' $DirectCurl 'must'
    $prompt.StandardInput.WriteLine('status')
    Check 'the status has the block' (Wait-Said '(?m)^  Block       : on' 10)
    $prompt.StandardInput.WriteLine('newnym')
    Check 'a new route' (Wait-Said 'New connections take another route now' 60)
    Check 'then a page through Tor again' ((Get-Page $TorCurl) -eq 'true')
    Disconnect-Prompt $prompt
    Show-Said 'until then'
    Test-AsBefore 'after a disconnect'
    Check 'the same program is not in Tor any more' ((Get-Page $TorCurl) -eq 'false')

    Say '== The command line is killed while the tunnel stands'
    $hold = Connect-Cli 'to be killed'
    Get-Process OnionHopV3.Cli | Stop-Process -Force
    $killed = Get-Date
    while ((Get-Process OnionHopHelper, sing-box -ErrorAction SilentlyContinue) -and ((Get-Date) - $killed).TotalSeconds -lt 30) { Start-Sleep -Milliseconds 200 }
    Check "the helper ends by itself within 5 s, it took $([Math]::Round(((Get-Date) - $killed).TotalSeconds, 1)) s" (((Get-Date) - $killed).TotalSeconds -le 6)
    Test-Closed 'after the end of the command line'
    $code = Start-AsNormal 'disconnect'
    Check 'somebody who is no administrator hears of the block, and cannot lift it' ($code -eq '1' -and (Get-Said) -match 'A block or a part of a tunnel is still on this computer' -and @(Get-Block).Count -eq 4) "$code $(Get-Said)"
    Set-Sender 'out' 'the next start lifts the block'
    Test-Ends (Start-Cli 'disconnect') 0 'the next start'
    Test-AsBefore 'after the next start'

    Say '== The helper is killed while the tunnel stands'
    $hold = Connect-Cli 'its helper to be killed'
    Get-Process OnionHopHelper | Stop-Process -Force
    Test-Ends $hold 1 'the command line'
    Check 'it says that the block stays and how to lift it' ((Get-Said) -match 'The block stays, so that nothing gets out past Tor by surprise. This computer has no internet. The command disconnect lifts it')
    Show-Said 'after the end of the helper'
    Test-Closed 'after the end of the helper'

    # The next connect takes the block that is there, so there is no moment without one.
    $hold = Connect-Cli 'over an old block' -hasOldBlock
    Check 'a program goes through Tor again' ((Get-Page $TorCurl) -eq 'true')
    Get-Process OnionHopHelper | Stop-Process -Force
    Test-Ends $hold 1 'the command line'
    Set-Sender 'out' 'the command disconnect lifts the block'
    Test-Ends (Start-Cli 'disconnect') 0 'disconnect'
    Test-AsBefore 'after that disconnect'
}

# In a school or an office.
function Add-NormalUser {
    $bytes = New-Object byte[] 18
    [Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($bytes)
    $password = ConvertTo-SecureString ('Aa1!' + [Convert]::ToBase64String($bytes)) -AsPlainText -Force
    New-LocalUser -Name 'normal' -Password $password | Out-Null
    Add-LocalGroupMember -SID 'S-1-5-32-545' -Member 'normal' -ErrorAction SilentlyContinue
    & icacls.exe $CommandLine /grant '*S-1-5-32-545:(OI)(CI)RX' /T /Q | Out-Null
    & icacls.exe $Lab /grant '*S-1-5-32-545:(OI)(CI)M' /T /Q | Out-Null
    $script:Normal = New-Object Management.Automation.PSCredential '.\normal', $password
}
function Start-AsNormal([string]$options) {
    [IO.File]::WriteAllLines("$Lab\normal.cmd", @('@echo off', "cd /d $Lab", "`"$Cli`" $options > $Lab\out.txt 2> $Lab\err.txt", "> $Lab\code.txt echo %ERRORLEVEL%"))
    Remove-Item "$Lab\out.txt", "$Lab\err.txt", "$Lab\code.txt" -ErrorAction SilentlyContinue
    $process = Start-Process "$env:SystemRoot\System32\cmd.exe" "/c $Lab\normal.cmd" -Credential $script:Normal -LoadUserProfile -WorkingDirectory $Lab -WindowStyle Hidden -PassThru
    for ($i = 0; $i -lt 180 -and -not (Test-Path "$Lab\code.txt"); $i++) { Start-Sleep -Seconds 1 }
    if (-not (Test-Path "$Lab\code.txt")) { & taskkill.exe /PID $process.Id /T /F | Out-Null }
    return "$(Get-Content "$Lab\code.txt" -ErrorAction SilentlyContinue)".Trim()
}

# Nothing may start before the answer is known.
function Test-WithoutRights {
    Say '== Somebody who is no administrator'
    $code = Start-AsNormal 'connect --mode tun'
    Check 'it ends with 1' ($code -eq '1') $code
    Check 'and says what to do' ((Get-Said) -match 'or use --mode proxy')
    Show-Said 'then'
    Test-AsBefore 'after that'
}

try {
    Install-Everything
    Add-NormalUser
    Add-IPv6
    Start-Capture
    $script:Before = @(Machine state)
    Say "the state of the machine has $($script:Before.Count) lines"
    Say '== Without a tunnel, to see that the capture finds what goes out'
    Send-Marks 'a program without a tunnel' $TorCurl 'must'
    Test-AsBefore 'after nothing at all'
    Start-Sender
    if (-not $env:LAB_ONLY) { Test-CommandLine; Test-WithoutRights }
    Stop-Sender

    Say '== The tests'
    $env:ONIONHOP_REAL_TOR = $Programs
    $env:ONIONHOP_TUNNEL_LAB = $Lab
    foreach ($tests in $(if ($env:LAB_ONLY) { $env:LAB_ONLY } else { '*RealTorTests.What_the_tunnel_asks_for*', '*RealTunnelTests*', '*RealBlockTests*' })) {
        & "$Desktop\artifacts\bin\OnionHop.Tests\release\OnionHop.Tests.exe" -noLogo -noColor -showLiveOutput -method $tests | Where-Object { $_.Trim() } | ForEach-Object { Say $_ }
        Check "$tests is green" ($LASTEXITCODE -eq 0)
    }
    Test-AsBefore 'after the tests'
} catch {
    Check 'the script reached its end' $false "$($_.Exception.Message) $($_.InvocationInfo.PositionMessage)"
}

Complete-Run
exit 0
