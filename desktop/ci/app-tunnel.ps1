# The window with the whole computer in the tunnel, on a real desktop of Windows: pwsh ci/app-tunnel.ps1
# It takes the program as the archive for testers has it, uses the window as people do, and ends the programs of the tunnel by
# force.
# So it runs only on machines of GitHub that are thrown away afterwards. The machine keeps its contact because its own
# programs are set to direct, and a clock takes everything away when the time is up or when the machine is cut off for too
# long. It runs as administrator, so Windows asks nothing.
# Never fails, because every failed run sends a mail: what came out is in app-result.txt, which the workflow puts into the
# summary of the run.
param([int]$Minutes = 30)
Set-Location (Join-Path $PSScriptRoot "..")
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
function HasBlock { @(powershell.exe @machine state) -match "^block of \d+ filters$" }
# Only the block is left. The page says so and has the button, and nothing gets out.
function Closed($when, $sentence, $picture) {
  WaitUntil 60 { SaysThat $sentence }
  Check "${when}: the page says that the internet is blocked" $true (SaysThat $sentence)
  Check "${when}: it has the button that lifts the block" $true (SaysThat "Restore internet")
  Check "${when}: the filters stand" $true ([bool](HasBlock))
  # 7 says that Windows refused it at once. Without the block it would wait for an answer that never comes, which is 28.
  Check "${when}: no program gets anything out" "7 7" "$(foreach ($program in $inTor, $direct) { & $program --silent --noproxy "*" --max-time 5 --output NUL http://192.0.2.1/; $LASTEXITCODE })"
  Picture $picture
}
function Restore($when) {
  Button "Restore internet"
  WaitUntil 60 { -not (HasBlock) }
  WaitUntil 20 { SaysThat $off }
  Check "${when}: the page says that nothing goes through Tor" $true (SaysThat $off)
  AsBefore $when "^program OnionHop(Helper|V3)$"
  Check "${when}: a program gets a page again" "false" (IsTor $inTor)
}
# Everything that the page has said in the next seconds, once for each change, with a picture of each.
function Watch($seconds, $name) {
  $sentences = "$on|$off|Your apps do not go through Tor right now|OnionHop gets the tunnel going again\.|Do not rely on Tor right now|The tunnel runs again\..*|OnionHop cannot tell.*|Your apps were online without Tor.*|Your computer is offline.*|The internet is blocked.*|A part of the block.*|The connection was lost.*"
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

# Tor-only mode switches off every exception of others, and the service of the machine has one of them. Added afterwards, so
# the mode does not know it.
$ofTheRunner = "CI runner (test only)"
function AddContact {
  $names = $ofTheMachine -replace "\.exe$" -join "|"
  $paths = @(Get-Process | Where-Object { $_.Path -and $_.ProcessName -match "^($names)$" } | ForEach-Object Path | Sort-Object -Unique) + "C:\lab\contact\Contact.exe"
  foreach ($path in $paths) { New-NetFirewallRule -Group $ofTheRunner -DisplayName "CI runner: $(Split-Path $path -Leaf)" -Direction Outbound -Action Allow -Program $path | Out-Null }
}

netsh.exe advfirewall export "C:\lab\firewall.wfw" | Out-Null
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
Check "its switch says what it does" "Kill switch. Nothing leaves without Tor by accident." (HelpOf $block)
Picture "t02-block-on"
Press "^{ENTER}"
InTunnel "connected"
Check "connected: the filters stand" $true ([bool](HasBlock))
Start-Sleep 2
Picture "t03-connected"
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
Picture "t04-new-identity"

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
Picture "t05-bridges-tested"
Press "^1"
Start-Sleep 1
InTunnel "after the test"

Say "== The program of the tunnel is killed"
Get-Process sing-box | Stop-Process -Force
Watch 25 "t06-killed"
InTunnel "after that"
Check "with the block no app was outside" $false (SaysThat "Your apps were online without Tor for a moment\..*")
Press "^6"
WaitUntil 10 { SaysThat ".*OnionHop: .*" }
$log = @(Says)
# One that has failed is an error, and those are always there. The message stands on the page once more without its source.
$single = @($log -match "sing-box: .*(inbound/|outbound/)")
Check "the log names no connection that went well, and calls nothing a hole in the block" "0 0" "$(@($single -notmatch "sing-box: Error: ").Count) $(@($log -match "part of the block").Count)"
Say "      it names $(@($single -match "sing-box: Error: ").Count) connections that failed"
Picture "t07-log"
Press "^1"
Start-Sleep 1

Say "== Somebody takes the filters of the block away"
powershell.exe @machine damage "all filters" | ForEach-Object { Say "      $_" }
WaitUntil 20 { SaysThat ".*A part of the block was missing for a moment, so something may have got past Tor\..*" }
Check "the page tells it" $true (SaysThat ".*A part of the block was missing for a moment, so something may have got past Tor\..*")
WaitUntil 20 { HasBlock }
Check "and the filters are back" $true ([bool](HasBlock))
Picture "t08-mended"

Say "== Disconnect"
Press "^{ENTER}"
WaitUntil 40 { SaysThat $off }
Check "the page says so" $true (SaysThat $off)
Check "no tunnel and no Tor are left" "0 0" "$(@(Get-Process sing-box -ErrorAction SilentlyContinue).Count) $(Tors)"
Say "      still there: $(OfTheTunnel)"
AsBefore "after the disconnect" "^program OnionHop(Helper|V3)$"
Check "the same program is not in Tor any more" "false" (IsTor $inTor)
Picture "t09-disconnected"

Say "== The helper is killed"
Press "^{ENTER}"
InTunnel "connected again"
Get-Process OnionHopHelper | Stop-Process -Force
Closed "the helper is gone" ".*The internet stays blocked\..*" "t10-helper-gone"
Say "      it says: $((Says | Where-Object { $_ -match 'helper|tunnel|blocked' }) -join ' / ')"
Restore "after Restore internet"
Check "after it there is nothing to repair" $false (SaysThat "Repair")
Picture "t11-restored"

Say "== OnionHop itself is killed, and the next start finds the block"
Press "^{ENTER}"
InTunnel "connected once more"
$script:process.Kill()
[void]$script:process.WaitForExit(10000)
WaitUntil 10 { -not (OfTheTunnel) }
Check "its programs end with it" "" (OfTheTunnel)
Open
WaitUntil 40 { Visible }
Closed "started again" "The internet is blocked" "t12-found-block"
Check "it has asked for no rights until then" "" (OfTheTunnel)
Restore "after the next start"

Say "== Tor-only mode, switched on the page Settings"
$torOnly = "Tor-only mode"
Button "Mode: Whole computer"
Start-Sleep 1
Press "{DOWN}{ENTER}"
WaitUntil 5 { SaysThat "Mode: Only your browser" }
Press "^2"
Start-Sleep 1
Check "it is off at first" "Off" (Stands $torOnly)
Turn $torOnly "On"
WaitUntil 180 { (HelpOf $torOnly) -match "^Only Tor may use the internet" }
AddContact
Check "the firewall has taken it" "On Block" "$(Stands $torOnly) $((Get-NetFirewallProfile -PolicyStore ActiveStore | ForEach-Object DefaultOutboundAction | Sort-Object -Unique) -join " ")"
Check "it says what still goes past Tor" "Only Tor may use the internet, also while OnionHop is closed. Windows still looks up names of websites past Tor, except while the whole computer uses Tor." (HelpOf $torOnly)
Picture "t13-tor-only"
Press "^1"
WaitUntil 10 { SaysThat "Only Tor can reach the internet" }
Check "Home says it too" $true (SaysThat "Only Tor can reach the internet")
& $inTor --silent --noproxy "*" --max-time 10 --output NUL https://check.torproject.org/api/ip
Check "no program gets a page" $true ($LASTEXITCODE -ne 0)
Press "^{ENTER}"
WaitUntil 240 { SaysThat "Only your browser goes through Tor" }
Check "but Tor does" $true ("$(ThroughTor https://check.torproject.org/api/ip)" -match '"IsTor":true')
Picture "t14-tor-only-connected"
Press "^{ENTER}"
WaitUntil 40 { SaysThat "Only Tor can reach the internet" }
Picture "t17-tor-only-home"
Button $torOnly
Start-Sleep 1
Check "the button on Home leads to the switch" "On" (Stands $torOnly)
Turn $torOnly "Off"
WaitUntil 180 { (HelpOf $torOnly) -match "^Only Tor may use the internet" }
Get-NetFirewallRule -Group $ofTheRunner | Remove-NetFirewallRule
AsBefore "switched off again" "^program OnionHop(Helper|V3)$"
Press "^1"
WaitUntil 10 { SaysThat $off }
Check "and a program gets a page again" "True false" "$(SaysThat $off) $(IsTor $inTor)"

Say "== The whole computer, chosen while the browser is connected"
Press "^{ENTER}"
WaitUntil 180 { (Proxy) -eq 1 -and (SaysThat "Only your browser goes through Tor") } # The proxy is set a moment before the page says so.
Check "the browser is connected" "1 True" "$(Proxy) $(SaysThat "Only your browser goes through Tor")"
ChooseComputer
InTunnel "without a disconnect"
Picture "t15-from-the-browser"
Turn $block "Off"
WaitUntil 60 { -not (HasBlock) }
Check "switched off while connected, the filters go" $false ([bool](HasBlock))
Check "and the switch says what gets past Tor then" $true ((HelpOf $block) -match "can get past Tor")
Turn $block "On"
WaitUntil 60 { HasBlock }
Check "switched on again, they come back" $true ([bool](HasBlock))
InTunnel "with the block again"
Picture "t16-block-again"
ShutDown "while the tunnel stands"
AsBefore "after the end of the program"
Check "nothing has crashed" $false (Test-Path "$saved/crash-report.txt")
if (Test-Path "$saved/crash-report.txt") { Say (Get-Content -Raw "$saved/crash-report.txt") }

Check "the clock did not have to put anything back" $false (Test-Path "$lab/clock.txt")
$clock | Stop-Process -Force -ErrorAction SilentlyContinue
powershell.exe @machine "put back" | Out-Null
if ($script:failed) { Say "RED" } else { Say "GREEN" }
exit 0
