# Reads and presses the window on a real desktop of Windows, for app-windows.ps1, app-pages.ps1 and app-lab.ps1:
#   . "$PSScriptRoot/app-window.ps1"
# Whoever takes it has set $shots, $result, $folder and $app before.
$script:failed = $false

# These results are public. Only the addresses of the test itself may stand in them.
function Say($text) {
  $text = $text -replace '(?<![\d.])(?!127\.)(\d{1,3}\.){3}\d{1,3}', '[ip]' -replace '(?<![0-9A-Za-z:])(?!::/0)([0-9a-fA-F]{0,4}:){2,}[0-9a-fA-F:.]*(%\w+)?', '[ip]'
  $text
  Add-Content $result $text
}
function Check($what, $expected, $got) {
  if ("$expected" -eq "$got") { Say "ok    $what" } else { Say "WRONG ${what}: expected '$expected', got '$got'"; $script:failed = $true }
}
function WaitUntil($seconds, [scriptblock] $done) {
  $clock = [Diagnostics.Stopwatch]::StartNew()
  while ($clock.Elapsed.TotalSeconds -lt $seconds) { if (& $done) { return }; Start-Sleep -Milliseconds 200 }
}

# The program as ci/window-archive.sh packs it: without a setup the helper and the program of the tunnel lie beside it.
function Build {
  dotnet publish src/OnionHop.App -c Release -r win-x64 --self-contained -v quiet --nologo -o $folder
  if ($LASTEXITCODE -eq 0) { dotnet publish src/OnionHop.Helper -c Release -r win-x64 -v quiet --nologo -o "$env:RUNNER_TEMP/helper" }
  if ($LASTEXITCODE -eq 0) { dotnet run --project tools/OnionHop.Fetch -c Release -- fetch win-x64 "$env:RUNNER_TEMP/package" }
  if ($LASTEXITCODE -ne 0) { Say "RED: the build failed."; exit 0 }
  Copy-Item -Recurse "$env:RUNNER_TEMP/package/tor", "$env:RUNNER_TEMP/package/vpn", "$env:RUNNER_TEMP/package/licences", "$env:RUNNER_TEMP/helper/OnionHopHelper.exe" $folder
}

$saved = "$env:APPDATA/OnionHop-preview"

Add-Type -AssemblyName System.Drawing, System.Windows.Forms, UIAutomationClient, UIAutomationTypes
Add-Type @"
using System;
using System.Runtime.InteropServices;
public static class Desktop
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindowW(string kind, string title);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr window, int how);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")] public static extern bool PostMessageW(IntPtr window, uint message, IntPtr a, IntPtr b);
    [DllImport("user32.dll")] public static extern IntPtr SendMessageTimeoutW(IntPtr window, uint message, IntPtr a, IntPtr b, uint flags, uint wait, out IntPtr answer);
    [DllImport("user32.dll")] public static extern IntPtr SendMessageW(IntPtr window, uint message, IntPtr a, IntPtr b);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr window, out Edges edges);
    [DllImport("user32.dll")] static extern bool EnumWindows(Each each, IntPtr extra);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
    delegate bool Each(IntPtr window, IntPtr extra);
    public struct Edges { public int Left, Top, Right, Bottom; }

    // As Windows does it: every window of the program is asked, also the hidden ones, and then told.
    public static string EndSession(int process)
    {
        var windows = new System.Collections.Generic.List<IntPtr>();
        EnumWindows((window, _) => { uint owner; GetWindowThreadProcessId(window, out owner); if (owner == process) windows.Add(window); return true; }, IntPtr.Zero);
        IntPtr answer;
        var refused = 0;
        foreach (var window in windows) if (SendMessageTimeoutW(window, 0x11, IntPtr.Zero, IntPtr.Zero, 0, 20000, out answer) != IntPtr.Zero && answer == IntPtr.Zero) refused++;
        foreach (var window in windows) SendMessageTimeoutW(window, 0x16, new IntPtr(1), IntPtr.Zero, 0, 20000, out answer);
        return refused + " refused";
    }

    // What Windows thinks is at this place of the window: 1 the page, 2 the title bar.
    public static long PartAt(IntPtr window, int fromLeft, int fromTop)
    {
        Edges edges;
        GetWindowRect(window, out edges);
        return SendMessageW(window, 0x84, IntPtr.Zero, new IntPtr(((edges.Top + fromTop) << 16) | (edges.Left + fromLeft))).ToInt64();
    }
}
"@

function Window { [Desktop]::FindWindowW([NullString]::Value, "OnionHop") }
function Visible { $w = Window; $w -ne [IntPtr]::Zero -and [Desktop]::IsWindowVisible($w) -and -not [Desktop]::IsIconic($w) }
function Front { [Desktop]::GetForegroundWindow() -eq (Window) }
function Tors { @(Get-Process tor -ErrorAction SilentlyContinue).Count }
function Proxy { (Get-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Internet Settings').ProxyEnable }
function Press($keys) { [void][Desktop]::SetForegroundWindow((Window)); Start-Sleep -Milliseconds 300; [Windows.Forms.SendKeys]::SendWait($keys) }
function Picture($name) {
  try {
    $area = [Windows.Forms.SystemInformation]::VirtualScreen
    $picture = [Drawing.Bitmap]::new($area.Width, $area.Height)
    [Drawing.Graphics]::FromImage($picture).CopyFromScreen($area.Location, [Drawing.Point]::Empty, $area.Size)
    $picture.Save("$shots/windows-$name.png")
  } catch { Say "      no picture: $($_.Exception.Message)" }
}

# What the page says is read as a screen reader does it.
function Parts { # The search ends with nothing if a part goes just then.
  foreach ($try in 1..5) {
    try { return @([Windows.Automation.AutomationElement]::FromHandle((Window)).FindAll("Descendants", [Windows.Automation.Condition]::TrueCondition)) } catch { Start-Sleep -Milliseconds 200 }
  }
}
function Says { @(Parts | ForEach-Object { try { $_.Current.Name } catch { } } | Where-Object { $_ }) }
function SaysThat($pattern) { @(Says | Where-Object { $_ -match "^($pattern)$" }).Count -gt 0 }
function Button($name) {
  # The last one, because a sheet lies over the page. Some only take a press once the page is ready for it.
  WaitUntil 10 {
    $script:button = Parts | Where-Object { try { $_.Current.Name -eq $name -and $_.Current.ControlType -eq [Windows.Automation.ControlType]::Button } catch { $false } } | Select-Object -Last 1
    try { $script:button.Current.IsEnabled } catch { $false }
  }
  try { $button.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke(); $pressed = $true } catch { $pressed = $false }
  Check "the button '$name' can be pressed" $true $pressed
}
# A button is pressed, a line of a list is chosen, and a field gets the keyboard, also one with a list to choose from.
function Use($name) {
  $isUsed = $false
  $named = @(Parts | Where-Object { try { $_.Current.Name -eq $name } catch { $false } })
  [array]::Reverse($named) # The last one first, because a sheet lies over the page.
  foreach ($part in $named) {
    foreach ($way in { $part.GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select() }, { $part.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke() },
      { if ($part.Current.ControlType -notin [Windows.Automation.ControlType]::Edit, [Windows.Automation.ControlType]::ComboBox) { throw }; $part.SetFocus() }) {
      try { if (-not $isUsed) { & $way; $isUsed = $true } } catch { }
    }
  }
  Check "'$name' can be used" $true $isUsed
  Start-Sleep -Milliseconds 500
}
function HelpOf($name) { "$(Parts | ForEach-Object { try { if ($_.Current.Name -eq $name) { $_.Current.HelpText } } catch { } } | Where-Object { $_ } | Select-Object -First 1)" } # What stands below a switch.
function Relay($label) { "$(Says | Where-Object { $_.StartsWith("${label}: ") } | Select-Object -First 1)" -replace "^${label}: " } # The label is the word in front of it in its box.
function Route { "$(Relay 'First relay') | $(Relay 'Middle') | $(Relay 'Exit')" }
function Address { "$(Says | Where-Object { $_ -match '^((\d{1,3}\.){3}\d{1,3}|[0-9a-f]*:[0-9a-f:]+)$' } | Select-Object -First 1)" }
function Country($address) { if ($address) { python ci/country-of.py "$folder/tor" $address } else { "no address" } }
function ThroughTor { curl.exe -s --max-time 60 --retry 3 --retry-all-errors --socks5-hostname 127.0.0.1:9050 @args }
function Downloaded {
  $all = @(Says)
  $place = [array]::IndexOf($all, "Downloaded")
  if ($place -ge 0 -and $all[$place + 1] -match '([\d.]+)\W*(kB|MB|GB)') { [double]$Matches[1] * @{ kB = 1e3; MB = 1e6; GB = 1e9 }[$Matches[2]] } else { 0 }
}
function Programs { @(Get-Process | Where-Object { $_.Path -and $_.Path.Replace("\", "/").StartsWith("$folder/".Replace("\", "/")) }).Count }
function Listening { @(Get-NetTCPConnection -State Listen -LocalAddress 127.0.0.1 -LocalPort 9050, 9080 -ErrorAction SilentlyContinue).Count }

function Open([string[]] $arguments) {
  $script:process = if ($arguments) { Start-Process $app $arguments -PassThru } else { Start-Process $app -PassThru }
  [void]$script:process.Handle
}
function Toggle($name) { # The part of a switch that says how it stands and turns it.
  foreach ($part in Parts) { try { if ($part.Current.Name -eq $name) { return $part.GetCurrentPattern([Windows.Automation.TogglePattern]::Pattern) } } catch { } }
}
function Stands($name) { "$((Toggle $name).Current.ToggleState)" } # On, Off, or nothing if there is no such switch.
function Turn($name, $to) {
  try { (Toggle $name).Toggle() } catch { }
  WaitUntil 5 { (Stands $name) -eq $to }
  Check "the switch '$name' can be turned" $to (Stands $name)
}
function Choose($new) { # What the user would choose on the page Settings.
  $choices = if (Test-Path "$saved/preferences.json") { Get-Content -Raw "$saved/preferences.json" | ConvertFrom-Json -AsHashtable } else { @{} }
  foreach ($name in $new.Keys) { $choices[$name] = $new[$name] }
  $choices | ConvertTo-Json -Depth 9 | Set-Content "$saved/preferences.json"
}
function ShutDown($what) {
  $end = Start-Process $app "--shutdown-existing" -PassThru
  [void]$end.Handle
  [void]$end.WaitForExit(40000)
  Check "--shutdown-existing ends with 0" 0 $end.ExitCode
  EndsWith 0 "--shutdown-existing $what"
}
function EndsWith($code, $what) {
  $clock = [Diagnostics.Stopwatch]::StartNew()
  if (-not $script:process.WaitForExit(30000)) { Check "$what ends the program" $true $false; $script:process.Kill() }
  Check "$what ends it with $code ($([int]$clock.Elapsed.TotalMilliseconds) ms)" $code $script:process.ExitCode
  Check "no Tor is left" 0 (Tors)
  Check "and no other program and no port of it" "0 0" "$(Programs) $(Listening)"
}
