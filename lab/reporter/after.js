// Windows starts this after a restart of the machine. The job is lost then, but the trace on the disk is not.
const os = require('os'), fs = require('fs'), net = require('net'), { spawn, spawnSync } = require('child_process'), { send, part } = require('./send.js');
const wait = ms => new Promise(done => setTimeout(done, ms));
const reach = (host = 'github.com', port = 443) => new Promise(done => {
  const socket = net.connect({ host, port, timeout: 4000 });
  socket.on('connect', () => { socket.destroy(); done(true); }).on('error', () => done(false)).on('timeout', () => { socket.destroy(); done(false); });
});
const file = 'C:\\e5r\\trace\\after.txt', note = text => fs.appendFileSync(file, text + '\n');
const ask = (title, script, seconds) => {
  const seen = spawnSync('powershell', ['-NoProfile', '-Command', "$ErrorActionPreference = 'SilentlyContinue'\n" + script], { encoding: 'utf8', timeout: seconds * 1000 });
  note(`--- ${title}${seen.error ? ' (' + seen.error.code + ')' : ''}\n${seen.stdout || ''}${(seen.stderr || '').slice(0, 500)}`);
};
async function upload(name) {
  for (let i = 0; i < 60; i++) {
    if (await reach() && send(`${name}-${part}-${i}`, 'C:\\e5r\\trace', 14)) return;
    await wait(4000);
  }
}
function dumps() {
  for (const folder of ['C:\\Windows\\Minidump', 'C:\\Windows']) {
    let names = [];
    try { names = fs.readdirSync(folder).filter(name => /\.dmp$/i.test(name)); } catch { }
    for (const name of names) {
      const full = folder + '\\' + name, head = Buffer.alloc(0x60), handle = fs.openSync(full, 'r');
      fs.readSync(handle, head, 0, 0x60, 0);
      fs.closeSync(handle);
      note(`dump ${name}: ${fs.statSync(full).size} bytes, ${head.toString('latin1', 0, 8)}, stop code 0x${head.readUInt32LE(0x38).toString(16)}, values ${[0x40, 0x48, 0x50, 0x58].map(at => '0x' + head.readBigUInt64LE(at).toString(16)).join(' ')}`);
      const kd = ['C:\\Program Files (x86)\\Windows Kits\\10\\Debuggers\\x64\\kd.exe', 'C:\\Program Files\\Windows Kits\\10\\Debuggers\\x64\\kd.exe'].find(fs.existsSync);
      if (!kd) { note('no debugger on this machine'); continue; }
      const seen = spawnSync(kd, ['-z', full, '-y', 'srv*C:\\e5r\\symbols*https://msdl.microsoft.com/download/symbols', '-c', '!analyze -v; q'], { encoding: 'utf8', timeout: 400000 });
      note((seen.stdout || '').split('\n').filter(line => /BUGCHECK|MODULE_NAME|IMAGE_NAME|PROCESS_NAME|FAILURE_BUCKET|SYMBOL_NAME|^[0-9a-f`]{17} .*!/.test(line)).slice(0, 60).join('\n'));
    }
  }
}
// The tunnel was up when the machine was restarted: does it start again, and is the network there after its end?
async function tunnelAgain() {
  const core = spawn('C:\\e5\\sing-box.exe', ['run', '-c', 'C:\\e5r\\tunnel.json'], { stdio: 'ignore', windowsHide: true });
  await wait(9000);
  const inside = await reach();
  const routes = (spawnSync('route', ['print', '-4'], { encoding: 'utf8' }).stdout.match(/172\.19\.0\./g) || []).length;
  core.kill();
  const ended = Date.now();
  while (!await reach() && Date.now() - ended < 60000) await wait(50);
  note(`the tunnel again: runs ${core.exitCode === null}, ${routes} places in the routes, a connection while it ran ${inside}, network after its hard end ${await reach()} after ${Date.now() - ended} ms`);
}
(async () => {
  note(`${new Date().toISOString()} Windows is running again, ${os.uptime().toFixed(0)} s after its start`);
  let neighbour = false, github = false;
  while (os.uptime() < 400 && !(neighbour && github)) {
    if (!neighbour && (neighbour = await reach('168.63.129.16', 80))) note(`${os.uptime().toFixed(0)} s after the start: network by address`);
    if (!github && (github = await reach())) note(`${os.uptime().toFixed(0)} s after the start: network by name`);
    await wait(300);
  }
  await upload('after-restart');
  ask('adapters, addresses, DNS servers and routes', "Get-NetAdapter -IncludeHidden | Where-Object Status -ne 'Not Present' | Format-Table -AutoSize Name,InterfaceDescription,Status | Out-String -Width 160; Get-PnpDevice -Class Net | Where-Object FriendlyName -match 'tun' | Format-Table -AutoSize FriendlyName,Status,Present | Out-String -Width 160; Get-DnsClientServerAddress -AddressFamily IPv4 | Format-Table -AutoSize InterfaceAlias,ServerAddresses | Out-String -Width 160; route print -4 | Select-String '172.19'", 90);
  if (fs.existsSync('C:\\e5r\\tunnel.json')) await tunnelAgain();
  await upload('after-tunnel');
  await wait(45000);
  try { dumps(); } catch (error) { note('dumps: ' + error.message); }
  ask('start', "'started: ' + (Get-CimInstance Win32_OperatingSystem).LastBootUpTime.ToUniversalTime().ToString('o')", 60);
  ask('why it ended', `Get-WinEvent -FilterHashtable @{ LogName = 'System'; Id = 12, 13, 41, 109, 1001, 1074, 6005, 6006, 6008; StartTime = (Get-Date).AddMinutes(-90) } | Sort-Object TimeCreated | ForEach-Object { $_.TimeCreated.ToUniversalTime().ToString('HH:mm:ss') + ' ' + $_.ProviderName + ' ' + $_.Id + ' ' + (($_.Message -replace '\\s+', ' ')) }`, 200);
  ask('warnings and errors of the last hour', `Get-WinEvent -FilterHashtable @{ LogName = 'System'; Level = 1, 2, 3; StartTime = (Get-Date).AddMinutes(-60) } | Sort-Object TimeCreated | Select-Object -Last 60 | ForEach-Object { $m = ($_.Message -replace '\\s+', ' '); $_.TimeCreated.ToUniversalTime().ToString('HH:mm:ss') + ' ' + $_.ProviderName + ' ' + $_.Id + ' ' + $m.Substring(0, [Math]::Min(220, $m.Length)) }`, 200);
  await upload('after-events');
})();
