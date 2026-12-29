# What the tests of the setup on real machines have in common, for the other scripts beside this one:
#   . "$PSScriptRoot/setup-common.ps1"
# Whoever takes it has made sure before that this machine is thrown away afterwards. What came out is in
# artifacts/setup-result.txt, the pictures of all windows and the logs of the setups lie beside it.
Set-Location (Join-Path $PSScriptRoot "..")
$ProgressPreference = "SilentlyContinue"
$ErrorActionPreference = "Continue" # GitHub sets another one, and then the first small error would end everything.
$shots = "$PWD/artifacts/setup-pictures"
$logs = "$PWD/artifacts/setup-logs"
$result = "$PWD/artifacts/setup-result.txt"
$lab = "C:/lab"
$setups = "$PWD/artifacts/setup"
$programFiles = $env:ProgramFiles.Replace("\", "/")
$programs = "$programFiles/OnionHop"
$oldFolder = "$($env:LOCALAPPDATA.Replace("\", "/"))/Programs/OnionHop V3"
$old = "$oldFolder/OnionHopV3.exe"
New-Item -ItemType Directory -Force $shots, $logs, "$lab/tor", "$lab/direct", "$lab/contact" | Out-Null
Set-Content $result ""
. "$PSScriptRoot/app-window.ps1"

# ---- the machine -------------------------------------------------------------------------------------------------------
$machine = "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", "$PSScriptRoot/tunnel-machine.ps1"
$inTor, $direct = "$lab/tor/TorCurl.exe", "$lab/direct/DirectCurl.exe"
foreach ($copy in $inTor, $direct, "$lab/contact/Contact.exe") { Copy-Item "$env:SystemRoot/System32/curl.exe" $copy }
$ofTheMachine = "Runner.Worker.exe", "Runner.Listener.exe", "hosted-compute-agent.exe", "provjobd.exe", "WindowsAzureGuestAgent.exe", "WaAppAgent.exe", "Contact.exe"
$rules = @("direct path:$($direct.Replace("/", "\"))") + @($ofTheMachine | ForEach-Object { "direct name:$_" })
$ofTheRunner = "CI runner (test only)"

function StartClock($minutes) {
  netsh.exe advfirewall export "C:\lab\firewall.wfw" | Out-Null
  $script:clock = Start-Process powershell.exe ($machine + "clock", $minutes, "$lab/clock.txt") -WindowStyle Hidden -PassThru
}
function EndClock {
  Check "the clock did not have to put anything back" $false (Test-Path "$lab/clock.txt")
  $script:clock | Stop-Process -Force -ErrorAction SilentlyContinue
  powershell.exe @machine "put back" | Out-Null
  if ($script:failed) { Say "RED" } else { Say "GREEN" }
}
# Tor-only mode switches off every exception of others, and the service of this machine has one of them. Added afterwards, so
# the mode does not know it.
function AddContact {
  $names = $ofTheMachine -replace "\.exe$" -join "|"
  $paths = @(Get-Process | Where-Object { $_.Path -and $_.ProcessName -match "^($names)$" } | ForEach-Object Path | Sort-Object -Unique) + "C:\lab\contact\Contact.exe"
  foreach ($path in $paths) { New-NetFirewallRule -Group $ofTheRunner -DisplayName "CI runner: $(Split-Path $path -Leaf)" -Direction Outbound -Action Allow -Program $path | Out-Null }
}
# While the mode is on this machine needs them.
function RemoveContact { if ((Outbound) -notmatch "Block") { Get-NetFirewallRule -Group $ofTheRunner -ErrorAction SilentlyContinue | Remove-NetFirewallRule } }

# ---- what has to be as before ------------------------------------------------------------------------------------------
# All that tunnel-machine.ps1 looks at, and everything else that a setup can leave: files, tasks, services, the list of
# programs, what starts with Windows. Of a file only the checksum is shown.
$places = @("$env:LOCALAPPDATA/Programs", "$env:APPDATA/OnionHop", "$env:APPDATA/OnionHop-preview", "$env:LOCALAPPDATA/OnionHop",
  "$env:LOCALAPPDATA/OnionHop-preview", "$env:LOCALAPPDATA/OnionHop V3", $programs, "$programFiles/OnionHop Preview", "$env:ProgramData/OnionHop",
  "$env:APPDATA/Microsoft/Windows/Start Menu", "$env:ProgramData/Microsoft/Windows/Start Menu", "$env:USERPROFILE/Desktop", "$env:PUBLIC/Desktop")
function State {
  powershell.exe @machine state
  foreach ($place in $places) {
    foreach ($item in @(Get-Item -Force $place -ErrorAction SilentlyContinue) + @(Get-ChildItem -Recurse -Force $place -ErrorAction SilentlyContinue)) {
      if ($item.FullName -like "*\Packages\Microsoft.WindowsTerminal_*") { continue } # The view of the terminal, which comes and goes.
      $name = $item.FullName.Replace($env:USERPROFILE, "~")
      # A file that a program holds has no checksum here, and that is a difference too.
      # Windows writes into the shortcuts of others when it likes.
      if ($item.PSIsContainer) { "folder $name" } elseif ($item.Extension -eq ".lnk" -and $item.Name -notlike "*OnionHop*") { "file $name" } else { "file $name $((Get-FileHash $item.FullName -ErrorAction SilentlyContinue).Hash)" }
    }
  }
  # Windows updates its virus scanner and starts its assistant for old programs whenever it likes. Then their services and the
  # version in their paths are others.
  $scanner = "\d+\.\d+\.\d+\.\d+-\d+"
  Get-ScheduledTask | ForEach-Object { "task $($_.TaskPath)$($_.TaskName): $($_.Actions.Execute) $($_.Actions.Arguments), $($_.Principal.RunLevel)$(if ($_.TaskName -like "OnionHop*") { ", $($_.State)" })" -replace $scanner }
  Get-ChildItem HKLM:\SYSTEM\CurrentControlSet\Services | Where-Object PSChildName -NotMatch "^(Wd|WinDefend|PcaSvc$)" | ForEach-Object { "service $($_.PSChildName): $($_.GetValue("ImagePath")), $($_.GetValue("Start"))" -replace $scanner }
  foreach ($key in "HKLM:\SOFTWARE\Microsoft", "HKLM:\SOFTWARE\WOW6432Node\Microsoft", "HKCU:\Software\Microsoft") {
    Get-ItemProperty "$key\Windows\CurrentVersion\Uninstall\*" -ErrorAction SilentlyContinue | ForEach-Object { "installed $($_.DisplayName) $($_.DisplayVersion) as $($_.PSChildName)" }
  }
  foreach ($key in "HKCU:\Software\Microsoft\Windows\CurrentVersion", "HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion") {
    foreach ($part in "Run", "RunOnce", "Explorer\StartupApproved\Run") {
      $values = Get-Item "$key\$part" -ErrorAction SilentlyContinue
      if ($values) { $values.Property | ForEach-Object { "starts with Windows, $part $_ $($values.GetValue($_))" } }
    }
  }
  foreach ($name in "PATH", "HTTP_PROXY", "HTTPS_PROXY", "ALL_PROXY") {
    foreach ($who in "User", "Machine") { "variable $name of $who $([Environment]::GetEnvironmentVariable($name, $who))" }
  }
}
function Difference($before, $butFor) {
  @(Compare-Object $before @(State) | Where-Object InputObject -NotMatch $butFor | ForEach-Object { "$(if ($_.SideIndicator -eq "=>") { "new" } else { "gone" }) $($_.InputObject)" })
}
# Whatever is different and not meant by the last word is told, at most twenty lines of it.
function AsBefore($when, $before, $butFor = "^$") {
  WaitUntil 30 { $script:difference = Difference $before $butFor; -not $script:difference }
  Check "${when}: everything is as before" "" (($script:difference | Select-Object -First 20) -join ", ")
}
function Listed($name) { @(State | Where-Object { $_ -match "^installed $name " }) -join ", " }
# Whoever is no administrator and could put another program there.
function Writers($folder) {
  $write = [int][Security.AccessControl.FileSystemRights]"WriteData, AppendData, WriteAttributes, WriteExtendedAttributes, Delete, DeleteSubdirectoriesAndFiles, ChangePermissions, TakeOwnership"
  $write = $write -bor 0x50000000 # Everything, or writing, in the way in which some folders say it.
  $trusted = "NT AUTHORITY\SYSTEM", "BUILTIN\Administrators", "NT SERVICE\TrustedInstaller", "CREATOR OWNER"
  foreach ($item in @(Get-Item $folder) + @(Get-ChildItem -Recurse -Force $folder)) {
    foreach ($rule in (Get-Acl $item.FullName).Access) {
      if ($rule.AccessControlType -eq "Allow" -and $rule.IdentityReference.Value -notin $trusted -and ([int]$rule.FileSystemRights -band $write)) { "$($rule.IdentityReference) in $($item.Name)" }
    }
  }
}

# ---- the setups --------------------------------------------------------------------------------------------------------
function EndOf($run, $what, $code, $seconds = 300) {
  if (-not $run.WaitForExit($seconds * 1000)) { Check "$what ends" $true $false; $run.Kill($true); return }
  Check "$what ends with $code" $code $run.ExitCode
}
function LogOf($what) { "/LOG=`"$logs/$($what -replace "\W+", "-").log`"" }
function Quietly($what, $file, [string[]]$options, $code = 0) {
  $run = Start-Process $file (@("/VERYSILENT", "/SUPPRESSMSGBOXES", "/NORESTART", (LogOf $what)) + $options | Where-Object { $_ }) -PassThru
  [void]$run.Handle
  EndOf $run $what $code
  WaitUntil 120 { -not (Get-Process _unins* -ErrorAction SilentlyContinue) } # An uninstaller goes on in a copy of itself.
  if ($run.ExitCode -ne $code) { Select-String "Somebody holds|Not removed|failed:" "$logs/$($what -replace "\W+", "-").log" | Select-Object -Last 3 | ForEach-Object { Say "      $($_.Line)" } }
}
function UninstallerOf($folder) { (Get-ChildItem "$folder/unins*.exe" -ErrorAction SilentlyContinue | Select-Object -Last 1).FullName }

# Reads every window of a setup or an uninstaller as a screen reader does it, takes a picture of each and presses the first of
# these buttons that it has. What the windows said is in $said then.
function Walk($what, $file, [string[]]$options, $picture, $buttons = "^(Next|Install|Finish|Weiter|Installieren|Fertigstellen|Yes|OK)", $code = 0) {
  $script:said, $last, $number = @(), "", 0
  $run = Start-Process $file (@("/NORESTART", (LogOf $what)) + $options | Where-Object { $_ }) -PassThru
  [void]$run.Handle
  $clock = [Diagnostics.Stopwatch]::StartNew()
  while ($clock.Elapsed.TotalSeconds -lt 300 -and (-not $run.HasExited -or (Get-Process _unins* -ErrorAction SilentlyContinue))) {
    Start-Sleep -Milliseconds 300
    foreach ($window in [Windows.Automation.AutomationElement]::RootElement.FindAll("Children", [Windows.Automation.Condition]::TrueCondition)) {
      try {
        if ($window.Current.ClassName -notin "TWizardForm", "TUninstallProgressForm", "#32770") { continue }
        $parts = @($window.FindAll("Descendants", [Windows.Automation.Condition]::TrueCondition) | Where-Object { -not $_.Current.IsOffscreen })
        $words = @($parts | ForEach-Object { $_.Current.Name } | Where-Object { $_ } | Select-Object -Unique)
        $button = $parts | Where-Object { $_.Current.Name -match $buttons -and $_.Current.IsEnabled -and $_.Current.ControlType -eq [Windows.Automation.ControlType]::Button } | Select-Object -First 1
        if (-not $button) { continue }
        if ("$words" -ne $last) {
          $last = "$words"
          $script:said += $words
          Start-Sleep -Milliseconds 700
          PictureOf $window "$picture-$((++$number))"
          Say "      [$($window.Current.Name)] $($words -join " | ")"
        }
        $button.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
      } catch { } # The window went just then.
    }
  }
  EndOf $run $what $code 5
}
# Only this window, because an OnionHop 3 behind it shows the address of the machine.
function PictureOf($window, $name) {
  $area = $window.Current.BoundingRectangle
  $picture = [Drawing.Bitmap]::new([int]$area.Width, [int]$area.Height)
  [Drawing.Graphics]::FromImage($picture).CopyFromScreen([int]$area.X, [int]$area.Y, 0, 0, $picture.Size)
  $picture.Save("$shots/windows-$name.png")
}
function SaidThat($pattern) { @($script:said | Where-Object { $_ -match $pattern }).Count -gt 0 }

# ---- OnionHop 3 --------------------------------------------------------------------------------------------------------
$oldSetup = "$env:RUNNER_TEMP/OnionHop-Setup-v3.exe"
$oldCli = "$env:RUNNER_TEMP/cli-3.13"
function InstallOld {
  if (-not (Test-Path $oldSetup)) {
    $site = "https://github.com/center2055/OnionHop/releases/download/v3.13"
    Invoke-WebRequest "$site/OnionHop-Setup-v3.exe" -OutFile $oldSetup
    Check "the setup of 3.13 is the released one" "C3D2B448A12E9884694C219DD11C9CB2209A9600C9D2B9FC4AE8A057D6104FBC Valid" "$((Get-FileHash $oldSetup).Hash) $((Get-AuthenticodeSignature $oldSetup).Status)"
    Invoke-WebRequest "$site/OnionHopCLI-Portable-3.13-win-x64.zip" -OutFile "$oldCli.zip"
    Check "its command line too" "4D610CE5C609D38663700E7C0B0250AEB96EDFC338A2FE9A3DEF5710FE628632" (Get-FileHash "$oldCli.zip").Hash
    Expand-Archive "$oldCli.zip" $oldCli
    $script:oldCli = (Get-ChildItem -Recurse $oldCli -Filter OnionHopV3.Cli.exe | Select-Object -First 1).FullName
  }
  Quietly "the setup of 3.13" $oldSetup "/TASKS=desktopicon"
}
function OldVersions { @(Get-Process OnionHopV3 -ErrorAction SilentlyContinue | Where-Object { $_.Path -and $_.Path.Replace("\", "/") -eq $old }) }
function OpenOld {
  Start-Process $old
  WaitUntil 90 { Visible }
  Check "OnionHop 3 opens" $true (Visible)
  Start-Sleep 12
}
function CloseOld {
  Start-Process $old "--shutdown-existing" -Wait
  WaitUntil 40 { (Window) -eq [IntPtr]::Zero }
}
function ChooseOld($new) {
  $file = "$env:APPDATA/OnionHop/settings.json"
  $values = if (Test-Path $file) { Get-Content -Raw $file | ConvertFrom-Json -AsHashtable } else { @{} }
  foreach ($name in $new.Keys) { $values[$name] = $new[$name] }
  New-Item -ItemType Directory -Force (Split-Path $file) | Out-Null
  $values | ConvertTo-Json -Depth 20 | Set-Content $file
}
# Two public bridges in its list, saved and not switched on. No line of them is ever printed.
function SaveOldBridges {
  $lines = @(Get-Content data/bridges/obfs4.txt | Where-Object { $_ -match "^obfs4 " } | Select-Object -First 2)
  $lines | ForEach-Object { [ordered]@{ Id = [Guid]::NewGuid().ToString("N"); Line = $_; Kind = "bridge"; Transport = "obfs4"; Label = "from the test"; Source = "manual"; AddedUtc = "2026-01-01T00:00:00Z" } } |
    ConvertTo-Json | Set-Content "$env:APPDATA/OnionHop/saved-bridges.json"
}
# As 3.13 makes it, with the names and values of its script. It runs from now on, as after every logon.
function AddLogonTask {
  $me = [Security.Principal.WindowsIdentity]::GetCurrent()
  $number = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes($me.User.Value))).Substring(0, 12).ToLowerInvariant()
  $task = @{
    TaskName = "OnionHop Persistent Admin Helper $number"
    Action = New-ScheduledTaskAction -Execute $old.Replace("/", "\") -Argument "--helper-daemon" -WorkingDirectory $oldFolder.Replace("/", "\")
    Trigger = New-ScheduledTaskTrigger -AtLogOn -User $me.Name
    Principal = New-ScheduledTaskPrincipal -UserId $me.Name -LogonType Interactive -RunLevel Highest
    Settings = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -StartWhenAvailable -ExecutionTimeLimit ([TimeSpan]::Zero) -MultipleInstances IgnoreNew -Hidden
  }
  Register-ScheduledTask @task -Force | Out-Null
  Start-ScheduledTask $task.TaskName
  WaitUntil 15 { OldVersions }
  Check "the helper of 3.13 runs, as after every logon" 1 (OldVersions).Count
}

# The form of V4 that has the same place, id and settings folder, as OnionHop 4 will have them.
function UseReal {
  $script:folder, $script:app, $script:saved = $oldFolder, $old, "$env:APPDATA/OnionHop"
  $script:setup = (Get-Item "$setups/real/*.exe").FullName
  $script:version, $script:id = "4.0.0", "{A7E27E1E-1598-41B3-B1C2-8A7F2F4F0D33}_is1"
}
function VersionOf { "$(Listed "OnionHop V3")" -replace "^installed OnionHop V3 " }

# ---- the window of V4 --------------------------------------------------------------------------------------------------
$on = "Your (whole )?computer (uses|goes through) Tor(, except for some apps)?"
$off = "Your traffic is not going through Tor"
function IsTor($program) {
  foreach ($try in 1..5) {
    $text = & $program --silent --noproxy "*" --max-time 30 https://check.torproject.org/api/ip
    if ("$text" -match '"IsTor":(true|false)') { return $Matches[1] }
    Start-Sleep 1
  }
  "no page"
}
function Online($when) {
  Clear-DnsClientCache
  $name = [bool](Resolve-DnsName www.debian.org -Type A -DnsOnly -ErrorAction SilentlyContinue)
  Check "${when}: names are found, and a program gets a page without Tor" "True false" "$name $(IsTor $inTor)"
}
function OfTheTunnel { @(Get-Process OnionHopHelper, sing-box -ErrorAction SilentlyContinue).Count }
# What the setup has started itself.
function TakeRunning {
  $script:process = Get-Process OnionHopV3 -ErrorAction SilentlyContinue | Where-Object { $_.Path -and $_.Path.Replace("\", "/") -eq $app } | Select-Object -First 1
  if ($script:process) { [void]$script:process.Handle }
}
function OpenNew {
  Open
  WaitUntil 60 { Visible }
  Check "the window opens" $true (Visible)
  Start-Sleep 3
}
function ChooseMode($name) {
  # The list opens at the mode of now, and from its first line a step up leads to the last.
  foreach ($step in 1..2) {
    if (SaysThat "Mode: $name") { break }
    Button "$(Says | Where-Object { $_ -match "^Mode: " } | Select-Object -First 1)"
    Start-Sleep 1
    Press $(if ($name -eq "Whole computer") { "{UP}{ENTER}" } else { "{DOWN}{ENTER}" })
    WaitUntil 5 { SaysThat "Mode: $name" }
  }
  Check "the mode '$name' is chosen" $true (SaysThat "Mode: $name")
}
function HasBlock { [bool](@(powershell.exe @machine state) -match "^block of \d+ filters$") }
function ConnectComputer($when, $picture) {
  ChooseMode "Whole computer"
  Press "^{ENTER}"
  WaitUntil 240 { SaysThat $on }
  Check "${when}: the page says that the computer uses Tor" $true (SaysThat $on)
  Check "${when}: a program that knows no proxy is in Tor, and the block stands" "true True" "$(IsTor $inTor) $(HasBlock)"
  $script:runsFrom = (@(Get-Process OnionHopHelper, sing-box -ErrorAction SilentlyContinue | ForEach-Object { (Split-Path $_.Path).Replace("\", "/") } | Sort-Object -Unique)) -join ", "
  Picture $picture
}
function ConnectBrowser($when, $picture) {
  ChooseMode "Only your browser"
  Press "^{ENTER}"
  WaitUntil 240 { (Proxy) -eq 1 -and (SaysThat "Only your browser goes through Tor") }
  Check "${when}: the browser is connected" "1 True" "$(Proxy) $(SaysThat "Only your browser goes through Tor")"
  Check "${when}: a page through Tor says so" $true ("$(ThroughTor https://check.torproject.org/api/ip)" -match '"IsTor":true')
  Picture $picture
}
function SwitchTorOnlyOn($picture) {
  Press "^2"
  Start-Sleep 1
  Turn "Tor-only mode" "On"
  WaitUntil 180 { (HelpOf "Tor-only mode") -match "^Only Tor may use the internet" }
  AddContact
  Picture $picture
  Press "^1"
  Start-Sleep 1
}
function Outbound { (Get-NetFirewallProfile -PolicyStore ActiveStore | ForEach-Object DefaultOutboundAction | Sort-Object -Unique) -join " " }
