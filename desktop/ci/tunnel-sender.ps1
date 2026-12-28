# A program that belongs into Tor and never stops sending, for the real runs of the tunnel. The other marks are sent while
# everything stands still. This one also shows what gets past Tor in between: while the tunnel starts or ends, gets a new plan or
# another network, and while Tor is away. Each packet is of a new connection, as if a program had just begun with it.
#   tunnel-sender.ps1 <file>     ends when the file is there
param([Parameter(Mandatory)][string]$UntilFile)
if ($env:ONIONHOP_DISPOSABLE_MACHINE -ne '1' -or $env:GITHUB_ACTIONS -ne 'true') { Write-Host 'This is not a machine that is thrown away. Nothing was done.'; exit 0 }

# packets.py knows these. Nobody has any of them.
$Tcp = [Net.IPEndPoint]::new([Net.IPAddress]'192.0.2.250', 80)
$Udp = [Net.IPEndPoint]::new([Net.IPAddress]'198.51.100.250', 9)
$Udp6 = [Net.IPEndPoint]::new([Net.IPAddress]'2001:db8:77::fa', 9)
$Name = 'onionhopsender{0}.example.com'

$words = [Text.Encoding]::ASCII.GetBytes('from the sender of the test')
$open = $null
for ($i = 0; -not (Test-Path $UntilFile); $i++) {
    # Closed before Windows asks a second time, or a question from outside would be repeated when the tunnel stands.
    if ($open) { $open.Close(); $open = $null }
    foreach ($to in $Udp, $Udp6) {
        $socket = [Net.Sockets.Socket]::new($to.AddressFamily, 'Dgram', 'Udp')
        try { $socket.SendTo($words, $to) | Out-Null } catch { }
        $socket.Close()
    }

    # Not so often, because Tor carries this one, and nobody is at the other end.
    if ($i % 5 -eq 0) {
        [Net.Dns]::BeginGetHostAddresses(($Name -f $i), $null, $null) | Out-Null
        $open = [Net.Sockets.Socket]::new('InterNetwork', 'Stream', 'Tcp')
        $open.Blocking = $false
        try { $open.Connect($Tcp) } catch { }
    }

    Start-Sleep -Milliseconds 200
}
