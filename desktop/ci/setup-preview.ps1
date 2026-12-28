# The setup of the preview on a real Windows that has an OnionHop 3.13 with its shortcuts, settings, bridges and logon task:
#   pwsh ci/setup-preview.ps1 <minutes>
# Installed with the mouse, used with the whole computer and the block, updated over itself, removed while connected, after a
# crash and with Tor-only mode on. Each time everything of 3.13 and of Windows is compared with what was there before.
# It runs only on machines of GitHub that are thrown away afterwards. Never fails, because every failed run sends a mail.
param([int]$Minutes = 45)
if (-not $env:CI -or $env:GITHUB_ACTIONS -ne "true" -or $env:ONIONHOP_DISPOSABLE_MACHINE -ne "1") { "This is not a machine that is thrown away. Nothing was done."; exit 0 }
. "$PSScriptRoot/setup-common.ps1"

$folder = "$programFiles/OnionHop Preview"
$app = "$folder/OnionHopV3.exe"
$setup = (Get-Item "$setups/preview/*.exe").FullName
$next = (Get-Item "$setups/next/*.exe").FullName
$version, $nextVersion = "3.99.0", "3.99.1"
$id = "{70F32110-E37B-4D89-AE05-815C6C28AB06}_is1"
$run = "HKCU:\Software\Microsoft\Windows\CurrentVersion\Run"

# What the uninstaller leaves and tells: the settings, the files of Tor and the driver of the tunnel.
$ownData = "^(file|folder) ~\\AppData\\(Roaming|Local)\\OnionHop-preview(\\|\s|$)|^service wintun: "
# Where 3.13 writes by itself as soon as somebody uses it.
$ofOld = "^(file|folder) ~\\AppData\\(Roaming|Local)\\OnionHop( V3)?(\\|\s|$)|^folder C:\\ProgramData\\OnionHop$"
# What the setup brings, and nothing else. The note about the proxy is empty while OnionHop is closed.
$own = "$ownData|^(file|folder) C:\\Program Files\\OnionHop( Preview)?(\\|\s|$)|^file C:\\ProgramData\\Microsoft\\Windows\\Start Menu\\Programs\\OnionHop Preview\.lnk |^installed OnionHop Preview |^file ~\\AppData\\Local\\OnionHop\\system-proxy-before\.txt E3B0C44298FC1C149AFBF4C8996FB92427AE41E4649B934CA495991B7852B855$"

function Remove($when) {
  Quietly "remove, $when" (UninstallerOf $folder)
  RemoveContact
  AsBefore "removed, $when" $before $ownData
  Online "removed, $when"
}

try {
  StartClock $Minutes
  Say "== An OnionHop 3.13 as people have it"
  InstallOld
  OpenOld
  CloseOld
  SaveOldBridges
  Set-ItemProperty $run OnionHop "`"$($old.Replace("/", "\"))`" --minimized"
  AddLogonTask
  Start-Sleep 5
  $before = @(State)
  $kinds = "file", "folder", "task", "service", "installed", "firewall rule", "route", "proxy", "program"
  Say "      the state has $($before.Count) lines: $(($kinds | ForEach-Object { $kind = $_; "$(@($before -match "^$kind ").Count) of '$kind'" }) -join ", ")"
  Online "before the setup"

  Say "== The comparison finds what somebody leaves"
  AsBefore "after nothing at all" $before
  $bridges = "$env:APPDATA/OnionHop/saved-bridges.json"
  $text = [IO.File]::ReadAllText($bridges)
  Set-Content "$env:APPDATA/OnionHop/planted.txt" "planted"
  [IO.File]::WriteAllText($bridges, "$text ")
  Register-ScheduledTask Planted -Action (New-ScheduledTaskAction -Execute cmd.exe) | Out-Null
  New-NetFirewallRule -DisplayName Planted -Name Planted -Direction Outbound -Action Allow | Out-Null
  Set-ItemProperty $run Planted "planted.exe"
  sc.exe create Planted binPath= C:\planted.exe start= demand | Out-Null
  New-NetRoute -InterfaceIndex 1 -DestinationPrefix 192.0.2.0/24 -PolicyStore ActiveStore | Out-Null
  $found = Difference $before "^$"
  foreach ($kind in "new file .*planted\.txt", "new file .*saved-bridges\.json", "gone file .*saved-bridges\.json", "new task .*Planted", "new firewall rule Planted", "new starts with Windows, Run Planted", "new service Planted", "new route 192\.0\.2\.0") {
    Check "it finds: $kind" $true (@($found -match "^$kind").Count -gt 0)
  }
  Remove-Item "$env:APPDATA/OnionHop/planted.txt"
  [IO.File]::WriteAllText($bridges, $text)
  Unregister-ScheduledTask Planted -Confirm:$false
  Remove-NetFirewallRule -Name Planted
  Remove-ItemProperty $run Planted
  sc.exe delete Planted | Out-Null
  Remove-NetRoute -InterfaceIndex 1 -DestinationPrefix 192.0.2.0/24 -Confirm:$false
  AsBefore "with all of it gone again" $before

  Say "== Installed with the mouse, in English"
  Walk "setup in English" $setup "/LANG=en" "p1-english"
  Check "it says that it is not finished" $true (SaidThat "do not rely on it if your safety depends on it")
  Check "it says what about OnionHop 3" $true (SaidThat "Do not use both at the same time")
  WaitUntil 60 { Visible }
  Check "the last page starts OnionHop" $true (Visible)
  TakeRunning
  Start-Sleep 5
  Picture "p2-first-start"
  Say "      its first page says: $((Says | Select-Object -Unique -First 30) -join " / ")"
  Check "the bridges of 3.13 are in the list" $true (SaysThat ".*2 bridges are now in your list\.")
  ShutDown "after the first start"
  AsBefore "installed" $before $own
  Check "the list of programs has both" "installed OnionHop Preview $version as $id, installed OnionHop V3 version 3.13 3.13 as {A7E27E1E-1598-41B3-B1C2-8A7F2F4F0D33}_is1" "$(Listed "OnionHop Preview"), $(Listed "OnionHop V3")"
  Check "nobody but administrators can write what it has installed" "" ((@(Writers $folder) + @(Writers $programs) | Sort-Object -Unique) -join ", ")
  Check "that would be noticed, as in the folder of 3.13" $true (@(Writers $oldFolder).Count -gt 0)
  Check "the helper lies only in its own folder" "False False True True" "$(Test-Path "$folder/OnionHopHelper.exe") $(Test-Path "$folder/vpn") $(Test-Path "$programs/core/$version/OnionHopHelper.exe") $(Test-Path "$programs/core/$version/sing-box.exe")"
  $shortcut = (New-Object -ComObject WScript.Shell).CreateShortcut("$env:ProgramData\Microsoft\Windows\Start Menu\Programs\OnionHop Preview.lnk")
  Check "the shortcut leads to it" $app $shortcut.TargetPath.Replace("\", "/")

  Say "== Connected, first the browser and then the whole computer with the block"
  Choose @{ "answeredFirstQuestions" = $true; "apps.rules" = $rules; "protection.block" = $true }
  OpenNew
  if (SaysThat "Continue") { Button "Continue"; Start-Sleep 1 }
  ConnectBrowser "installed" "p3-browser"
  Press "^{ENTER}"
  WaitUntil 40 { SaysThat $off }
  ConnectComputer "installed" "p4-computer"
  Check "helper and tunnel run from the folder of the setup" "$programs/core/$version" $script:runsFrom

  Say "== Updated over itself while the whole computer is connected"
  Quietly "the same version again" $setup
  Check "it has closed OnionHop, and nothing of the tunnel is left" "True 0 0" "$($script:process.HasExited) $(OfTheTunnel) $(Tors)"
  $settings = (Get-FileHash "$saved/preferences.json").Hash
  AsBefore "updated to the same version" $before $own
  Online "updated to the same version"
  OpenNew
  ConnectComputer "after the update" "p5-after-update"
  Quietly "the next version" $next
  Check "the settings are still the same" $settings (Get-FileHash "$saved/preferences.json").Hash
  AsBefore "updated to the next version" $before $own
  Online "updated to the next version"
  Check "only the helper of the new version is there" $nextVersion ((Get-ChildItem "$programs/core").Name -join " ")
  Check "it stands once in the list" "installed OnionHop Preview $nextVersion as $id" (Listed "OnionHop Preview")

  Say "== Removed while the whole computer is connected, after it was set to start with Windows"
  OpenNew
  ConnectComputer "the next version" "p6-next-version"
  Set-ItemProperty $run OnionHop-preview "`"$($app.Replace("/", "\"))`" --minimized"
  Remove "while connected"

  Say "== Removed after a crash that leaves the block, with Tor-only mode on"
  Quietly "install again" $setup
  OpenNew
  SwitchTorOnlyOn "p7-tor-only"
  Check "Tor-only mode is on" "Block" (Outbound)
  ConnectComputer "with Tor-only mode" "p8-tor-only-connected"
  Get-Process OnionHopV3 | Where-Object { $_.Path.Replace("\", "/") -eq $app } | Stop-Process -Force
  WaitUntil 15 { -not (OfTheTunnel) }
  Check "the block stands without OnionHop" "0 True" "$(OfTheTunnel) $(HasBlock)"
  Remove "after the crash"

  Say "== Tor-only mode of 3.13 stays on, and the uninstaller says so"
  Quietly "install once more" $setup
  & $oldCli tor-only on | Out-Null
  AddContact
  $record = (Get-FileHash "$env:ProgramData/OnionHop/tor-only-mode.json").Hash
  Quietly "remove, with the mode of 3.13" (UninstallerOf $folder)
  Check "the mode of 3.13 is still on" "Block $record" "$(Outbound) $((Get-FileHash "$env:ProgramData/OnionHop/tor-only-mode.json").Hash)"
  & $oldCli tor-only off | Out-Null
  RemoveContact
  AsBefore "switched off by 3.13" $before "$ownData|$ofOld"

  Say "== In German, while the window of 3.13 is open"
  OpenOld
  $open = (OldVersions | ForEach-Object Id | Sort-Object) -join " "
  Walk "setup in German" $setup "/LANG=de" "p9-german"
  Start-Sleep 5
  Check "the setup leaves 3.13 open" $open ((OldVersions | ForEach-Object Id | Sort-Object) -join " ")
  Check "the preview is there" $true (Test-Path $app)
  Walk "uninstaller in German" (UninstallerOf $folder) @() "p10-german-remove"
  Check "it says where the settings are" $true (SaidThat "(?s) %APPDATA%,.* Wintun ")
  Check "the uninstaller leaves 3.13 open" $open ((OldVersions | ForEach-Object Id | Sort-Object) -join " ")
  Check "the preview is gone" "False False" "$(Test-Path $folder) $(Test-Path $programs)"
  CloseOld
  AsBefore "at the end, but for what 3.13 has written itself" $before "$ownData|$ofOld"
} catch { Check "the script reached its end" $true "$($_.Exception.Message) $($_.InvocationInfo.PositionMessage)" }
Get-Process OnionHopV3 -ErrorAction SilentlyContinue | Stop-Process -Force
EndClock
exit 0
