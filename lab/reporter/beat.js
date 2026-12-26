// Every 12 seconds, or every 2 for the short parts: the trace as it is now. Ends when the experiment says that it is done.
const fs = require('fs'), { send, part } = require('./send.js');
const wait = ms => new Promise(done => setTimeout(done, ms));
(async () => {
  for (let i = 1; i <= 110; i++) {
    const last = fs.existsSync('C:\\e5r\\done');
    const good = send(`beat-${part}-${String(i).padStart(2, '0')}`, 'C:\\e5r\\trace', 3);
    try { fs.appendFileSync('C:\\e5r\\trace\\beat.txt', `${new Date().toISOString()} upload ${i} ${good ? 'done' : 'FAILED'}\n`); } catch { }
    if (last) return;
    await wait(/^(prep|power)/.test(part) ? 2000 : 12000);
  }
})();
