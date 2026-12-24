# Does the Windows DNS service of this Windows version send a question for a .onion name out? No tunnel here.
if ($env:ONIONHOP_DISPOSABLE_MACHINE -ne '1') { Write-Host 'This is not a throwaway machine. Nothing was done.'; exit 0 }
$ErrorActionPreference = 'Continue'
$Out = Join-Path (Split-Path $PSScriptRoot) 'out'; $Lab = 'C:\lab'
New-Item -ItemType Directory -Force $Out, $Lab | Out-Null
$os = Get-CimInstance Win32_OperatingSystem
$csc = "$env:SystemRoot\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if (-not (Test-Path $csc)) { $csc = "$env:SystemRoot\Microsoft.NET\FrameworkArm64\v4.0.30319\csc.exe" }
& $csc /nologo /platform:anycpu /optimize+ "/out:$Lab\probe.exe" "$PSScriptRoot\probe.cs" | Out-Host
$r = [Guid]::NewGuid().ToString('N').Substring(0, 7)
$names = @{ onion = "ona$r"; onionv3 = ('onb' + $r).PadRight(56, 'a'); plain = "onc$r"; getaddrinfo = "ond$r"; https = "one$r" }
& pktmon stop 2>&1 | Out-Null
& pktmon start --capture --comp nics --pkt-size 0 --file-name "$Lab\o.etl" 2>&1 | Out-Host
Start-Sleep -Seconds 1
$a = @{}
$a.onion = & "$Lab\probe.exe" svc "$($names.onion).onion" A
$a.onionv3 = & "$Lab\probe.exe" svc "$($names.onionv3).onion" A
$a.getaddrinfo = & "$Lab\probe.exe" gai "$($names.getaddrinfo).onion"
$a.https = & "$Lab\probe.exe" svc "$($names.https).onion" HTTPS
$a.plain = & "$Lab\probe.exe" svc "$($names.plain).github.io" A
Start-Sleep -Seconds 1
& pktmon stop 2>&1 | Out-Null
& pktmon etl2pcap "$Lab\o.etl" --out "$Lab\o.pcapng" 2>&1 | Out-Host
[IO.File]::WriteAllText("$Lab\want.json", (@{ tokens = @($names.Values); addresses = @() } | ConvertTo-Json), (New-Object Text.UTF8Encoding $false))
& python "$PSScriptRoot\capture.py" "$Lab\o.pcapng" "$Lab\want.json" "$Lab\o.json" 2>&1 | Out-Host
$c = if (Test-Path "$Lab\o.json") { [IO.File]::ReadAllText("$Lab\o.json") | ConvertFrom-Json }
$l = @("# .onion and the Windows DNS service: $($os.Caption) $($os.Version)", '', '| question | answer | questions on the wire |', '|---|---|---|')
foreach ($k in 'plain', 'onion', 'onionv3', 'getaddrinfo', 'https') {
    $n = @($c.events | Where-Object { $_.token -eq $names[$k] -and $_.response -eq $false }).Count
    $l += "| $k | $("$($a[$k])".Replace($names[$k], '<name>')) | $n |"
}
[IO.File]::WriteAllText("$Out\result.md", ($l -join "`n") + "`n", (New-Object Text.UTF8Encoding $false))
exit 0
