# The page Apps on a real desktop of Windows, with the real Tor and the real tunnel: pwsh ci/app-apps.ps1
# Every rule is made in the window as people do it, and then programs show whether it holds. The mode is "Some apps", so the
# machine keeps its contact without any rule for it.
# It runs only on machines of GitHub that are thrown away afterwards. A clock takes everything away when the time is up.
# Never fails, because every failed run sends a mail: what came out is in app-result.txt, which the workflow puts into the
# summary of the run.
param([int]$Minutes = 35)
Set-Location (Join-Path $PSScriptRoot "..")
if ($env:ONIONHOP_DISPOSABLE_MACHINE -ne "1" -or $env:GITHUB_ACTIONS -ne "true") { "This is not a machine that is thrown away. Nothing was done."; exit 0 }

. "$PSScriptRoot/app-lab.ps1"

# The own country is the one where the page lies that tells whether it was asked through Tor. So it shows whether "Websites
# of your country go direct" holds.
$there = Country ([Net.Dns]::GetHostAddresses("check.torproject.org") | Where-Object AddressFamily -eq InterNetwork | Select-Object -First 1)
$own = "$(Get-Content src/OnionHop.App/Languages/countries.txt | Where-Object { ($_ -split "`t")[1] -eq $there })" -replace "`t.*"
Choose @{ "answeredFirstQuestions" = $true; "bridges.country" = $own }
$second, $blocked, $late, $running = "$lab/tor/SecondCurl.exe", "$lab/tor/BlockedCurl.exe", "$lab/tor/LateCurl.exe", "$lab/direct/RunningCurl.exe"
foreach ($copy in $second, $blocked, $running) { Copy-Item $inTor $copy }
$none = "$env:SystemRoot/System32/curl.exe"
$big = "https://archive.torproject.org/tor-package-archive/tor-0.4.8.12.tar.gz"
$count = "These rules count now\. Restart apps that were open before\."

function Saved($name) { "$(@((Get-Content -Raw "$saved/preferences.json" | ConvertFrom-Json).$name | Sort-Object) -join ", ")" }
function AreSaved($what, $expected, $name = "apps.rules") {
  WaitUntil 5 { (Saved $name) -eq $expected }
  Check $what $expected (Saved $name)
}
function AddByName($program) {
  Button "Add an app"
  WaitUntil 10 { SaysThat "Choose a program file" }
  Start-Sleep 1
  Press $program
  Start-Sleep 1
  Button "Add $program by its name"
  Start-Sleep 1
}
# A line and the button that is marked in it have the same name.
function ChooseLine($name) {
  $line = Parts | Where-Object { try { $_.Current.ControlType -eq [Windows.Automation.ControlType]::ListItem -and $_.Current.Name.StartsWith("${name}: ") } catch { $false } } | Select-Object -First 1
  try { $line.GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select(); $isChosen = $true } catch { $isChosen = $false }
  Check "the line of $name can be chosen" $true $isChosen
  Start-Sleep 1
}
# A change starts the tunnel anew, and the page says when that is over.
function CountsNow($when) {
  WaitUntil 5 { -not (SaysThat $count) }
  WaitUntil 240 { SaysThat $count }
  Check "${when}: the page says that the rules count now" $true (SaysThat $count)
}
# While it still disconnects, the button takes no press, but the page says already that the rules wait for the next connect.
function Disconnect {
  Press "^{ENTER}"
  WaitUntil 60 { SaysThat ".*Disconnected" }
  Check "it is disconnected, and the rules count from the next connect on" "True True" "$(SaysThat ".*Disconnected") $(SaysThat "These rules count from the next connect on\.")"
}
# The address is only compared. Say hides every one.
function ExitOf($program) {
  foreach ($try in 1..5) {
    $text = & $program --silent --noproxy "*" --max-time 30 https://check.torproject.org/api/ip
    if ("$text" -match '"IP":"([^"]+)"') { return $Matches[1] }
    Start-Sleep 1
  }
}
function Load($program) { Start-Process $program "--silent", "--noproxy", "*", "--limit-rate", "20k", "--retry", "99", "--retry-all-errors", "--output", "NUL", $big -WindowStyle Hidden -PassThru }

# A download that fails with its connection, because it does not try again. One exit in many does not work, so it is started a
# few times. Slower than this it would lose its end: Tor waits 15 s for a program that takes nothing, and then hangs up.
function Hold($program) {
  $file = "$lab/$([IO.Path]::GetFileNameWithoutExtension($program)).part"
  foreach ($try in 1..5) {
    Remove-Item $file -ErrorAction SilentlyContinue
    $load = Start-Process $program "--silent", "--noproxy", "*", "--limit-rate", "200k", "--output", $file, $big -WindowStyle Hidden -PassThru
    [void]$load.Handle
    WaitUntil 60 { $load.HasExited -or (Test-Path $file) }
    if (-not $load.HasExited) { break }
  }
  $load
}
function HowItEnded($load) { # What the tunnel has already got still comes, so also one without a connection goes on for a while.
  WaitUntil 300 { $load.HasExited }
  if (-not $load.HasExited) { $load | Stop-Process -Force; return "not at all" }
  Say "      a download has ended with $($load.ExitCode) after $([int]($load.ExitTime - $load.StartTime).TotalSeconds) s" | Out-Host
  if ($load.ExitCode -eq 0) { "complete" } else { "broken" }
}

# As Discord and many others lie on the disk: the menu starts an updater, and the program itself lies in a folder that has
# another name after each update.
$chat = "$env:LOCALAPPDATA/LabChat"
New-Item -ItemType Directory -Force "$chat/app-1.0.1", "$chat/app-1.0.2" | Out-Null
Copy-Item $inTor "$chat/Update.exe"
Copy-Item $inTor "$chat/app-1.0.1/LabChat.exe"
$link = (New-Object -ComObject WScript.Shell).CreateShortcut("$env:APPDATA/Microsoft/Windows/Start Menu/Programs/LabChat.lnk")
$link.TargetPath = "$chat/Update.exe".Replace("/", "\")
$link.Save()

BeginLab
Say "== The page before a connect"
Open
WaitUntil 40 { Visible }
Start-Sleep 3
Press "^5"
WaitUntil 10 { SaysThat "The rules for apps and websites have no effect in this mode\." }
Check "with only the browser it says that rules have no effect" $true (SaysThat "The rules for apps and websites have no effect in this mode\.")
Picture "a01-browser"
Use "Some apps"
WaitUntil 5 { SaysThat "No app has a rule yet\." }
Check "with some apps it says that there is none yet, and what the mode means for both sides" "True True" "$(SaysThat "No app has a rule yet\.") $(SaysThat "Apps with Tor hide your address\. Apps with Direct and all other apps connect directly, and websites see your own address\.")"
Check "and that a ping goes out directly" $true (SaysThat "Programs in WSL, virtual machines and containers .* A ping always goes out directly, also from an app with Tor\.")
Picture "a02-none"
Button "Add an app"
Start-Sleep 4
Picture "a03-add"
Say "      programs in the list: $(@(Parts | Where-Object { try { $_.Current.ControlType -eq [Windows.Automation.ControlType]::ListItem } catch { $false } }).Count)"
Press "{ESC}"
foreach ($program in "TorCurl.exe", "SecondCurl.exe", "LateCurl.exe", "BlockedCurl.exe", "DirectCurl.exe") { AddByName $program }
Use "BlockedCurl: Blocked"
Use "DirectCurl: Direct"
AreSaved "what was clicked is saved" "blocked name:BlockedCurl.exe, direct name:DirectCurl.exe, tor name:LateCurl.exe, tor name:SecondCurl.exe, tor name:TorCurl.exe"
Check "the page says from when on the rules count" $true (SaysThat "These rules count from the next connect on\.")
Picture "a04-five"

Say "== Every program goes the way of its rule"
Check "without a connection nothing is in Tor or blocked" "false false false false" "$(IsTor $inTor) $(IsTor $second) $(IsTor $blocked) $(IsTor $direct)"
Press "^{ENTER}"
WaitUntil 240 { SaysThat $count }
CountsNow "connected"
Check "the helper, one tunnel and one Tor run" "OnionHopHelper sing-box 1" "$(OfTheTunnel) $(Tors)"
Copy-Item $inTor $late
Check "two with Tor are in Tor, and one that has come only now" "true true true" "$(IsTor $inTor) $(IsTor $second) $(IsTor $late)"
Check "Direct is not, nor is a program without a rule" "false false" "$(IsTor $direct) $(IsTor $none)"
Check "a blocked one gets no page" "no page" (IsTor $blocked 2)
Picture "a05-connected"

Say "== A new route for one app"
$first, $other = (ExitOf $inTor), (ExitOf $second)
Say "      the two come out $(if ($first -eq $other) { "at the same exit" } else { "at two exits" })"
# Tor can change an exit by itself at any time, but nothing except a new route closes a connection that is open.
$mine, $others = (Hold $inTor), (Hold $second)
Check "both have a download that is open" "False False" "$($mine.HasExited) $($others.HasExited)"
ChooseLine "TorCurl"
Picture "a06-chosen"
foreach ($try in 1..4) { # Tor can choose the same exit again by chance.
  Button "New route"
  WaitUntil 10 { SaysThat "New route for TorCurl\. .*" }
  if ($try -eq 1) { Check "the open download of that app breaks, and the one of the other app does not" "broken complete" "$(HowItEnded $mine) $(HowItEnded $others)" }
  $now = ExitOf $inTor
  if ($now -ne $first) { break }
}
Check "the page says for whom it was" $true (SaysThat "New route for TorCurl\. Its open downloads start again, other apps keep theirs\.")
Check "that app comes out elsewhere" $true ([bool]$now -and $now -ne $first)
Picture "a07-new-route"

Say "== Another way while connected"
Use "BlockedCurl: Tor"
CountsNow "blocked becomes Tor"
Check "it is in Tor now, and the others are as before" "true true false" "$(IsTor $blocked) $(IsTor $inTor) $(IsTor $direct)"
Use "BlockedCurl: Direct"
CountsNow "Tor becomes Direct"
Check "it is not in Tor any more" "false true" "$(IsTor $blocked) $(IsTor $inTor)"
Use "BlockedCurl: Blocked"
CountsNow "Direct becomes Blocked"
Check "it gets no page any more" "no page true" "$(IsTor $blocked 2) $(IsTor $inTor)"

Say "== A rule for a website"
Use "Websites: No rules"
WaitUntil 5 { SaysThat "No website has a rule yet\." }
Use "Add a website"
Press "^acheck.torproject.org"
Button "Add as Blocked"
Start-Sleep 1
Use "What the rule is for"
Press "{DOWN}{DOWN}"
WaitUntil 5 { SaysThat "The name of a public list, .*" }
Check "a category can be chosen" $true (SaysThat "The name of a public list, .*")
Use "Add a website"
Press "^ano-such-list-anywhere"
Button "Add as Direct"
WaitUntil 5 { SaysThat "This list is missing, .*" }
Check "a list that is missing is said" $true (SaysThat "This list is missing, so the rule does nothing yet\. It comes through Tor and counts from the connect after that\.")
AreSaved "both rules are saved" "blocked domain:check.torproject.org, direct category:no-such-list-anywhere" "sites.rules"
Picture "a08-websites"
Press "{ESC}"
CountsNow "a website is blocked"
Check "no program gets this website" "no page no page" "$(IsTor $inTor 2) $(IsTor $direct 2)"
$codes = foreach ($program in $inTor, $direct) { & $program --silent --noproxy "*" --max-time 60 --retry 2 --retry-all-errors --output NUL https://www.torproject.org/; $LASTEXITCODE }
Check "but another one" "0 0" "$codes"
WaitUntil 120 { SaysThat "1 rule for websites does nothing yet, because its list is missing\." }
Check "the page says that a rule does nothing" $true (SaysThat "1 rule for websites does nothing yet, because its list is missing\.")
Use "Websites: 2 rules"
WaitUntil 120 { SaysThat "There is no public list with this name, so the rule does nothing\." }
Check "Tor has asked for the list, and nobody has it" $true (SaysThat "There is no public list with this name, so the rule does nothing\.")
Use "check.torproject.org: Direct"
Press "{ESC}"
CountsNow "the website goes direct"
Check "now this website sees the address also of a program in Tor" "false false" "$(IsTor $inTor) $(IsTor $second)"
Use "Websites: 2 rules"
Button "Remove"
Start-Sleep 1
Button "Remove"
WaitUntil 5 { SaysThat "No website has a rule yet\." }
AreSaved "both are removed" "" "sites.rules"
Press "{ESC}"
CountsNow "without a rule for a website"
Check "the program is in Tor there again" "true" (IsTor $inTor)

Say "== Websites of the own country, and a list that is damaged"
Say "      the page about Tor lies in $there ($own)"
$list = "$saved/site-lists/geoip-$($own.ToLowerInvariant()).srs"
Turn "Websites of your country go direct" "On"
$leftOut = "Left out: this list was missing or broken. The rule counts from the next connect on."
Check "the page says that the list is not here yet" $true ((HelpOf "Websites of your country go direct").StartsWith("This list is missing, "))
CountsNow "the own country goes direct"
WaitUntil 120 { Test-Path $list }
Check "its list has come, and until the next connect the website is seen through Tor" "True true" "$(Test-Path $list) $(IsTor $inTor)"
Check "the page says from when on the rule counts" $leftOut (HelpOf "Websites of your country go direct")
Picture "a09-country"
Disconnect
AsBefore "after the disconnect" "^program OnionHop(Helper|V3)$"
Press "^{ENTER}"
CountsNow "connected with the list"
Check "nothing is left out any more" "$there. They then see your own address." (HelpOf "Websites of your country go direct")
Check "a website there sees the address also of a program in Tor, and a blocked one still gets nothing" "false no page" "$(IsTor $inTor) $(IsTor $blocked 2)"
Picture "a10-country-counts"
Disconnect
[IO.File]::WriteAllBytes($list, [Text.Encoding]::ASCII.GetBytes("SRS" + "damaged " * 100))
Press "^{ENTER}"
CountsNow "connected with a damaged list"
Check "the page says that it was left out" $leftOut (HelpOf "Websites of your country go direct")
Check "without the list its rule does nothing, and the others count" "true false no page" "$(IsTor $inTor) $(IsTor $direct) $(IsTor $blocked 2)"
Picture "a11-damaged"
Turn "Websites of your country go direct" "Off"
CountsNow "without the own country"

Say "== Programs that run"
$loads = (Load $second), (Load $running)
Press "^1"
Press "^5"
Start-Sleep 4
ChooseLine "SecondCurl"
Button "Only this program"
Start-Sleep 1
Check "the rule by name has become one for its file" $true ((Saved "apps.rules").Contains("tor path:C:\lab\tor\SecondCurl.exe"))
Button "Add an app"
Start-Sleep 4
Press "runningcurl"
Start-Sleep 1
Picture "a12-running"
Press "{ENTER}"
Start-Sleep 1
AreSaved "one that runs is added from the list" "blocked name:BlockedCurl.exe, direct name:DirectCurl.exe, tor name:LateCurl.exe, tor name:TorCurl.exe, tor path:C:\lab\direct\RunningCurl.exe, tor path:C:\lab\tor\SecondCurl.exe"
CountsNow "with two rules for files"
Check "both are in Tor" "true true" "$(IsTor $second) $(IsTor $running)"
Button "Remove"
Start-Sleep 1
Check "the last one is removed" $false ((Saved "apps.rules").Contains("RunningCurl"))
CountsNow "one rule less"
Check "it goes out directly again" "false" (IsTor $running)
Button "Undo"
Start-Sleep 1
Check "and that can be undone" $true ((Saved "apps.rules").Contains("RunningCurl"))
CountsNow "the rule is back"
Check "it is in Tor again" "true" (IsTor $running)
Picture "a13-end"
Button "Add an app"
Start-Sleep 4
Press "labchat"
Start-Sleep 1
Press "{ENTER}"
Start-Sleep 1
Check "a program whose menu entry starts an updater gets a rule for its folder" $true ((Saved "apps.rules").Contains("tor folder:$("$chat".Replace("/", "\"))"))
CountsNow "with a program that updates itself"
Copy-Item $inTor "$chat/app-1.0.2/LabChat.exe"
Check "it is in Tor, and its next version too" "true true" "$(IsTor "$chat/app-1.0.1/LabChat.exe") $(IsTor "$chat/app-1.0.2/LabChat.exe")"
Picture "a14-updated"
$loads | Stop-Process -Force -ErrorAction SilentlyContinue

Say "== The end"
Disconnect
AsBefore "after the last disconnect" "^program OnionHop(Helper|V3)$"
Check "no program is in Tor or blocked any more" "false false false" "$(IsTor $inTor) $(IsTor $second) $(IsTor $blocked)"
ShutDown "after the page Apps"
AsBefore "after the end of the program"
EndLab
exit 0
