# An installed OnionHop and a copy without a setup on the same Windows: pwsh ci/setup-turns.ps1 <minutes>
# They take turns three times with the whole computer, each with the helper and the tunnel program of its own version. Then the installed one is
# removed, and the copy still works. A copy must never take away what a setup has installed.
# It runs only on machines of GitHub that are thrown away afterwards. Never fails, because every failed run sends a mail.
param([int]$Minutes = 45)
if (-not $env:CI -or $env:GITHUB_ACTIONS -ne "true" -or $env:ONIONHOP_DISPOSABLE_MACHINE -ne "1") { "This is not a machine that is thrown away. Nothing was done."; exit 0 }
. "$PSScriptRoot/setup-common.ps1"

# Without a setup the helper stays beside the window, and puts only the tunnel program where nobody else can write.
$portable = "$($setups.Replace("\", "/"))/portable"
$copies = @{
  "the installed one" = @{ Folder = "$programFiles/OnionHop Preview"; RunsFrom = "$programs/core/3.99.1" }
  "the copy" = @{ Folder = $portable; RunsFrom = "$programs/core/3.99.0, $portable" }
}
$ownData = "^(file|folder) ~\\AppData\\(Roaming|Local)\\OnionHop(-preview)?(\\|\s|$)"

function Use($name, $picture) {
  $script:folder = $copies[$name].Folder
  $script:app = "$folder/OnionHopV3.exe"
  OpenNew
  ConnectComputer $name $picture
  Check "${name}: helper and tunnel are its own" $copies[$name].RunsFrom $script:runsFrom
  Press "^{ENTER}"
  WaitUntil 40 { SaysThat $off }
  ShutDown "of $name"
  Check "${name}: the files of the installed one are complete" "True True True" "$(Test-Path "$programs/core/3.99.1/OnionHopHelper.exe") $(Test-Path "$programs/core/3.99.1/sing-box.exe") $(Test-Path "$programs/core/3.99.1/of-the-setup.txt")"
  Online "after $name"
}

try {
  StartClock $Minutes
  $before = @(State)
  New-Item -ItemType Directory -Force $saved | Out-Null
  Choose @{ "answeredFirstQuestions" = $true; "apps.rules" = $rules; "protection.block" = $true }
  Quietly "install" (Get-Item "$setups/next/*.exe").FullName
  foreach ($turn in 1..3) {
    Say "== Turn $turn"
    Use "the installed one" "s$turn-installed"
    Use "the copy" "s$turn-copy"
  }

  Say "== The installed one is removed"
  Quietly "remove the installed one" (UninstallerOf "$programFiles/OnionHop Preview")
  Check "what the copy needs is still there" "True False False" "$(Test-Path "$programs/core/3.99.0/sing-box.exe") $(Test-Path "$programs/core/3.99.1") $(Test-Path "$programFiles/OnionHop Preview")"
  $script:folder = $portable
  $script:app = "$folder/OnionHopV3.exe"
  OpenNew
  ConnectComputer "the copy alone" "s4-copy-alone"
  Quietly "a setup of the version whose tunnel program the copy uses just now" (Get-Item "$setups/preview/*.exe").FullName @() 7
  Check "it has changed nothing, and the copy is still connected" "False true" "$(Test-Path "$programFiles/OnionHop Preview") $(IsTor $inTor)"
  ShutDown "of the copy alone"
  AsBefore "at the end, but for the helper of the copy" $before "$ownData|^(file|folder) C:\\Program Files\\OnionHop(\\|\s|$)|^file of the helper |^service wintun: "
  Online "at the end"
} catch { Check "the script reached its end" $true "$($_.Exception.Message) $($_.InvocationInfo.PositionMessage)" }
Get-Process OnionHopV3 -ErrorAction SilentlyContinue | Stop-Process -Force
EndClock
exit 0
