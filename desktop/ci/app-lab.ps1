# A machine that is thrown away and the window with a tunnel on it, for app-tunnel.ps1 and app-apps.ps1:
#   . "$PSScriptRoot/app-lab.ps1"
# Whoever takes it has set $Minutes before.
if ($env:ONIONHOP_DISPOSABLE_MACHINE -ne "1" -or $env:GITHUB_ACTIONS -ne "true") { "This is not a machine that is thrown away. Nothing was done."; exit 0 }
$shots = "$PWD/artifacts/app-pictures"
$result = "$PWD/artifacts/app-result.txt"
$folder = "$PWD/artifacts/app"
$app = "$folder/OnionHopV3.exe"
$lab = "C:/lab"
New-Item -ItemType Directory -Force $shots, "$lab/tor", "$lab/direct", "$lab/contact" | Out-Null
Set-Content $result ""

. "$PSScriptRoot/app-window.ps1"

Build

# Two programs that know no proxy. One belongs into the tunnel, and the other one is set to direct.
$inTor, $direct = "$lab/tor/TorCurl.exe", "$lab/direct/DirectCurl.exe"
Copy-Item "$env:SystemRoot/System32/curl.exe" $inTor
Copy-Item "$env:SystemRoot/System32/curl.exe" $direct
Copy-Item "$env:SystemRoot/System32/curl.exe" "$lab/contact/Contact.exe"
$ofTheMachine = "Runner.Worker.exe", "Runner.Listener.exe", "hosted-compute-agent.exe", "provjobd.exe", "WindowsAzureGuestAgent.exe", "WaAppAgent.exe", "Contact.exe"
New-Item -ItemType Directory -Force $saved | Out-Null

$block = "Block the internet if Tor drops"
$off = "Your traffic is not going through Tor"
$machine = "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", "$PSScriptRoot/tunnel-machine.ps1"

function OfTheTunnel { (Get-Process OnionHopHelper, sing-box -ErrorAction SilentlyContinue | ForEach-Object ProcessName | Sort-Object) -join " " }
function IsTor($program, $tries = 5) {
  foreach ($try in 1..$tries) {
    $text = & $program --silent --noproxy "*" --max-time 30 https://check.torproject.org/api/ip
    if ("$text" -match '"IsTor":(true|false)') { return $Matches[1] }
    Start-Sleep 1
  }
  "no page"
}
function AsBefore($when, $butFor = "^$") {
  WaitUntil 15 { $script:difference = @(Compare-Object $before @(powershell.exe @machine state) | Where-Object InputObject -NotMatch $butFor); -not $script:difference }
  Check "$when, everything is as before" "" (($script:difference | ForEach-Object { "$(if ($_.SideIndicator -eq "=>") { "new" } else { "gone" }) $($_.InputObject)" }) -join ", ")
}
function HasBlock { @(powershell.exe @machine state) -match "^block of \d+ filters$" }

# The clock takes everything away when the time is up, or when the machine is cut off for too long.
function BeginLab {
  netsh.exe advfirewall export "C:\lab\firewall.wfw" | Out-Null
  $script:clock = Start-Process powershell.exe ($machine + "clock", $Minutes, "$lab/clock.txt") -WindowStyle Hidden -PassThru
  $script:before = @(powershell.exe @machine state)
}
function EndLab {
  Check "nothing has crashed" $false (Test-Path "$saved/crash-report.txt")
  if (Test-Path "$saved/crash-report.txt") { Say (Get-Content -Raw "$saved/crash-report.txt") }
  Check "the clock did not have to put anything back" $false (Test-Path "$lab/clock.txt")
  $clock | Stop-Process -Force -ErrorAction SilentlyContinue
  powershell.exe @machine "put back" | Out-Null
  if ($script:failed) { Say "RED" } else { Say "GREEN" }
}
