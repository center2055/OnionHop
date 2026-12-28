# The same as machines-real.ps1 without any OnionHop: only Linux inside Windows, the capture and the sender. GitHub has lost
# the machine of that test three times, and this shows whether it also loses one on which OnionHop has never run.
# It runs only on machines of GitHub that are thrown away afterwards.
param([Parameter(Mandatory)][string]$Helper, [Parameter(Mandatory)][string]$Programs, [Parameter(Mandatory)][string]$CommandLine, [Parameter(Mandatory)][string]$Linux, [int]$Minutes = 25)
if ($env:ONIONHOP_DISPOSABLE_MACHINE -ne '1' -or $env:GITHUB_ACTIONS -ne 'true') { Write-Host 'This is not a machine that is thrown away. Nothing was done.'; exit 0 }
$Title = 'Linux inside Windows, without OnionHop'
. "$PSScriptRoot\tunnel-common.ps1"

function Invoke-Linux([string]$command, [int]$seconds = 60) {
    $process = Start-Process wsl.exe "-d lab --exec /bin/sh -c `"$command`"" -WindowStyle Hidden -PassThru -RedirectStandardOutput "$Lab\linux.txt" -RedirectStandardError "$Lab\linux.err"
    if (-not $process.WaitForExit($seconds * 1000)) { $process | Stop-Process -Force }
    return (@(Get-Content "$Lab\linux.txt", "$Lab\linux.err" -ErrorAction SilentlyContinue) -join ' ') -replace "`0"
}
function Send-LinuxMarks([string]$when) {
    $name = Add-Mark 'must' "Linux asks for a name, $when"
    $site = Add-Mark 'must' "Linux opens an address, $when" '192.0.2.{0}'
    $udp = Add-Mark 'must' "Linux sends UDP, $when" '198.51.100.{0}'
    [void](Invoke-Linux "nslookup $name.example.com; wget -q -T 4 -O - http://$site/; echo x | nc -u -w 2 $udp 9")
}

try {
    Install-Everything
    $process = Start-Process wsl.exe "--import lab $Lab\linux $Linux --version 2" -WindowStyle Hidden -PassThru
    Check 'Linux is installed' ($process.WaitForExit(180000) -and $process.ExitCode -eq 0) "$($process.ExitCode)"
    $alive = Start-Process wsl.exe '-d lab --exec /bin/sleep 3600' -WindowStyle Hidden -PassThru
    Say "it says: $(Invoke-Linux 'uname -r')"
    Start-Capture
    $script:Before = @(Machine state)
    Send-LinuxMarks 'at first'
    Start-Sender
    foreach ($step in '== The home network is open', 'it connects', '== The home network is closed', 'it connects', '== The helper is killed') {
        Say $step
        for ($i = 0; $i -lt 3; $i++) {
            $text = Invoke-Linux 'wget -q -T 25 -O - https://check.torproject.org/api/ip'
            Check 'Linux gets a page' ($text -match '"IsTor":false') $text
        }
        Send-LinuxMarks $step.TrimStart('=', ' ')
        Start-Sleep -Seconds 8
    }
    Test-AsBefore 'at the end'
    $alive | Stop-Process -Force
} catch {
    Check 'the script reached its end' $false "$($_.Exception.Message) $($_.InvocationInfo.PositionMessage)"
}

Complete-Run
exit 0
