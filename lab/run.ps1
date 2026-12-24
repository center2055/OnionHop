# Run 1: what does the machine have? A short look, with the block up for a few seconds only.
. "$PSScriptRoot\common.ps1"

Say "Windows $([Environment]::OSVersion.Version), user $([Security.Principal.WindowsIdentity]::GetCurrent().Name -replace '^.*\\', ''), session $((Get-Process -Id $PID).SessionId)"
$jobs = @()
$jobs += Start-Job { param($s, $l) dotnet publish "$s\block\Block.csproj" -c Release -o "$l\block" 2>&1 | Out-String } -ArgumentList $Source, $Lab
$jobs += Start-Job { param($s, $l) dotnet publish "$s\marker\Marker.csproj" -c Release -o "$l\marker" 2>&1 | Out-String } -ArgumentList $Source, $Lab
$jobs += Start-Job { param($s, $l) $env:GOOS = 'linux'; $env:CGO_ENABLED = '0'; Set-Location "$s\wslmarker"; go build -o "$l\wslmarker" . 2>&1 | Out-String; python rootfs.py "$l\wslmarker" "$l\rootfs.tar" 2>&1 | Out-String } -ArgumentList $Source, $Lab

Say 'adapters'
Get-NetAdapter -IncludeHidden | Where-Object Status -eq 'Up' | Format-Table Name, InterfaceDescription, ifIndex, HardwareInterface, Virtual, NdisPhysicalMedium -AutoSize | Out-String -Width 200 | Write-Host
Get-NetIPAddress | Format-Table InterfaceAlias, AddressFamily, IPAddress, PrefixLength -AutoSize | Out-String -Width 200 | Write-Host
Get-NetRoute | Format-Table ifIndex, DestinationPrefix, NextHop, RouteMetric -AutoSize | Out-String -Width 200 | Write-Host
Get-DnsClientServerAddress | Where-Object ServerAddresses | Format-Table InterfaceAlias, ServerAddresses -AutoSize | Out-String -Width 200 | Write-Host

Say 'who is connected'
Get-NetTCPConnection -State Established -ErrorAction SilentlyContinue | Where-Object { $_.RemoteAddress -notmatch '^(127\.|::1)' } |
    ForEach-Object { $p = Get-CimInstance Win32_Process -Filter "ProcessId=$($_.OwningProcess)"; "$($p.Name) | $($p.ExecutablePath) | port $($_.RemotePort)" } | Sort-Object | Group-Object | ForEach-Object { Write-Host "  $($_.Count) x $($_.Name)" }
Say 'parents of this script'
$at = $PID
while ($at) { $p = Get-CimInstance Win32_Process -Filter "ProcessId=$at"; if (-not $p) { break }; Write-Host "  $($p.Name) | $($p.ExecutablePath) | session $($p.SessionId)"; $at = $p.ParentProcessId }
Say "runner programs: $((Find-RunnerPrograms) -join ' ; ')"

Say 'WSL, Docker, Hyper-V'
Write-Host (Run wsl.exe '--version' 30).Text
Write-Host (Run wsl.exe '--status' 30).Text
Write-Host (Run wsl.exe '--list --verbose' 30).Text
Write-Host (Run docker.exe 'images' 30).Text
Write-Host (Run docker.exe 'network ls' 30).Text
Get-Service docker, vmms, vmcompute, hns, WslService, LxssManager, SharedAccess, WinNat -ErrorAction SilentlyContinue | Format-Table Name, Status, StartType -AutoSize | Out-String | Write-Host
Get-CimInstance Win32_Processor | ForEach-Object { Write-Host "  $($_.Name), virtualization in firmware $($_.VirtualizationFirmwareEnabled), hypervisor present $((Get-CimInstance Win32_ComputerSystem).HypervisorPresent)" }

Say 'pktmon'
Write-Host (Run pktmon.exe 'list' 30).Text
Write-Host (Run pktmon.exe 'start help' 30).Text
Write-Host (Run pktmon.exe 'etl2pcap help' 30).Text

$jobs | Wait-Job -Timeout 240 | Out-Null
foreach ($job in $jobs) { Write-Host (Receive-Job $job 2>&1 | Out-String) }
Get-ChildItem "$Lab\block", "$Lab\marker", "$Lab\rootfs.tar" -ErrorAction SilentlyContinue | Format-Table Name, Length | Out-String | Write-Host

Say 'normal user'
New-LabUser
$own4 = (Get-NetIPAddress -AddressFamily IPv4 | Where-Object { $_.InterfaceIndex -eq (Get-NetRoute -DestinationPrefix '0.0.0.0/0' | Sort-Object RouteMetric | Select-Object -First 1).ifIndex }).IPAddress
$route = Get-NetRoute -DestinationPrefix '0.0.0.0/0' | Sort-Object RouteMetric | Select-Object -First 1
$dns = (Get-DnsClientServerAddress -InterfaceIndex $route.ifIndex -AddressFamily IPv4).ServerAddresses[0]
$marker = Start-AsUser "$Lab\marker\marker.exe" "send --log $Lab\logs\marker.log --seconds 45 --own4 $own4 --dns $dns --router $($route.NextHop)"
Start-Sleep 5
Say "marker as user: running=$(if ($marker) { -not $marker.HasExited }) owner=$((Get-CimInstance Win32_Process -Filter "Name='marker.exe'" | Invoke-CimMethod -MethodName GetOwner | ForEach-Object User) -join ',')"
Get-Content "$Lab\logs\marker.log" -ErrorAction SilentlyContinue | Select-Object -First 3 | Write-Host

Say 'capture and a short block'
$component = @((Run pktmon.exe 'list' 30).Text -split "`r?`n")
$watch = [Diagnostics.Stopwatch]::StartNew()
Write-Host (Run netsh.exe "wfp show filters file=$Lab\logs\before.xml" 60).Text
Say "netsh wfp show filters took $($watch.ElapsedMilliseconds) ms, $((Get-Item "$Lab\logs\before.xml" -ErrorAction SilentlyContinue).Length) bytes"
$allow = (Find-RunnerPrograms | ForEach-Object { "--lab-program $(Quote $_)" }) -join ' '
$dog = Start-Process $Block 'watchdog --after 60' -WindowStyle Hidden -PassThru
[void](Block 'status')
[void](Block "on --program C:\Windows\System32\curl.exe $allow")
Start-Sleep 6
[void](Block 'status')
Write-Host (Run netsh.exe "wfp show filters file=$Lab\logs\during.xml" 60).Text
$page = Run C:\Windows\System32\curl.exe '-sS --max-time 10 -o NUL -w "%{http_code} %{time_total}" https://1.1.1.1/' 20
Say "allowed program by path: $($page.Text)"
[void](Block 'off')
Start-Sleep 3
Get-Content "$Lab\logs\marker.log" | Select-Object -Last 14 | Write-Host

if (Test-Path "$Lab\rootfs.tar") {
    foreach ($version in 1, 2) {
        Say "WSL $version"
        $result = Run wsl.exe "--import lab$version $Lab\wsl$version $Lab\rootfs.tar --version $version" 120
        Say "import -> $($result.Code): $($result.Text)"
        $result = Run wsl.exe "-d lab$version --exec /marker 5 203.0.113.77 -" 90
        Say "marker -> $($result.Code): $($result.Text)"
        Get-NetAdapter -IncludeHidden | Where-Object { $_.Status -eq 'Up' -and $_.Name -match 'vEthernet|WSL' } | Format-Table Name, InterfaceDescription, ifIndex -AutoSize | Out-String | Write-Host
    }
}
Say 'done'
Copy-Item "$Lab\logs\marker.log" $Out -ErrorAction SilentlyContinue
'probe only, see the log' | Set-Content "$Out\result.md" -Encoding UTF8
