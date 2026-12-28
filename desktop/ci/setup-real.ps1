# The setup that takes the place of an OnionHop 3, on a real Windows with the released 3.13: pwsh ci/setup-real.ps1 <minutes>
# Updated while 3.13 is connected with the tunnel, has its Tor-only mode on and starts its helper at every logon. Then 3.13 is
# installed again over V4. Then what stops the setup: an onion service in the files of 3.x, and another administrator. At the
# end what a crashed 3.13 has left is repaired, and V4 is removed while it is connected.
# It runs only on machines of GitHub that are thrown away afterwards. Never fails, because every failed run sends a mail.
param([int]$Minutes = 45)
if (-not $env:CI -or $env:GITHUB_ACTIONS -ne "true" -or $env:ONIONHOP_DISPOSABLE_MACHINE -ne "1") { "This is not a machine that is thrown away. Nothing was done."; exit 0 }
. "$PSScriptRoot/setup-common.ps1"

# Both have the same place and the same settings folder, as OnionHop 4 will have them.
$folder, $app = $oldFolder, $old
$saved = "$env:APPDATA/OnionHop"
$setup = (Get-Item "$setups/real/*.exe").FullName
$version = "4.0.0"
$id = "{A7E27E1E-1598-41B3-B1C2-8A7F2F4F0D33}_is1"
$bridges = "$env:APPDATA/OnionHop/saved-bridges.json"
$services = "$env:APPDATA/OnionHop/onion-services.json"

# Settings, bridges, the files of Tor and the driver of the tunnel stay after an uninstaller, of 3.13 and of V4.
$userData = "^(file|folder) ~\\AppData\\(Roaming\\OnionHop|Local\\OnionHop( V3)?)(\\|\s|$)|^folder ~\\AppData\\Local\\Programs$|^folder C:\\ProgramData\\OnionHop$|^service wintun: "
$rulesOnly = "^(?!firewall |file of the Tor-only mode)"

function VersionOf { "$(Listed "OnionHop V3")" -replace "^installed OnionHop V3 " }
function RemoveNow($when) {
  Quietly "remove, $when" (UninstallerOf $folder)
  RemoveContact
  AsBefore "removed, $when" $before $userData
  Online "removed, $when"
}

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
  Check "3.13 has ended with its tunnel, its helper and its Tor" "0 0 0" "$(@(Get-Process OnionHopV3 -ErrorAction SilentlyContinue).Count) $(OfTheTunnel) $(Tors)"
  Check "the task that started its helper is gone" 0 @(Get-ScheduledTask "OnionHop*" -ErrorAction SilentlyContinue).Count
  Check "none of its files is left" "" (@(Get-ChildItem -Recurse $folder -Filter "OnionHopV3.Core.dll") + @(Get-ChildItem $folder -Directory -Filter "vpn") -join ", ")
  Check "it stands once in the list of programs" "$version as $id" (VersionOf)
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
  WaitUntil 180 { (Outbound) -ne "Block" }
  RemoveContact
  AsBefore "V4 has switched off the mode of 3.13" $before $rulesOnly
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

  Say "== An onion service in the files of 3.13 stops the setup"
  ChooseOld @{ AutoConnect = $false; SnowflakeProxyAutoStart = $true; SelectedBridgeType = "dnstt" }
  ConvertTo-Json @([ordered]@{ Id = "1"; Label = "Camera"; OnionPort = 80; TargetHost = "127.0.0.1"; TargetPort = 80; PrivateKey = $null; Address = ""; Enabled = $true }) | Set-Content $services
  AddLogonTask
  Start-Sleep 3
  $withService = @(State)
  Quietly "the setup without anybody to answer" $setup @() 1
  AsBefore "it has stopped" $withService
  Walk "the setup, answered with No" $setup "/LANG=en" "r6-not-yet" "^No$" 1
  Check "it names the three" "True True True" "$(SaidThat "Onion services that you run") $(SaidThat "Helping others as a Snowflake proxy") $(SaidThat "dnstt bridges")"
  AsBefore "after No" $withService

  Say "== Another administrator is asked for the password"
  $word = [Guid]::NewGuid().ToString("N") + "aA1!"
  $other = New-LocalUser "janedoe" -Password (ConvertTo-SecureString $word -AsPlainText -Force)
  Add-LocalGroupMember Administrators $other
  $copy = "$env:PUBLIC/OnionHop-Setup.exe"
  Copy-Item $setup $copy
  $foreign = Start-Process $copy "/VERYSILENT", "/SUPPRESSMSGBOXES", "/NORESTART", "/LOG=$env:PUBLIC\other.log" -WorkingDirectory $env:PUBLIC -Credential ([PSCredential]::new("janedoe", (ConvertTo-SecureString $word -AsPlainText -Force))) -PassThru
  Check "Windows starts it for that one" $true ([bool]$foreign)
  if ($foreign) { [void]$foreign.Handle; EndOf $foreign "the setup of the other administrator" 1 }
  Copy-Item "$env:PUBLIC/other.log" "$logs/other-administrator.log" -ErrorAction SilentlyContinue
  Check "it says for whom it was started" $true (Select-String -Quiet "janedoe" "$env:PUBLIC/other.log")
  Check "nothing was installed for that one" $false (Test-Path "C:/Users/janedoe/AppData/Local/Programs/OnionHop V3")
  Remove-Item $copy, "$env:PUBLIC/other.log" -ErrorAction SilentlyContinue
  AsBefore "after the other administrator" $withService

  Say "== The user wants V4 all the same"
  Walk "the setup, answered with Yes" $setup "/LANG=de" "r7-german" "^(Yes|Weiter|Installieren|Fertigstellen|OK)"
  WaitUntil 60 { Visible }
  TakeRunning
  Check "V4 is there and open" "$version as $id True" "$(VersionOf) $(Visible)"
  Check "the file with the onion service is still there" $true (Select-String -Quiet "Camera" $services)
  ShutDown "after the setup in German"

  Say "== What a crashed 3.13 has left"
  # With the names of 3.13, but the rule only stops one program that does not exist, or this machine would be cut off.
  netsh.exe advfirewall firewall add rule "name=OnionHop KillSwitch Emergency Block" dir=out action=block "program=C:\planted.exe" | Out-Null
  Add-DnsClientNrptRule -Namespace ".planted.test" -NameServers "127.0.0.1" -Comment "OnionHopV3-OnionDnsProxy"
  foreach ($name in "OnionHop KillSwitch Cleanup", "OnionHop DNS Cleanup", "Another program") { Register-ScheduledTask $name -Action (New-ScheduledTaskAction -Execute cmd.exe) | Out-Null }
  netsh.exe advfirewall firewall add rule "name=Another program" dir=out action=block "program=C:\another.exe" | Out-Null
  Add-DnsClientNrptRule -Namespace ".another.test" -NameServers "127.0.0.1" -Comment "of another program"
  OpenNew
  Picture "r8-found"
  Check "Home names it" $true (SaysThat "OnionHop 3 ended in the middle of a connection and has left its block or its DNS rule\..*")
  Button "Repair"
  WaitUntil 60 { SaysThat $off }
  Check "afterwards Home has nothing to say about it" "True False" "$(SaysThat $off) $(SaysThat "Repair")"
  $left = @(Get-NetFirewallRule -DisplayName "OnionHop KillSwitch Emergency Block", "Another program" -ErrorAction SilentlyContinue | ForEach-Object DisplayName) +
    @(Get-DnsClientNrptRule | ForEach-Object Comment) + @(Get-ScheduledTask "OnionHop*", "Another program" -ErrorAction SilentlyContinue | ForEach-Object TaskName)
  Check "only what belongs to others is left" "Another program, of another program, Another program" ($left -join ", ")
  Get-NetFirewallRule -DisplayName "Another program" | Remove-NetFirewallRule
  Get-DnsClientNrptRule | Where-Object Comment -eq "of another program" | Remove-DnsClientNrptRule -Force
  Unregister-ScheduledTask "Another program" -Confirm:$false

  Say "== Removed while the whole computer is connected and Tor-only mode is on"
  SwitchTorOnlyOn "r9-tor-only"
  ConnectComputer "before it is removed" "r10-connected"
  RemoveNow "while connected"
} catch { Check "the script reached its end" $true "$($_.Exception.Message) $($_.InvocationInfo.PositionMessage)" }
Get-Process OnionHopV3 -ErrorAction SilentlyContinue | Stop-Process -Force
EndClock
exit 0
