# Uses the real app on a real desktop of Windows as people do: pwsh ci/app-windows.ps1
# It starts the real Tor and changes the proxy of the user, so it runs only on a machine of GitHub.
# Never fails, because every failed run sends a mail: what came out is in app-result.txt, which the workflow puts into the
# summary of the run.
Set-Location (Join-Path $PSScriptRoot "..")
if ($env:GITHUB_ACTIONS -ne "true") { "This changes the computer, so it runs only on GitHub."; exit 0 }

$shots = "$PWD/artifacts/app-pictures"
$result = "$PWD/artifacts/app-result.txt"
$folder = "$PWD/artifacts/app"
$app = "$folder/OnionHopV3.exe"
New-Item -ItemType Directory -Force $shots | Out-Null
Set-Content $result ""

. "$PSScriptRoot/app-window.ps1"

dotnet publish src/OnionHop.App -c Release -r win-x64 --self-contained -v quiet --nologo -o $folder
if ($LASTEXITCODE -eq 0) { dotnet build ci/crash-on-request.cs -c Release -v quiet --nologo -o artifacts/crash }
if ($LASTEXITCODE -eq 0) { dotnet run --project tools/OnionHop.Fetch -c Release -- fetch win-x64 "$env:RUNNER_TEMP/package" }
if ($LASTEXITCODE -ne 0) { Say "RED: the build failed."; exit 0 }
Copy-Item -Recurse "$env:RUNNER_TEMP/package/tor", "$env:RUNNER_TEMP/package/licences" $folder

function SecondStart {
  $clock = [Diagnostics.Stopwatch]::StartNew()
  $second = Start-Process $app -PassThru
  [void]$second.Handle
  [void]$second.WaitForExit(30000)
  Check "a second start ends with 0" 0 $second.ExitCode
  WaitUntil 10 { Visible }
  Check "and the window can be seen ($([int]$clock.Elapsed.TotalMilliseconds) ms)" $true (Visible)
  Start-Sleep -Milliseconds 500
  Check "in front of the others" $true (Front)
}
function Connect {
  Press "^2"
  Press "^{ENTER}"
  WaitUntil 180 { (Proxy) -eq 1 }
  Check "connected, Windows has the proxy" 1 (Proxy)
  Check "one Tor runs" 1 (Tors)
}

Say "== The window"
Open
WaitUntil 40 { Visible }
Check "the window opens" $true (Visible)
Start-Sleep 3
Picture "1-start"
Check "the window can be moved at the top of the page" 2 ([Desktop]::PartAt((Window), 500, 30))
Check "and not below it" 1 ([Desktop]::PartAt((Window), 500, 400))
Press "^2"
Start-Sleep 1
Picture "2-settings"
[void][Desktop]::ShowWindow((Window), 3)
Start-Sleep 2
Picture "3-maximized"
[void][Desktop]::ShowWindow((Window), 6)
Start-Sleep 1
Check "it can be minimized" $false (Visible)
SecondStart
Picture "4-after-second-start"
[void][Desktop]::ShowWindow((Window), 9)
[void][Desktop]::PostMessageW((Window), 0x10, 0, 0)
WaitUntil 5 { -not (Visible) }
Check "closed, it is hidden and the program goes on" "False False" "$([Desktop]::IsWindowVisible((Window))) $($script:process.HasExited)"
$quiet = Start-Process $app "--minimized" -PassThru
[void]$quiet.Handle
[void]$quiet.WaitForExit(30000)
Check "a second start with --minimized ends with 0" 0 $quiet.ExitCode
Start-Sleep 2
Check "and shows no window" $false (Visible)
SecondStart
Check "there is one OnionHop" 1 @(Get-Process OnionHopV3 -ErrorAction SilentlyContinue).Count

Say "== With the real Tor"
$before = Proxy
Check "nobody has answered the first questions yet" $false (Select-String -Quiet answeredFirstQuestions "$saved/preferences.json")
Connect
Check "whoever connects has answered them" $true (Select-String -Quiet answeredFirstQuestions "$saved/preferences.json")
$answer = ThroughTor https://check.torproject.org/api/ip | ConvertFrom-Json
Check "a page through Tor says so" $true $answer.IsTor
Press "^1"
Start-Sleep 2
Picture "5-connected"

# Enter on the first relay opens the list of the bridges, and on the last one that of the countries. Here a list is a window of
# its own, and the tests do not have those.
Press "{TAB}{TAB}{ENTER}"
Start-Sleep 1
Picture "6-list-by-keyboard"
Press "{ESC}"
Start-Sleep 1
Picture "7-list-closed"
Press "^2"
Press "^1"
Press "{TAB}{TAB}{TAB}{ENTER}"
Start-Sleep 1
Press "swed"
Start-Sleep 1
Picture "8-countries"
Press "{ESC}"

Say "== What Home says about the connection"
Check "the headline" $true (SaysThat "Only your browser goes through Tor")
Say "      the relays: $(Route)"
Check "all three relays are named" $false ((Route) -match 'Not known yet|Tor chooses|Any country|^ \||\|  \||\| $')
Button "Refresh IP"
WaitUntil 20 { Address }
Check "the address belongs to the country of the exit" (Relay "Exit") (Country (Address))
$beforeLoading = Downloaded
$loaded = [int](ThroughTor -r 0-4999999 -o NUL -w '%{size_download}' https://archive.torproject.org/tor-package-archive/tor-0.4.8.12.tar.gz)
WaitUntil 15 { (Downloaded) - $beforeLoading -ge 0.9 * $loaded }
Check "the amount grows with what is loaded ($loaded bytes, from $beforeLoading to $(Downloaded))" $true ($loaded -gt 1000000 -and (Downloaded) - $beforeLoading -ge 0.9 * $loaded)
Picture "9-amounts"

$old = Address
Button "New Identity"
Start-Sleep 1
Picture "10-new-identity"
WaitUntil 60 { (Address) -and (Address) -ne $old }
Check "New Identity: another address" $true ((Address) -and (Address) -ne $old)
Say "      the relays: $(Route)"
Check "the address belongs to the country of the exit" (Relay "Exit") (Country (Address))
Picture "11-other-route"

Press "^2"
Press "^1"
Press "{TAB}{TAB}{TAB}{ENTER}"
Start-Sleep 1
Press "germ"
Start-Sleep 1
Press "{ENTER}"
WaitUntil 60 { "$(Relay 'Exit') $(Country (Address))" -eq "Germany Germany" }
Check "a chosen exit country arrives" "Germany Germany" "$(Relay 'Exit') $(Country (Address))"
Check "also for the next page" "Germany" (Country (ThroughTor https://check.torproject.org/api/ip | ConvertFrom-Json).IP)
Picture "12-in-germany"

Press "^{ENTER}"
WaitUntil 20 { (Tors) -eq 0 }
Check "disconnected, no Tor is left" "0 0" "$(Tors) $(Listening)"
Check "the proxy is as before" $before (Proxy)
WaitUntil 5 { SaysThat "Your traffic is not going through Tor" }
Check "and the page says so" "True True" "$(SaysThat "Your traffic is not going through Tor") $(Visible)"
Picture "13-disconnected"
Connect
ShutDown "while connected"
Check "the proxy is as before" $before (Proxy)

Say "== The end of the session"
Open "--minimized"
Start-Sleep 8
Check "with --minimized there is no window" $false (Visible)
SecondStart
Connect
Check "no window refuses the end of the session" "0 refused" ([Desktop]::EndSession($script:process.Id))
Check "the proxy is as before" $before (Proxy)
EndsWith 0 "the end of the session"
Check "the place of the window is saved" $true (Test-Path "$saved/window-state.json")
if (Test-Path "$saved/crash-report.txt") { Say (Get-Content -Raw "$saved/crash-report.txt"); $script:failed = $true }

Say "== New bridges after a failure"
# This address belongs to nobody, so the only bridge never answers.
Choose @{ "bridges.use" = "own"; "bridges.country" = "IR"; "connect.timeout" = "30" }
Set-Content "$saved/bridges.json" '{"bridges": [{"text": "192.0.2.1:443 0123456789ABCDEF0123456789ABCDEF01234567"}]}'
function Fails { # The lists are taken away, because nobody gets new ones within the hour, and some have been loaded above.
  Remove-Item "$saved/public-bridges.json" -ErrorAction SilentlyContinue
  Open
  WaitUntil 40 { Visible }
  Start-Sleep 2
  Press "^{ENTER}"
  WaitUntil 90 { SaysThat "Ask Tor for bridges" }
  Start-Sleep 1
}
Fails
Button "Ask Tor for bridges"
Start-Sleep 1
Button "Load new lists"
WaitUntil 10 { SaysThat "OnionHop loads the lists\..*" }
Check "new lists are on their way" $true (SaysThat "OnionHop loads the lists\..*")
ShutDown "while new lists are loaded"
Fails
Picture "14-failed"
Say "      it says: $((Says | Where-Object { $_ -match 'answered|reached|stuck' }) -join ' ')"
Button "Ask Tor for bridges"
Start-Sleep 1
Picture "15-what-the-provider-sees"
Button "Load new lists"
WaitUntil 150 { SaysThat "New lists of bridges are here\." }
Picture "16-lists"
Check "new lists came" $true (SaysThat "New lists of bridges are here\.")
Check "and are kept" $true (Test-Path "$saved/public-bridges.json")
Press "{ESC}"
Start-Sleep 1
Button "Ask Tor for bridges"
Start-Sleep 1
Button "Ask Tor for bridges"
WaitUntil 90 { SaysThat "Tor has sent \d+ bridges?\." }
Picture "17-from-tor"
Check "Tor has sent bridges" $true (SaysThat "Tor has sent \d+ bridges?\.")
Button "Try again"
WaitUntil 240 { (Proxy) -eq 1 }
Check "with them it connects" "1 True" "$(Proxy) $(Visible)"
Check "and the only bridge is not the only way any more" $false (Select-String -Quiet '"own"' "$saved/preferences.json")
Start-Sleep 2
Picture "18-connected-again"
Say "      the relays: $((Says | Where-Object { $_ -match '^(First relay|Bridge|Middle|Exit): ' }) -join ' | ')"

# The block comes later, so the connection does not take this choice. From the first line of the list a step up leads to the last.
$block = "Block the internet if Tor drops"
function NotTaken { SaysThat ".*$block.* comes in a later version, so switch it off for now\. The connection goes on as before\." }
Button "Mode: Only your browser"
Start-Sleep 1
Press "{UP}{ENTER}"
WaitUntil 20 { NotTaken }
Check "a choice that the connection does not take is said" $true (NotTaken)
Check "and the connection goes on" "1 1 True" "$(Proxy) $(Tors) $(SaysThat "Only your browser goes through Tor")"
Check "the switch that it asks for is there" "On" (Stands $block)
Picture "19-not-taken"
Button "Mode: Whole computer"
Start-Sleep 1
Press "{DOWN}{ENTER}"
WaitUntil 20 { -not (NotTaken) }
Check "back to the old choice, there is nothing to say" "False True" "$(NotTaken) $(SaysThat "Mode: Only your browser")"
Check "and the switch is that of the system proxy again" "On" (Stands "System proxy")
ShutDown "while connected"
Check "the proxy is as before" $before (Proxy)

Say "== What this version cannot do yet"
Choose @{ "coverage.mode" = "computer" }
Open
WaitUntil 40 { Visible }
Start-Sleep 2
Press "^{ENTER}"
WaitUntil 20 { SaysThat "This preview cannot block the internet yet" }
Check "the page says that the block comes later" $true (SaysThat "This preview cannot block the internet yet")
Check "and what to do" $true (SaysThat "Switch off .*$block.* below, then connect again\.")
Picture "20-not-yet"
Button "Only my browser this time"
WaitUntil 240 { (Proxy) -eq 1 }
Start-Sleep 2
Check "the browser can use Tor all the same" "1 True" "$(Proxy) $(SaysThat "Only your browser goes through Tor")"
Check "and the choice stays for later" $true (Select-String -Quiet '"coverage.mode": "computer"' "$saved/preferences.json")
Picture "21-only-the-browser"
ShutDown "while connected"
Check "the proxy is as before" $before (Proxy)
Choose @{ "coverage.mode" = "browser" }

Say "== The end right after the start"
Choose @{ "start.connect" = $true }
foreach ($pause in 0, 300, 1000) {
  Open
  WaitUntil 40 { Visible }
  Start-Sleep -Milliseconds $pause
  ShutDown "$pause ms after the window has come"
}
Check "the proxy is as before" $before (Proxy)
Choose @{ "start.connect" = $false }

Say "== A crash"
Check "nothing has crashed until now" $false (Test-Path "$saved/crash-report.txt")
if (Test-Path "$saved/crash-report.txt") { Say (Get-Content -Raw "$saved/crash-report.txt") }
$env:DOTNET_STARTUP_HOOKS = "$PWD/artifacts/crash/crash-on-request.dll"
$env:CRASH_WHEN = "$env:RUNNER_TEMP/crash-now"
Open
WaitUntil 40 { Visible }
Start-Sleep 2
Connect
New-Item $env:CRASH_WHEN | Out-Null
EndsWith -532462766 "a crash while connected"
Check "the proxy is as before" $before (Proxy)
$report = Get-Content -Raw "$saved/crash-report.txt"
Check "the report says what has happened" $true ($report -match "InvalidOperationException: On request")
Check "and neither the address nor the folder of the user" $false ($report.Contains("203.0.113.9") -or $report.Contains($env:USERPROFILE))
Say $report
Remove-Item "$saved/crash-report.txt"
Check "the user has a file that can be opened" $true (Test-Path "$saved/preferences.json")
$env:CRASH_AT = "System.Text.Encodings.Web"
Open
EndsWith -532462766 "a crash while this file is opened"
Check "there is a report too" $true (Select-String -Quiet "InvalidOperationException: On request" "$saved/crash-report.txt")
Remove-Item env:DOTNET_STARTUP_HOOKS
Open
WaitUntil 40 { Visible }
Check "after it the window opens again" $true (Visible)
$script:process.Kill()

if ($script:failed) { Say "RED" } else { Say "GREEN" }
exit 0
