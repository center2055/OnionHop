# Linux in a machine inside Windows (WSL 2) behind the tunnel and the block, with the home network closed:
#   powershell -File ci/machines-real.ps1 <helper> <programs> <command line> <archive with a small Linux>
# Such a machine never passes the normal filters of Windows. Only the routes and a rule for machines keep it in, so what
# leaves is looked at on the real adapter. GitHub has lost the contact to three of the first nine of these
# machines, once with IPv6 and twice without, and then there is no result. It also lost one of three on which no part of
# OnionHop ran, while Linux was being installed. IPv6 is left out here.
# It runs only on machines of GitHub that are thrown away afterwards, and it never fails, because every failed run sends a
# mail: the result stands in artifacts/tunnel-real.txt and in the summary.
param([Parameter(Mandatory)][string]$Helper, [Parameter(Mandatory)][string]$Programs, [Parameter(Mandatory)][string]$CommandLine, [Parameter(Mandatory)][string]$Linux, [int]$Minutes = 25)
if ($env:ONIONHOP_DISPOSABLE_MACHINE -ne '1' -or $env:GITHUB_ACTIONS -ne 'true') { Write-Host 'This is not a machine that is thrown away. Nothing was done.'; exit 0 }
$Title = 'Linux inside Windows behind the tunnel and the block'
. "$PSScriptRoot\tunnel-common.ps1"

$HomeRule = 'firewall for machines OnionHop block, home network'

function Invoke-Linux([string]$command, [int]$seconds = 60) {
    $process = Start-Process wsl.exe "-d lab --exec /bin/sh -c `"$command`"" -WindowStyle Hidden -PassThru -RedirectStandardOutput "$Lab\linux.txt" -RedirectStandardError "$Lab\linux.err"
    if (-not $process.WaitForExit($seconds * 1000)) { $process | Stop-Process -Force }
    return (@(Get-Content "$Lab\linux.txt", "$Lab\linux.err" -ErrorAction SilentlyContinue) -join ' ') -replace "`0"
}
function Send-LinuxMarks([string]$when, [string]$rule, [string]$atHome) {
    $name = Add-Mark $rule "Linux asks for a name, $when"
    $site = Add-Mark $rule "Linux opens an address, $when" '192.0.2.{0}'
    $udp = Add-Mark $rule "Linux sends UDP, $when" '198.51.100.{0}'
    $device = Add-Mark $atHome "Linux opens a device at home, $when" '192.168.77.{0}'
    [void](Invoke-Linux "nslookup $name.example.com; wget -q -T 4 -O - http://$site/; echo x | nc -u -w 2 $udp 9; wget -q -T 4 -O - http://$device/")
}
function Test-LinuxPage([string]$when, [string]$expected) {
    for ($try = 0; $try -lt $(if ($expected -eq 'none') { 1 } else { 4 }); $try++) {
        $text = Invoke-Linux 'wget -q -T 25 -O - https://check.torproject.org/api/ip'
        $got = if ($text -match '"IsTor":(true|false)') { $Matches[1] } else { 'none' }
        if ($got -eq $expected) { break }
    }
    Check "$when, a page for Linux comes through Tor: $expected" ($got -eq $expected) "$got, $text"
}

try {
    Install-Everything
    Say "services for machines: $((Get-Service WSLService, LxssManager, vmms -ErrorAction SilentlyContinue | ForEach-Object { "$($_.Name) $($_.Status)" }) -join ', ')"
    $process = Start-Process wsl.exe "--import lab $Lab\linux $Linux --version 2" -WindowStyle Hidden -PassThru
    Check 'Linux is installed' ($process.WaitForExit(180000) -and $process.ExitCode -eq 0) "$($process.ExitCode)"

    # Else the machine and its adapter would come and go.
    $alive = Start-Process wsl.exe '-d lab --exec /bin/sleep 3600' -WindowStyle Hidden -PassThru
    Say "it says: $(Invoke-Linux 'uname -r')"
    Start-Capture
    $script:Before = @(Machine state)
    Check 'no rule for machines is there before' (-not ($script:Before -like "$HomeRule*"))
    Test-LinuxPage 'without a tunnel' 'false'
    Send-LinuxMarks 'without a tunnel' 'must' 'must'
    Start-Sender

    Say '== The home network is open'
    $prompt = Connect-Prompt 'the home network is open'
    Check 'there is no rule for machines' (-not (@(Machine state) -like "$HomeRule*"))
    Test-LinuxPage 'with the tunnel' 'true'
    Send-LinuxMarks 'with the tunnel' 'never' 'known'
    Disconnect-Prompt $prompt

    Say '== The home network is closed'
    Set-Choices @{ 'coverage.homeNetwork' = 'off' }
    $hold = Connect-Cli 'the home network is closed'
    Check 'a rule closes it for machines too' (@(Machine state) -like "$HomeRule* Block").Count
    Test-LinuxPage 'with a closed home network' 'true'
    Send-LinuxMarks 'with a closed home network' 'never' 'never'
    $device = Add-Mark 'never' 'a program opens a device at home, with a closed home network' '192.168.77.{0}'
    & $TorCurl --silent --noproxy '*' --max-time 4 "http://$device/" | Out-Null

    Say '== The helper is killed, and only the block is left'
    Get-Process OnionHopHelper | Stop-Process -Force
    Test-Ends $hold 1 'the command line'
    Check 'the rule is still there' (@(Machine state) -like "$HomeRule*").Count
    Test-LinuxPage 'without the tunnel program' 'none'
    Send-LinuxMarks 'without the tunnel program' 'never' 'never'
    Set-Sender 'out' 'the command disconnect lifts the block'
    Test-Ends (Start-Cli 'disconnect') 0 'disconnect'
    Test-AsBefore 'after that disconnect'
    Test-LinuxPage 'afterwards' 'false'
    $alive | Stop-Process -Force
} catch {
    Check 'the script reached its end' $false "$($_.Exception.Message) $($_.InvocationInfo.PositionMessage)"
}

Complete-Run
exit 0
