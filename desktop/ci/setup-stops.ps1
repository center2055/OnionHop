# What the setup does that takes the place of an OnionHop 3 if it must not go on, on a real Windows with the released 3.13:
#   pwsh ci/setup-stops.ps1 <minutes>
# An onion service in the files of 3.13 and another administrator stop it, and nothing has changed. Then the user wants V4 all
# the same. It finds what a crashed 3.13 has left, and is removed while it is connected.
# It runs only on machines of GitHub that are thrown away afterwards. Never fails, because every failed run sends a mail.
param([int]$Minutes = 45)
if (-not $env:CI -or $env:GITHUB_ACTIONS -ne "true" -or $env:ONIONHOP_DISPOSABLE_MACHINE -ne "1") { "This is not a machine that is thrown away. Nothing was done."; exit 0 }
. "$PSScriptRoot/setup-common.ps1"

UseReal
$services = "$env:APPDATA/OnionHop/onion-services.json"

# Settings, bridges, the files of Tor and the driver of the tunnel stay after an uninstaller, of 3.13 and of V4.
$userData = "^(file|folder) ~\\AppData\\(Roaming\\OnionHop|Local\\OnionHop( V3)?)(\\|\s|$)|^folder ~\\AppData\\Local\\Programs$|^folder C:\\ProgramData\\OnionHop$|^service wintun: "

try {
  StartClock $Minutes
  $before = @(State)
  InstallOld
  OpenOld
  CloseOld
  SaveOldBridges

  Say "== An onion service in the files of 3.13 stops the setup"
  ChooseOld @{ SnowflakeProxyAutoStart = $true; SelectedBridgeType = "dnstt" }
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
  # As after a question for the password: with a folder of its own for its files. Nobody could answer another question here.
  New-Item -ItemType Directory -Force "$lab/temp" | Out-Null
  $own, $env:TEMP, $env:TMP = $env:TEMP, "C:\lab\temp", "C:\lab\temp"
  $policies = "HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System"
  $asks = (Get-ItemProperty $policies).ConsentPromptBehaviorAdmin
  Say "      Windows asks for rights: $((Get-ItemProperty $policies).EnableLUA), and administrators in the way $asks"
  Set-ItemProperty $policies ConsentPromptBehaviorAdmin 0
  $foreign = $null
  try { $foreign = Start-Process $copy "/VERYSILENT", "/SUPPRESSMSGBOXES", "/NORESTART", "/LOG=$env:PUBLIC\other.log" -WorkingDirectory $env:PUBLIC -Credential ([PSCredential]::new("janedoe", (ConvertTo-SecureString $word -AsPlainText -Force))) -PassThru } catch { Say "      $($_.Exception.Message)" }
  Check "Windows starts it for that one" $true ([bool]$foreign)
  if ($foreign) { [void]$foreign.Handle; EndOf $foreign "the setup of the other administrator" 1 }
  $env:TEMP = $env:TMP = $own
  Set-ItemProperty $policies ConsentPromptBehaviorAdmin $asks
  Copy-Item "$env:PUBLIC/other.log" "$logs/other-administrator.log" -ErrorAction SilentlyContinue
  Check "it says for whom it was started" $true ("$(Get-Content -Raw "$env:PUBLIC/other.log" -ErrorAction SilentlyContinue)" -match "Windows runs this setup as janedoe\.")
  Check "nothing was installed for that one" $false (Test-Path "C:/Users/janedoe/AppData/Local/Programs/OnionHop V3")
  Remove-Item $copy, "$env:PUBLIC/other.log" -ErrorAction SilentlyContinue
  AsBefore "after the other administrator" $withService

  Say "== The user wants V4 all the same"
  # Before the first start, because this machine would be cut off without them. The import adds what 3.13 has.
  Choose @{ "apps.rules" = $rules }
  Walk "the setup, answered with Yes" $setup "/LANG=de" "r7-german" "^(Yes|Weiter|Installieren|Fertigstellen|OK)"
  WaitUntil 60 { Visible }
  TakeRunning
  Check "V4 is there and open" "$version as $id True" "$(VersionOf) $(Visible)"
  if ((VersionOf) -notmatch "^$version ") { throw "V4 is not installed." }
  Start-Sleep 3
  if (SaysThat "Continue") { Button "Continue"; Start-Sleep 1 }
  Check "the file with the onion service is still there" $true (Select-String -Quiet "Camera" $services)
  ShutDown "after the setup in German"
  Choose @{ "protection.block" = $true }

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
  Quietly "remove, while connected" (UninstallerOf $folder)
  RemoveContact
  AsBefore "removed, while connected" $before $userData
  Online "removed, while connected"
} catch { Check "the script reached its end" $true "$($_.Exception.Message) $($_.InvocationInfo.PositionMessage)" }
Get-Process OnionHopV3 -ErrorAction SilentlyContinue | Stop-Process -Force
EndClock
exit 0
