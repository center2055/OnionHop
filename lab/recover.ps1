# E2 on Windows, third machine: how fast does a running Tor come back after the tunnel program died and was started
# again, with the block up all the time? Nine Tors without bridges, three of each kind:
#   alone   nobody tells Tor anything
#   push    after the new start: DisableNetwork=1, then 0
#   pause   DisableNetwork=1 as soon as the tunnel program is dead, 0 when it runs again
. "$PSScriptRoot\common.ps1"

$jobs = @()
foreach ($part in 'block', 'marker') {
    $jobs += Start-Job { param($s, $l, $p) dotnet publish "$s\$p" -c Release -o "$l\$p" 2>&1 | Out-String } -ArgumentList $Source, $Lab, $part
}
New-LabUser
Get-Programs
$jobs | Wait-Job -Timeout 240 | Out-Null
$jobs | Receive-Job 2>&1 | Out-String | Write-Host
if (-not (Test-Path $Block)) { Say 'the block program was not built'; 'not built' | Set-Content "$Out\result.md"; exit 0 }
$allow = (Find-RunnerPrograms | ForEach-Object { "--lab-program $(Quote $_)" }) -join ' '
$let = "--program $Core\sing-box.exe --spare-routes $allow"
$dogs = Start-Watchdogs 720

function Send-Tor([int]$number, [string[]]$commands) {
    try {
        $client = New-Object Net.Sockets.TcpClient('127.0.0.1', (19100 + $number))
        $client.ReceiveTimeout = 8000
        $reader = New-Object IO.StreamReader($client.GetStream()); $writer = New-Object IO.StreamWriter($client.GetStream()); $writer.NewLine = "`r`n"; $writer.AutoFlush = $true
        $answers = foreach ($command in @('AUTHENTICATE ""') + $commands) { $writer.WriteLine($command); $reader.ReadLine() }
        $client.Close()
        return $answers -join ', '
    } catch { return 'control port did not answer' }
}
$kinds = 'alone', 'push', 'pause'
$slash = $Lab -replace '\\', '/'
$tors = foreach ($number in 0..8) {
    New-Item -ItemType Directory -Force "$Lab\data\t$number" | Out-Null
    [IO.File]::WriteAllLines("$Lab\data\t$number.torrc", @('ClientOnly 1', "SocksPort 127.0.0.1:$(19000 + $number)", "ControlPort 127.0.0.1:$(19100 + $number)", "DataDirectory $slash/data/t$number", "GeoIPFile $slash/core/data/geoip", "GeoIPv6File $slash/core/data/geoip6", "Log notice file $slash/logs/tor-t$number.log"))
    [pscustomobject]@{ Number = $number; Kind = $kinds[$number % 3] }
}

[void](Block "on $let")
[void](Start-Tunnel 'on' 'gvisor' 1)
[void](Block "on $let --adapter OnionHop")
foreach ($tor in $tors) {
    [void](Start-AsUser "$Core\tor\tor.exe" "--quiet -f $Lab\data\t$($tor.Number).torrc")
    [void](Start-AsUser "$Lab\marker\marker.exe" "socks --log $Lab\logs\s$($tor.Number).log --seconds 660 --port $(19000 + $tor.Number)")
}
function First-Answer([int]$number, [double]$from) {
    foreach ($line in Get-Content "$Lab\logs\s$number.log" -ErrorAction SilentlyContinue) {
        $parts = $line -split ' '
        if ($parts[2] -eq 'tor' -and [double]::Parse($parts[0], [Globalization.CultureInfo]::InvariantCulture) -ge $from) { return [double]::Parse($parts[1], [Globalization.CultureInfo]::InvariantCulture) }
    }
    return 0
}
function Wait-All([double]$from, [int]$seconds) {
    $limit = (Get-Date).AddSeconds($seconds)
    while ((Get-Date) -lt $limit -and ($tors | Where-Object { -not (First-Answer $_.Number $from) })) { Start-Sleep 1 }
}
$start = Now
Wait-All $start 90
Say "ready: $(@($tors | Where-Object { First-Answer $_.Number $start }).Count) of 9"

$epoch = 1
foreach ($outage in 5, 12, 37, 37) {
    Start-Sleep 5
    Stop-Process -Id $script:Tunnel.Id -Force
    foreach ($tor in $tors | Where-Object Kind -eq 'pause') { [void](Send-Tor $tor.Number 'SETCONF DisableNetwork=1') }
    Start-Sleep $outage
    $epoch++
    [void](Start-Tunnel 'on' 'gvisor' $epoch)
    $again = Now
    $answers = foreach ($tor in $tors | Where-Object Kind -ne 'alone') {
        if ($tor.Kind -eq 'push') { Send-Tor $tor.Number @('SETCONF DisableNetwork=1', 'SETCONF DisableNetwork=0') } else { Send-Tor $tor.Number 'SETCONF DisableNetwork=0' }
    }
    Say "control ports: $(($answers | Group-Object | ForEach-Object { "$($_.Count) x $($_.Name)" }) -join '; ')"
    Wait-All $again 100
    foreach ($kind in $kinds) {
        $times = @($tors | Where-Object Kind -eq $kind | ForEach-Object { $t = First-Answer $_.Number $again; if ($t) { [Math]::Round($t - $again, 1) } else { 'not within 100' } })
        Case "tunnel gone for $outage s, Tor $kind" 'a page comes again' "after $($times -join ', ') s" ($times -notcontains 'not within 100')
    }
}
Stop-Process -Id $script:Tunnel.Id -Force
[void](Block 'off')
Write-Result 'E2 on Windows: how fast Tor comes back'
$dogs | Stop-Process -Force -ErrorAction SilentlyContinue
Say 'done'
exit 0
