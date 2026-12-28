# Tor-only mode on a real Windows firewall, together with OnionHop 3.13, and what the uninstaller calls:
#   powershell -File ci/tor-only-real.ps1 <helper> <programs> <command line> <window> <folder with the command line of 3.13>
# 3.13 switches it on and V4 off, and the other way round. Every rule of the firewall is compared before and after, with all
# that it says. It runs only on machines of GitHub that are thrown away afterwards, and it never fails, because every failed
# run sends a mail: the result stands in artifacts/tunnel-real.txt and in the summary.
param([Parameter(Mandatory)][string]$Helper, [Parameter(Mandatory)][string]$Programs, [Parameter(Mandatory)][string]$CommandLine, [Parameter(Mandatory)][string]$Window, [Parameter(Mandatory)][string]$Old, [int]$Minutes = 25)
if ($env:ONIONHOP_DISPOSABLE_MACHINE -ne '1' -or $env:GITHUB_ACTIONS -ne 'true') { Write-Host 'This is not a machine that is thrown away. Nothing was done.'; exit 0 }
$Title = 'Tor-only mode of 3.13 and V4 on Windows'
. "$PSScriptRoot\tunnel-common.ps1"

$OldCli = Get-ChildItem $Old -Recurse -Filter OnionHopV3.Cli.exe -ErrorAction SilentlyContinue | Select-Object -First 1 -ExpandProperty FullName
$OfTheRunner = 'CI runner (test only)'

# The mode switches off every exception of others, and the service of the machine has one of them. Added afterwards, so the
# mode does not know it.
function Add-Contact {
    $names = $OfTheMachine -replace '\.exe$' -join '|'
    $paths = @(Get-Process | Where-Object { $_.Path -and $_.ProcessName -match "^($names)$" } | ForEach-Object Path | Sort-Object -Unique) + "$Lab\contact\Contact.exe"
    foreach ($path in $paths) { New-NetFirewallRule -Group $OfTheRunner -DisplayName "CI runner: $(Split-Path $path -Leaf)" -Direction Outbound -Action Allow -Program $path | Out-Null }
}
function Remove-Contact { Get-NetFirewallRule -Group $OfTheRunner -ErrorAction SilentlyContinue | Remove-NetFirewallRule }

function Invoke-Mode([string]$program, [string]$word, [string]$who) {
    Test-Ends (Start-Cli "tor-only $word" $program) 0 "tor-only $word of $who"
    if ($word -eq 'on') { Add-Contact }
}
function Test-Mode([string]$program, [bool]$isOn, [string]$who) {
    Test-Ends (Start-Cli 'tor-only status' $program) 0 "tor-only status of $who"
    Check "$who says that it is $(if ($isOn) { 'on' } else { 'off' })" ((Get-Said) -match "Tor-only mode is $(if ($isOn) { 'ON' } else { 'OFF' })") (Get-Said)
}
function Test-OnlyTor([string]$when) {
    $rules = @(Get-NetFirewallRule -Group 'OnionHop Tor-only mode' -ErrorAction SilentlyContinue | ForEach-Object DisplayName)
    Say "      its rules ${when}: $($rules -join ', ')"
    Check "${when}, tor.exe has a rule, and no rule has a short path" (($rules -match 'tor\.exe').Count -gt 0 -and -not ($rules -match '~'))
    $others = @(Get-NetFirewallRule -PolicyStore PersistentStore -Direction Outbound -Action Allow -Enabled True | Where-Object { $_.Group -ne 'OnionHop Tor-only mode' -and $_.Group -ne $OfTheRunner })
    Check "${when}, no exception of another program is left" ($others.Count -eq 0) (($others | ForEach-Object DisplayName) -join ', ')
    Check "${when}, no other program gets a page" ((Get-Page $TorCurl 1) -eq 'no page' -and (Get-Page $DirectCurl 1) -eq 'no page')
    # Names are still looked up as before, as in 3.13: the bridge programs need them, and Windows asks for all programs in one place.
    Send-Marks "a program, $when" $TorCurl 'never' 'known'
}
function Test-Undone([string]$after) {
    Remove-Contact
    Test-AsBefore $after
    Check "$after, a program gets a page again, and not through Tor" ((Get-Page $TorCurl) -eq 'false')
}
# A program without a window: only its code says how it went.
function Test-Uninstaller([string]$option) {
    $process = Start-Process "$Window\OnionHopV3.exe" $option -PassThru
    [void]$process.Handle
    Check "$option ends with 0" ($process.WaitForExit(90000) -and $process.ExitCode -eq 0) "$($process.ExitCode)"
}

try {
    Install-Everything
    Add-IPv6
    Start-Capture
    $script:Before = @(Machine state)
    Say "the state of the machine has $($script:Before.Count) lines, $(@($script:Before -like 'firewall rule *').Count) of them are rules of the firewall"
    Send-Marks 'a program without the mode' $TorCurl 'must'
    Test-Mode $Cli $false 'V4'
    Test-Uninstaller '--disable-tor-only-mode'
    Test-Uninstaller '--remove-leftovers'
    Test-AsBefore 'after an uninstaller that finds nothing'

    if ($OldCli) {
        Say '== 3.13 switches it on, V4 switches it off'
        Invoke-Mode $OldCli 'on' '3.13'
        Test-Mode $Cli $true 'V4'
        Test-OnlyTor 'switched on by 3.13'
        Invoke-Mode $Cli 'off' 'V4'
        Test-Mode $OldCli $false '3.13'
        Test-Undone 'after 3.13 and V4'

        Say '== V4 switches it on, 3.13 switches it off'
        Invoke-Mode $Cli 'on' 'V4'
        Test-Mode $OldCli $true '3.13'
        Test-OnlyTor 'switched on by V4'
        Invoke-Mode $OldCli 'off' '3.13'
        Test-Mode $Cli $false 'V4'
        Test-Undone 'after V4 and 3.13'
    } else { Check '3.13 is here' $false }

    Say '== Connected while it is on, first without and then with the tunnel'
    Invoke-Mode $Cli 'on' 'V4'
    $hold = Start-Cli 'connect --smart off --proxy-scope local'
    Check 'it connects' (Wait-Said 'Press Ctrl\+C' 240)
    $page = ''
    for ($try = 0; $try -lt 5 -and $page -notmatch '"IsTor":\s*true'; $try++) {
        if ($try -gt 0) { Start-Sleep 5 }

        # In quotes, because an error of the website has many lines, and those would be a list.
        $page = "$(& $TorCurl --silent --max-time 60 --socks5-hostname 127.0.0.1:9050 https://check.torproject.org/api/ip)"
    }
    Check 'a program that uses the port of Tor gets a page' ($page -match '"IsTor":\s*true')
    Check 'and one that does not gets none' ((Get-Page $TorCurl 1) -eq 'no page')
    Get-Process OnionHopV3.Cli, tor -ErrorAction SilentlyContinue | Stop-Process -Force
    [void]$hold.WaitForExit(20000)

    $hold = Start-Cli 'connect --mode tun --smart off'
    Check 'it connects with the tunnel' (Wait-Said 'Press Ctrl\+C' 240)
    Check 'it says that nothing goes past Tor' ((Get-Said) -match 'Tor-only mode is on, so nothing goes past Tor, whatever your settings say')
    Check 'a program goes through Tor, and one that is set to direct too' ((Get-Page $TorCurl) -eq 'true' -and (Get-Page $DirectCurl) -eq 'true')
    Send-Marks 'a program set to direct, with the mode and the tunnel' $DirectCurl 'never'
    Show-Said 'with the mode'

    Say '== The uninstaller, while a block and the mode are left of a program that was killed'
    Get-Process OnionHopV3.Cli | Stop-Process -Force
    for ($i = 0; $i -lt 50 -and (Get-Process OnionHopHelper, sing-box, tor -ErrorAction SilentlyContinue); $i++) { Start-Sleep -Milliseconds 200 }
    Check 'the block is still there' (@(Get-Block).Count -gt 0)
    Test-Uninstaller '--remove-leftovers'
    Check 'the block is gone, the mode is not' (@(Get-Block).Count -eq 0 -and (Test-Path "$env:ProgramData\OnionHop\tor-only-mode.json"))
    Test-Uninstaller '--disable-tor-only-mode'
    Test-Undone 'after the uninstaller'
} catch {
    Check 'the script reached its end' $false "$($_.Exception.Message) $($_.InvocationInfo.PositionMessage)"
}

Complete-Run
exit 0
