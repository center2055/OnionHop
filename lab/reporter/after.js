// Windows starts this after a restart of the machine. The job is lost then, but the trace on the disk is not.
const fs = require('fs'), net = require('net'), { spawnSync } = require('child_process'), { send, part } = require('./send.js');
const wait = ms => new Promise(done => setTimeout(done, ms));
const reach = () => new Promise(done => {
  const socket = net.connect({ host: 'github.com', port: 443, timeout: 4000 });
  socket.on('connect', () => { socket.destroy(); done(true); }).on('error', () => done(false)).on('timeout', () => { socket.destroy(); done(false); });
});
(async () => {
  const file = 'C:\\e5r\\trace\\after.txt', note = text => fs.appendFileSync(file, text + '\n');
  note(`${new Date().toISOString()} Windows is running again`);
  const script = `
$ErrorActionPreference = 'SilentlyContinue'
'started: ' + (Get-CimInstance Win32_OperatingSystem).LastBootUpTime.ToUniversalTime().ToString('o')
'automatic restart after a crash: ' + (Get-ItemProperty HKLM:\\SYSTEM\\CurrentControlSet\\Control\\CrashControl).AutoReboot
Get-ChildItem C:\\Windows\\Minidump, C:\\Windows\\MEMORY.DMP, C:\\Windows\\LiveKernelReports -Recurse -File | ForEach-Object { 'dump: ' + $_.Name + ' ' + $_.Length + ' ' + $_.LastWriteTimeUtc.ToString('o') }
Get-WinEvent -FilterHashtable @{ LogName = 'System'; Id = 12, 13, 41, 109, 1001, 1074, 6005, 6006, 6008; StartTime = (Get-Date).AddMinutes(-90) } | Sort-Object TimeCreated | ForEach-Object { $_.TimeCreated.ToUniversalTime().ToString('HH:mm:ss') + ' ' + $_.ProviderName + ' ' + $_.Id + ' ' + (($_.Message -replace '\\s+', ' ')) }
'--- warnings and errors of the last hour'
Get-WinEvent -FilterHashtable @{ LogName = 'System'; Level = 1, 2, 3; StartTime = (Get-Date).AddMinutes(-60) } | Sort-Object TimeCreated | Select-Object -Last 60 | ForEach-Object { $m = ($_.Message -replace '\\s+', ' '); $_.TimeCreated.ToUniversalTime().ToString('HH:mm:ss') + ' ' + $_.ProviderName + ' ' + $_.Id + ' ' + $m.Substring(0, [Math]::Min(220, $m.Length)) }`;
  const seen = spawnSync('powershell', ['-NoProfile', '-Command', script], { encoding: 'utf8', timeout: 90000 });
  note(seen.stdout + seen.stderr);
  for (let i = 0; i < 60; i++) {
    if (await reach()) {
      note(`${new Date().toISOString()} the network works`);
      if (send(`after-restart-${part}-${i}`, 'C:\\e5r\\trace', 14)) return;
    }
    await wait(5000);
  }
})();
