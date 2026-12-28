# Uses every page of the real app on a real desktop of Windows as people do: pwsh ci/app-pages.ps1
# It takes the program that app-windows.ps1 has built, starts the real Tor and changes the proxy of the user, so it runs
# only on a machine of GitHub. Never fails, because every failed run sends a mail: what came out is in app-result.txt.
Set-Location (Join-Path $PSScriptRoot "..")
if ($env:GITHUB_ACTIONS -ne "true") { "This changes the computer, so it runs only on GitHub."; exit 0 }

$shots = "$PWD/artifacts/app-pictures"
$result = "$PWD/artifacts/app-result.txt"
$folder = "$PWD/artifacts/app"
$app = "$folder/OnionHopV3.exe"
. "$PSScriptRoot/app-window.ps1"

# A button is pressed, a line of a list is chosen, and a field gets the keyboard.
function Use($name) {
  $isUsed = $false
  $named = @(Parts | Where-Object { try { $_.Current.Name -eq $name } catch { $false } })
  [array]::Reverse($named) # The last one first, because a sheet lies over the page.
  foreach ($part in $named) {
    foreach ($way in { $part.GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select() }, { $part.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke() },
      { if ($part.Current.ControlType -ne [Windows.Automation.ControlType]::Edit) { throw }; $part.SetFocus() }) {
      try { if (-not $isUsed) { & $way; $isUsed = $true } } catch { }
    }
  }
  Check "'$name' can be used" $true $isUsed
  Start-Sleep -Milliseconds 500
}
function Tip($pattern) { "$(Parts | ForEach-Object { try { if ($_.Current.Name -match "^($pattern)$") { $_.Current.HelpText } } catch { } } | Select-Object -Last 1)" }
function ListensAt($port) { @(Get-NetTCPConnection -State Listen -LocalAddress 127.0.0.1 -LocalPort $port -ErrorAction SilentlyContinue).Count }
function ProxyServer { (Get-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Internet Settings').ProxyServer }
function IsTor($proxy) { "$((curl.exe -s --max-time 60 --retry 3 --retry-all-errors -x $proxy https://check.torproject.org/api/ip | ConvertFrom-Json).IsTor)" }

# What must not stand in the log, in the report or in a file, because people post them in public. The answer names only the
# kind, because this result is public too.
function Unclean($text) {
  if ($text -match '(?<![\d.])(?!127\.|0\.)(\d{1,3}\.){3}\d{1,3}(?![\d.])') { "an address" }
  if ($text -match '(?i)(?<![0-9a-z:])([0-9a-f]{1,4}:){3,}|::[0-9a-f]{1,4}:') { "an IPv6 address" }
  if ($text -match '(?i)[0-9a-f]{40}|cert=|\$[0-9a-f]{8}') { "a fingerprint or a key" }
  foreach ($line in $pasted) { if ($text.Contains(($line -split ' ')[1]) -or $text.Contains(($line -split ' ')[2].Substring(0, 12))) { "a part of a bridge"; break } }
  if ($relay -and $text -match "\b$([regex]::Escape($relay))\b") { "the chosen relay" }
  foreach ($word in $env:USERPROFILE, $env:USERNAME, $env:COMPUTERNAME) { if ($text -match [regex]::Escape($word)) { "the user or the computer"; break } }
}

Say "== Every page opens"
$before = Proxy
Get-Process OnionHopV3, tor -ErrorAction SilentlyContinue | Stop-Process -Force
Remove-Item -Recurse -Force $saved -ErrorAction SilentlyContinue
Open
WaitUntil 40 { Visible }
Start-Sleep 3
$words = "Your traffic is not going through Tor", "Search all settings", "Country, relay or fingerprint", "Start scan", "This page is not ready yet.", "Search the log", "Where the bridges come from"
foreach ($page in 1..7) {
  Press "^$page"
  WaitUntil 10 { SaysThat ([regex]::Escape($words[$page - 1])) }
  Check "page $page is there" $true (SaysThat ([regex]::Escape($words[$page - 1])))
  Picture "page-$page"
}
Press "^2"
foreach ($part in "Network", "Advanced") { Use $part; Picture "page-2-$($part.ToLower())" }
Check "the last part of the settings is there" $true (SaysThat "One exit relay")
Press "^7"
Button "Licences"
WaitUntil 10 { SaysThat "Avalonia" }
Picture "page-7-licences"
Button "$(Says | Where-Object { $_ -match '^Tor [\d.]+$' } | Select-Object -First 1)"
WaitUntil 10 { SaysThat ".*the license for Tor," }
Check "a licence can be read without the internet" $true (SaysThat ".*the license for Tor,")
Press "{ESC}"
Press "{ESC}"

Say "== A pasted public bridge is tested and used"
# From the public list in the repository. No line of it is ever printed.
$lines = @(Get-Content data/bridges/obfs4.txt | Where-Object { $_ -match '^obfs4 ' })
$pasted = @(0..9 | ForEach-Object { $lines[$_ * 6] })
Press "^4"
Button "Add bridges"
WaitUntil 5 { SaysThat "Paste your bridge lines" }
Set-Clipboard ($pasted -join "`r`n")
Press "^v"
WaitUntil 5 { SaysThat "10 bridges found\." }
Check "all pasted lines are bridges" $true (SaysThat "10 bridges found\.")
Button "Add"
WaitUntil 5 { SaysThat "10 bridges chosen" }
Check "they are in the list and chosen" $true (SaysThat "10 bridges chosen")
Button "Test"
WaitUntil 150 { SaysThat "Tested: 10 of 10\. Answers: \d+\." }
Say "      $(Says | Where-Object { $_ -match '^Tested: ' } | Select-Object -First 1)"
Check "some of them answer" $true (SaysThat "Tested: 10 of 10\. Answers: [1-9]\d*\.")
Picture "bridges-tested"
Button "Use only these"
WaitUntil 5 { SaysThat "Only 10 bridges are used now\." }
Check "only they are used" "True True" "$(SaysThat "Only 10 bridges are used now\.") $(Select-String -Quiet '"bridges.use": "own"' "$saved/preferences.json")"
Press "^{ENTER}"
WaitUntil 240 { (Proxy) -eq 1 }
Check "with them it connects" "1 1" "$(Proxy) $(Tors)"
Press "^1"
Press "^4"
WaitUntil 20 { SaysThat "in use" }
Check "the page marks the one that is in use" $true (SaysThat "in use")
Picture "bridges-in-use"
Press "^1"
WaitUntil 10 { SaysThat "Bridge: obfs4" }
Check "Home names it too" "True True" "$(SaysThat "Bridge: obfs4") $(SaysThat "Bridges: Only your bridges")"
Check "a page through Tor says so" "True" (IsTor "socks5h://127.0.0.1:9050")

Say "== A setting changed while connected counts"
Press "^2"
Use "Network"
Use "SOCKS port"
Press "^a"
Press "9150{ENTER}"
WaitUntil 90 { (ListensAt 9150) -eq 1 -and (Proxy) -eq 1 }
Check "Tor listens at the new port and not at the old one" "1 0" "$(ListensAt 9150) $(ListensAt 9050)"
Check "a page through it says so" "True" (IsTor "socks5h://127.0.0.1:9150")
Picture "settings-other-port"
Button "Back to: 9050"
WaitUntil 90 { (ListensAt 9050) -eq 1 -and (Proxy) -eq 1 }
Check "and back" "1 0 True" "$(ListensAt 9050) $(ListensAt 9150) $(IsTor "socks5h://127.0.0.1:9050")"
Use "HTTP port"
Press "^a"
Press "9180{ENTER}"
WaitUntil 60 { (ProxyServer) -match ":9180" }
Check "another HTTP port reaches Windows, and a page comes through it" "http=127.0.0.1:9180;https=127.0.0.1:9180 True" "$(ProxyServer) $(IsTor "http://127.0.0.1:9180")"
Button "Back to: 9080"
WaitUntil 60 { (ProxyServer) -match ":9080" }
Check "and back again" "http=127.0.0.1:9080;https=127.0.0.1:9080 True" "$(ProxyServer) $(IsTor "http://127.0.0.1:9080")"
Turn "System proxy" "Off"
WaitUntil 15 { (Proxy) -eq $before }
Check "without the system proxy Windows has the old one, and Tor goes on" "$before 1" "$(Proxy) $(Tors)"
Turn "System proxy" "On"
WaitUntil 15 { (Proxy) -eq 1 }
Check "and with it again" "1 1" "$(Proxy) $(Tors)"

Say "== A chosen exit relay arrives"
Press "^3"
Start-Sleep 1
Use "Country, relay or fingerprint"
Press "germ"
WaitUntil 60 { SaysThat "Any relay in Germany" }
$all = @(Says)
$relay = $all[([array]::IndexOf($all, "Any relay in Germany"))..($all.Count - 1)] | Where-Object { $_ -notin "Any relay in Germany", "Tor chooses one of them." } | Select-Object -First 1
Use $relay
Check "the relay is saved" $true (Select-String -Quiet '"route.exitRelay": "[0-9A-F]{40}"' "$saved/preferences.json")
Picture "relays-chosen"
Press "^1"
WaitUntil 90 { (Tip "Exit: Germany").StartsWith("$relay.") }
Check "the exit is this relay" $true ((Tip "Exit: Germany").StartsWith("$relay."))
Check "and pages see an address in its country" "Germany" (Country (ThroughTor https://check.torproject.org/api/ip | ConvertFrom-Json).IP)
Picture "home-chosen-relay"

Say "== The log fills, and the report is clean"
Press "^6"
WaitUntil 10 { SaysThat ".*Connected" }
Use "Search the log"
Press "Bootstrapped 100"
WaitUntil 10 { SaysThat ".*Bootstrapped 100%.*" }
Check "the log has what Tor says, and the search finds it" "True False" "$(SaysThat ".*Bootstrapped 100%.*") $(SaysThat ".*The system proxy is on")"
Picture "logs-found"
Press "^a"
Press "The system proxy is"
WaitUntil 10 { SaysThat ".*OnionHop: The system proxy is on" }
Check "and what OnionHop has done" "True True" "$(SaysThat ".*OnionHop: The system proxy is off") $(SaysThat ".*OnionHop: The system proxy is on")"
Button "Clear the search"
Picture "logs"
Button "Copy report"
WaitUntil 5 { SaysThat "Exactly this text is copied\..*" }
$report = "$(Says | Where-Object { $_.StartsWith("OnionHop 3.") } | Select-Object -First 1)"
Check "the report is there" $true ($report.Length -gt 500)
Set-Clipboard "nothing"
Button "Copy"
WaitUntil 10 { "$(Get-Clipboard -Raw)".StartsWith("OnionHop 3.") }
$copied = "$(Get-Clipboard -Raw)"
Check "exactly this text is copied ($($copied.Length) letters)" $true (($copied -replace '\s+', ' ').Trim() -ceq ($report -replace '\s+', ' ').Trim())
Check "the report is clean" "" "$(Unclean $report)"
Picture "report"
if (-not (Unclean $report)) { Say $report }
Press "{ESC}"
WaitUntil 5 { SaysThat "Export" }
Check "Escape leads back to the log" $true (SaysThat "Export")

# The window of the system asks where to. The log goes on meanwhile.
$file = "$env:RUNNER_TEMP\exported-log.txt"
Use "Export"
WaitUntil 20 { $front = [Desktop]::GetForegroundWindow(); $front -ne (Window) -and [Desktop]::IsWindowVisible($front) }
Start-Sleep 1
Picture "logs-export"
[Windows.Forms.SendKeys]::SendWait("^a")
[Windows.Forms.SendKeys]::SendWait("$file{ENTER}")
WaitUntil 15 { (Get-Item $file -ErrorAction SilentlyContinue).Length -gt 0 }
$exported = if (Test-Path $file) { Get-Content -Raw $file } else { "" }
Check "the whole log is in the file" "True True" "$($exported -match "OnionHop: Connected") $($exported -match "Bootstrapped 100%")"
Check "and it is clean" "" "$(Unclean $exported)"

Press "^{ENTER}"
WaitUntil 30 { SaysThat ".*Disconnected" }
Check "the page goes on with the end" $true (SaysThat ".*Disconnected")
WaitUntil 20 { (Tors) -eq 0 }
Check "disconnected, the proxy is as before" "$before 0" "$(Proxy) $(Tors)"
Picture "logs-end"
ShutDown "after all pages"
if (Test-Path "$saved/crash-report.txt") { Say (Get-Content -Raw "$saved/crash-report.txt"); $script:failed = $true }

if ($script:failed) { Say "RED: the pages" } else { Say "GREEN: the pages" }
exit 0
