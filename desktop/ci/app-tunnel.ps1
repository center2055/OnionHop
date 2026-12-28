# The window with the whole computer in the tunnel, on a real desktop of Windows: pwsh ci/app-tunnel.ps1
# It takes the program as the archive for testers has it, uses the window as people do, and ends the programs of the tunnel by
# force.
# So it runs only on machines of GitHub that are thrown away afterwards. The machine keeps its contact because its own
# programs are set to direct, and a clock takes everything away when the time is up. It runs as administrator, so Windows
# asks nothing.
# Never fails, because every failed run sends a mail: what came out is in app-result.txt, which the workflow puts into the
# summary of the run.
param([int]$Minutes = 20)
Set-Location (Join-Path $PSScriptRoot "..")
if ($env:ONIONHOP_DISPOSABLE_MACHINE -ne "1" -or $env:GITHUB_ACTIONS -ne "true") { "This is not a machine that is thrown away. Nothing was done."; exit 0 }

$shots = "$PWD/artifacts/app-pictures"
$result = "$PWD/artifacts/app-result.txt"
$folder = "$PWD/artifacts/app"
$app = "$folder/OnionHopV3.exe"
$lab = "C:/lab"
New-Item -ItemType Directory -Force $shots, "$lab/tor", "$lab/direct" | Out-Null
Set-Content $result ""

. "$PSScriptRoot/app-window.ps1"

Build

# Two programs that know no proxy. One belongs into the tunnel, and the other one is set to direct.
$inTor, $direct = "$lab/tor/TorCurl.exe", "$lab/direct/DirectCurl.exe"
Copy-Item "$env:SystemRoot/System32/curl.exe" $inTor
Copy-Item "$env:SystemRoot/System32/curl.exe" $direct
$ofTheMachine = "Runner.Worker.exe", "Runner.Listener.exe", "hosted-compute-agent.exe", "provjobd.exe", "WindowsAzureGuestAgent.exe", "WaAppAgent.exe"
New-Item -ItemType Directory -Force $saved | Out-Null
Choose @{ "answeredFirstQuestions" = $true; "apps.rules" = @("direct path:$($direct.Replace("/", "\"))") + @($ofTheMachine | ForEach-Object { "direct name:$_" }) }

$block = "Block the internet if Tor drops"
$on = "Your computer uses Tor, except for some apps"
$off = "Your traffic is not going through Tor"
$machine = "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", "$PSScriptRoot/tunnel-machine.ps1"

function OfTheTunnel { (Get-Process OnionHopHelper, sing-box -ErrorAction SilentlyContinue | ForEach-Object ProcessName | Sort-Object) -join " " }
function IsTor($program) {
  foreach ($try in 1..5) {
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
function ChooseComputer { # From the first line of the list a step up leads to the last.
  Button "Mode: Only your browser"
  Start-Sleep 1
  Press "{UP}{ENTER}"
  WaitUntil 5 { SaysThat "Mode: Whole computer" }
  Check "the whole computer is chosen" $true (SaysThat "Mode: Whole computer")
}
function InTunnel($when) {
  WaitUntil 240 { SaysThat $on }
  Check "${when}: the page says what goes through Tor" $true (SaysThat $on)
  Check "${when}: the helper, one tunnel and one Tor run" "OnionHopHelper sing-box 1" "$(OfTheTunnel) $(Tors)"
  Check "${when}: a program that knows no proxy is in Tor, and one set to direct is not" "true false" "$(IsTor $inTor) $(IsTor $direct)"
}
# Everything that the page has said in the next seconds, once for each change, with a picture of each.
function Watch($seconds, $name) {
  $sentences = "$on|$off|Your apps do not go through Tor right now|OnionHop gets the tunnel going again\.|Do not rely on Tor right now|The tunnel runs again\..*|OnionHop cannot tell.*|Your apps were online without Tor.*|Your computer is offline.*|The connection was lost.*"
  $clock, $last, $number = [Diagnostics.Stopwatch]::StartNew(), "", 0
  while ($clock.Elapsed.TotalSeconds -lt $seconds) {
    $now = @(Says | Where-Object { $_ -match "^($sentences)$" }) -join " / "
    if ($now -and $now -ne $last) {
      Say ("      {0,4:F1} s: {1} [{2}]" -f $clock.Elapsed.TotalSeconds, $now, (OfTheTunnel))
      Picture "$name-$((++$number))"
      $last = $now
    }
    Start-Sleep -Milliseconds 100
  }
}
# How often the exit changes, and which programs use the tunnel meanwhile. Each relay is only a letter here.
function WatchExits($seconds) {
  $clock, $last, $relays, $programs = [Diagnostics.Stopwatch]::StartNew(), "", @{}, @{}
  while ($clock.Elapsed.TotalSeconds -lt $seconds) {
    $country = Relay "Exit"
    $relay = "$country $(HelpOf "Exit: $country")"
    if (-not $relays[$relay]) { $relays[$relay] = [char](65 + $relays.Count) }
    $now = "exit $($relays[$relay]) ($country), its address is $(if (SaysThat "Looking it up") { "being looked up" } else { "known" })"
    if ($now -ne $last) { Say ("      {0,4:F1} s: {1}" -f $clock.Elapsed.TotalSeconds, $now) }
    $last = $now
    foreach ($one in Get-NetTCPConnection -LocalAddress 198.19.255.* -ErrorAction SilentlyContinue) { $programs["$((Get-Process -Id $one.OwningProcess -ErrorAction SilentlyContinue).ProcessName):$($one.RemotePort)"] = 1 }
  }
  Say "      in the tunnel meanwhile: $(($programs.Keys | Sort-Object) -join ", ")"
}
function CanRefresh { @(Parts | Where-Object { try { $_.Current.Name -eq "Refresh IP" -and $_.Current.IsEnabled } catch { $false } }).Count -gt 0 }

$clock = Start-Process powershell.exe ($machine + "clock", $Minutes, "$lab/clock.txt") -WindowStyle Hidden -PassThru
$before = @(powershell.exe @machine state)
Say "== Whole computer, chosen in the window"
Say "      the state of the machine has $($before.Count) lines"
Check "without a tunnel no program is in Tor" "false false" "$(IsTor $inTor) $(IsTor $direct)"
Open
WaitUntil 40 { Visible }
Start-Sleep 3
Picture "t01-start"
ChooseComputer
Check "the block is on" "On" (Stands $block)
Press "^{ENTER}"
WaitUntil 20 { SaysThat "This preview cannot block the internet yet" }
Check "the page says that the block comes later" $true (SaysThat "This preview cannot block the internet yet")
Check "and nothing was started" "" (OfTheTunnel)
Check "and the switch promises nothing" $true ((HelpOf $block) -match "does not have it yet, so nothing is blocked")
Picture "t02-no-block-yet"
Turn $block "Off"
WaitUntil 5 { (HelpOf $block).StartsWith("Kill switch. Off: programs that tie themselves to the network adapter can get past Tor") }
Say "      without it the page says: $(HelpOf $block)"
Check "and that some programs can get past Tor then" $true ((HelpOf $block) -match "can get past Tor")
Picture "t03-block-off"
Press "^{ENTER}"
InTunnel "connected"
Start-Sleep 2
Picture "t04-connected"
Say "      the relays: $(Route)"
Check "all three relays are named" $false ((Route) -match 'Not known yet|Tor chooses|Any country|^ \||\|  \||\| $')
Say "      it also says: $((Says | Where-Object { $_ -match '^(Some apps connect|Your system lets|Another proxy|Websites see|Kill switch)' }) -join ' / ')"

Say "== Address and New Identity"
WatchExits 45
WaitUntil 60 { CanRefresh }
Button "Refresh IP"
WaitUntil 30 { Address }
Check "the address belongs to the country of the exit" (Relay "Exit") (Country (Address))
$old = Address
Button "New Identity"
WaitUntil 60 { (Address) -and (Address) -ne $old }
Check "New Identity: another address" $true ((Address) -and (Address) -ne $old)
WatchExits 30
Button "Hide"
InTunnel "with the new route"
Picture "t05-new-identity"

Say "== Bridges are tested beside the tunnel"
# Public ones from the repository. No line of them is ever printed.
$lines = @(Get-Content data/bridges/obfs4.txt | Where-Object { $_ -match '^obfs4 ' })
$pasted = @(0..5 | ForEach-Object { $lines[$_ * 6] }) + (Get-Content data/bridges/webtunnel.txt | Where-Object { $_ -match '^webtunnel ' } | Select-Object -First 1)
# The tunnel knows the names of all bridges that it could try when it started. This one comes later, so nobody asks it.
$pasted += "webtunnel [2001:db8::1]:443 $('0123456789' * 4) url=https://example.com/bridge ver=0.0.3"
$places = $pasted[0..5] | ForEach-Object { ($_ -split ' ')[1] -replace ':\d+$' }
Press "^4"
Button "Add bridges"
WaitUntil 5 { SaysThat "Paste your bridge lines" }
Set-Clipboard ($pasted -join "`r`n")
Press "^v"
WaitUntil 5 { SaysThat "8 bridges found\." }
Button "Add"
WaitUntil 5 { SaysThat "8 bridges chosen" }
Check "eight bridges are in the list" $true (SaysThat "8 bridges chosen")
$row = Parts | Where-Object { try { $_.Current.Name -match '^obfs4 .*, not tested$' } catch { $false } } | Select-Object -First 1
try { $row = $row.GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern); $row.Select(); $row.RemoveFromSelection() } catch { }
WaitUntil 5 { SaysThat "Choose .*" }
$left = "Some bridges behind a website cannot be tested while a tunnel or VPN runs\. Stop it, then scan again\."
$reached = @{}
Button "Start scan"
WaitUntil 100 {
  # Beside the tunnel its program goes to the bridge itself. Otherwise it would only go to Tor on this computer.
  # A bridge can answer in a quarter of a second, so this looks more often than at the words on the page.
  foreach ($look in 1..4) {
    Get-NetTCPConnection -OwningProcess (Get-Process sing-box).Id -ErrorAction SilentlyContinue | Where-Object RemoteAddress -in $places | ForEach-Object { $reached[$_.RemoteAddress] = 1 }
  }
  SaysThat ".*$left"
}
Say "      $(Says | Where-Object { $_ -match '^Tested: ' } | Select-Object -First 1) Seen on their way past Tor: $($reached.Count)"
Say "      they need: $((Says | ForEach-Object { if ($_ -match '\D(\d+)\sms, ') { $Matches[1] } }) -join ', ') ms"
Check "seven of them are asked, and some answer" $true (SaysThat "Tested: 7 of 8\. Answers: [1-7]\.")
Check "they are asked past Tor" $true ($reached.Count -gt 0)
Check "the page says why the eighth was left out" $true (SaysThat ".*$left")
Picture "t06-bridges-tested"
Press "^1"
Start-Sleep 1
InTunnel "after the test"

Say "== The program of the tunnel is killed"
Get-Process sing-box | Stop-Process -Force
Watch 25 "t07-killed"
InTunnel "after that"
Check "the page says that the apps were outside" $true (SaysThat "Your apps were online without Tor for a moment\..*")
Press "^6"
WaitUntil 10 { SaysThat ".*OnionHop: .*" }
$log = @(Says)
Check "the log names no single connection, and calls nothing a hole in the block" "0 0" "$(@($log -match "inbound/|outbound/").Count) $(@($log -match "part of the block").Count)"
Picture "t07-log"
Press "^1"
Start-Sleep 1

Say "== Disconnect"
Press "^{ENTER}"
WaitUntil 40 { SaysThat $off }
Check "the page says so" $true (SaysThat $off)
Check "no tunnel and no Tor are left" "0 0" "$(@(Get-Process sing-box -ErrorAction SilentlyContinue).Count) $(Tors)"
Say "      still there: $(OfTheTunnel)"
AsBefore "after the disconnect" "^program OnionHop(Helper|V3)$"
Check "the same program is not in Tor any more" "false" (IsTor $inTor)
Picture "t08-disconnected"

Say "== The helper is killed"
Press "^{ENTER}"
InTunnel "connected again"
Get-Process OnionHopHelper | Stop-Process -Force
WaitUntil 60 { SaysThat "Repair" }
Start-Sleep 1
Picture "t09-helper-gone"
Say "      it says: $((Says | Where-Object { $_ -match 'admin helper|part of the tunnel|helper|tunnel' }) -join ' / ')"
Button "Repair"
WaitUntil 40 { -not (SaysThat "Repair") }
Check "after it there is nothing to repair" $false (SaysThat "Repair")
AsBefore "after Repair" "^program OnionHop(Helper|V3)$"
Picture "t10-repaired"

Say "== The whole computer, chosen while the browser is connected"
Button "Mode: Whole computer"
Start-Sleep 1
Press "{DOWN}{ENTER}"
WaitUntil 5 { SaysThat "Mode: Only your browser" }
Press "^{ENTER}"
WaitUntil 180 { (Proxy) -eq 1 -and (SaysThat "Only your browser goes through Tor") } # The proxy is set a moment before the page says so.
Check "the browser is connected" "1 True" "$(Proxy) $(SaysThat "Only your browser goes through Tor")"
ChooseComputer
InTunnel "without a disconnect"
Picture "t11-from-the-browser"
Turn $block "On"
WaitUntil 20 { SaysThat ".*$block.* comes in a later version, so switch it off for now\. The connection goes on as before\." }
Check "the block is not taken, and the page says so" $true (SaysThat ".*$block.* comes in a later version, so switch it off for now\. The connection goes on as before\.")
Check "nor does its switch promise one" $true ((HelpOf $block) -match "does not have it yet, so nothing is blocked")
Check "the tunnel goes on" "OnionHopHelper sing-box true" "$(OfTheTunnel) $(IsTor $inTor)"
Picture "t12-block-not-taken"
ShutDown "while the tunnel stands"
AsBefore "after the end of the program"
Check "nothing has crashed" $false (Test-Path "$saved/crash-report.txt")
if (Test-Path "$saved/crash-report.txt") { Say (Get-Content -Raw "$saved/crash-report.txt") }

Check "the clock did not have to put anything back" $false (Test-Path "$lab/clock.txt")
$clock | Stop-Process -Force -ErrorAction SilentlyContinue
if ($script:failed) { Say "RED" } else { Say "GREEN" }
exit 0
