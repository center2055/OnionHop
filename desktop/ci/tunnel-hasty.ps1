# A program that belongs into Tor and hangs up before anybody has answered it, as one does that is closed or gives up a page.
# Then nobody can say any more whose connection it was, and the tunnel must not take it for one that goes out directly.
#   tunnel-hasty.ps1 <address> <milliseconds until it hangs up> <seconds>
param([Parameter(Mandatory)][string]$Address, [Parameter(Mandatory)][int]$Milliseconds, [Parameter(Mandatory)][int]$Seconds)
if ($env:ONIONHOP_DISPOSABLE_MACHINE -ne '1' -or $env:GITHUB_ACTIONS -ne 'true') { Write-Host 'This is not a machine that is thrown away. Nothing was done.'; exit 0 }

$to = [Net.IPEndPoint]::new([Net.IPAddress]$Address, 80)
$open = [Collections.Generic.Queue[object]]::new()
$clock = [Diagnostics.Stopwatch]::StartNew()
$tries = 0
while ($clock.Elapsed.TotalSeconds -lt $Seconds) {
    while ($open.Count -gt 0 -and $clock.ElapsedMilliseconds - $open.Peek().Since -ge $Milliseconds) { $open.Dequeue().Socket.Close() }
    $socket = [Net.Sockets.Socket]::new('InterNetwork', 'Stream', 'Tcp')
    $socket.Blocking = $false
    $since = $clock.ElapsedMilliseconds
    try { $socket.Connect($to) } catch { }
    if ($Milliseconds -eq 0) { $socket.Close() } else { $open.Enqueue([pscustomobject]@{ Socket = $socket; Since = $since }) }
    $tries++
    Start-Sleep -Milliseconds 75
}

while ($open.Count -gt 0) { $open.Dequeue().Socket.Close() }
"$tries connections"
