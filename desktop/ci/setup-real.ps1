# The setup that takes the place of an OnionHop 3, on a real Windows with the released 3.13: pwsh ci/setup-real.ps1 <minutes>
# Updated while 3.13 is connected with the tunnel, has its kill switch and its Tor-only mode on and starts its helper at every
# logon. Then 3.13 is installed again over V4.
# It runs only on machines of GitHub that are thrown away afterwards. Never fails, because every failed run sends a mail.
param([int]$Minutes = 45)
if (-not $env:CI -or $env:GITHUB_ACTIONS -ne "true" -or $env:ONIONHOP_DISPOSABLE_MACHINE -ne "1") { "This is not a machine that is thrown away. Nothing was done."; exit 0 }
. "$PSScriptRoot/setup-common.ps1"

UseReal
$bridges = "$env:APPDATA/OnionHop/saved-bridges.json"

# Only the firewall. Everything else here belongs to one of the two that are installed.
$rulesOnly = "^(?!firewall |file of the Tor-only mode)"

try {
  StartClock $Minutes
  $before = @(State)
  Say "== 3.13 is connected with the tunnel, and its Tor-only mode is on"
  InstallOld
  OpenOld
  CloseOld
  SaveOldBridges
  ChooseOld @{
    SelectedConnectionMode = "TUN/VPN Mode (Admin)"; UseHybridRouting = $true; HybridRouteAllWebTraffic = $true; AutoConnect = $true; KillSwitchEnabled = $true
    HybridBypassApps = ($ofTheMachine -join "`n")
  }
  AddLogonTask
  OpenOld
  WaitUntil 300 { (IsTor $inTor) -eq "true" }
  Check "3.13 has the whole computer in Tor" "true" (IsTor $inTor)
  & $oldCli tor-only on | Out-Null
  AddContact
  Check "its Tor-only mode is on, and its tunnel still runs" "Block 1" "$(Outbound) $(@(Get-Process sing-box -ErrorAction SilentlyContinue).Count)"
  $record = (Get-FileHash "$env:ProgramData/OnionHop/tor-only-mode.json").Hash
  $savedBridges = (Get-FileHash $bridges).Hash

  Say "== V4 takes its place"
  Quietly "the setup of V4 over a connected 3.13" $setup
  Check "3.13 has not taken its end for a crash and left its block" 0 @(Get-NetFirewallRule -DisplayName "OnionHop KillSwitch Emergency Block" -ErrorAction SilentlyContinue).Count
  Get-NetFirewallRule -DisplayName "OnionHop KillSwitch Emergency Block" -ErrorAction SilentlyContinue | Remove-NetFirewallRule
  Check "3.13 has ended with its tunnel, its helper and its Tor" "0 0 0" "$(@(Get-Process OnionHopV3 -ErrorAction SilentlyContinue).Count) $(OfTheTunnel) $(Tors)"
  Check "the task that started its helper is gone" 0 @(Get-ScheduledTask "OnionHop*" -ErrorAction SilentlyContinue).Count
  Check "none of its files is left" "" (@(Get-ChildItem -Recurse $folder -Filter "OnionHopV3.Core.dll") + @(Get-ChildItem $folder -Directory -Filter "vpn") -join ", ")
  Check "it stands once in the list of programs" "$version as $id" (VersionOf)
  if ((VersionOf) -notmatch "^$version ") { throw "V4 is not installed." }
  Check "its shortcuts are there once" "True True" "$(Test-Path "$env:USERPROFILE/Desktop/OnionHop V3.lnk") $(@(Get-ChildItem -Recurse "$env:ProgramData/Microsoft/Windows/Start Menu", "$env:APPDATA/Microsoft/Windows/Start Menu" -Filter "OnionHop V3.lnk").Count -eq 1)"
  Check "the bridges of 3.13 are untouched" $savedBridges (Get-FileHash $bridges).Hash
  Check "the Tor-only mode is still on, as the user left it" "Block $record" "$(Outbound) $((Get-FileHash "$env:ProgramData/OnionHop/tor-only-mode.json").Hash)"
  Check "what runs as administrator lies where nobody else can write" "" ((Writers $programs | Sort-Object -Unique) -join ", ")

  # Before the first start, because this machine would be cut off without them. The import adds what 3.13 has.
  Choose @{ "apps.rules" = $rules }
  ChooseOld @{ AutoConnect = $false }
  OpenNew
  Picture "r2-first-start"
  Say "      its first page says: $((Says | Select-Object -Unique -First 30) -join " / ")"
  Check "the bridges of 3.13 are in the list" $true (SaysThat ".*2 bridges are now in your list\.")
  if (SaysThat "Continue") { Button "Continue"; Start-Sleep 1 }
  Check "the mode of 3.13 is taken over" $true (SaysThat "Mode: Some apps")
  ConnectComputer "after the update" "r3-connected"
  Check "helper and tunnel run from the folder of the setup" "$programs/core/$version" $script:runsFrom
  Press "^{ENTER}"
  WaitUntil 40 { -not (Tors) }

  Say "== 3.13 comes back, and undoes the Tor-only mode of V4"
  Press "^2"
  Start-Sleep 1
  Turn "Tor-only mode" "Off"
  WaitUntil 180 { -not (Test-Path "$env:ProgramData/OnionHop/tor-only-mode.json") }
  RemoveContact
  AsBefore "V4 has switched off the mode of 3.13, and nothing else of 3.13 is in the firewall" $before $rulesOnly
  Press "^1"
  SwitchTorOnlyOn "r4-tor-only-of-v4"
  ShutDown "before 3.13 comes back"
  Quietly "the setup of 3.13 over V4" $oldSetup
  Check "3.13 stands once in the list of programs" "version 3.13 3.13 as $id" (VersionOf)
  & $oldCli tor-only off | Out-Null
  RemoveContact
  AsBefore "3.13 has switched off the mode of V4" $before $rulesOnly
  ChooseOld @{ SelectedConnectionMode = "Proxy Mode (Recommended)"; SmartConnectEnabled = $false; UseTorBridges = $true; SelectedBridgeType = "obfs4"; AutoConnect = $true }
  Start-Process $old
  WaitUntil 300 { (Proxy) -eq 1 -and "$(ThroughTor https://check.torproject.org/api/ip)" -match '"IsTor":true' }
  Check "3.13 connects with obfs4" "1 1" "$(Proxy) $(@(Get-Process lyrebird -ErrorAction SilentlyContinue).Count)"
  CloseOld
} catch { Check "the script reached its end" $true "$($_.Exception.Message) $($_.InvocationInfo.PositionMessage)" }
Get-Process OnionHopV3 -ErrorAction SilentlyContinue | Stop-Process -Force
EndClock
exit 0
