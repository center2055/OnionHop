// Runs as a step of the job. Copies GitHub's own upload action to C:\e5r and starts beat.js beside the job.
// A task of Windows starts after.js if this machine is started again. Only for a throwaway machine of GitHub.
const fs = require('fs'), path = require('path'), { spawn, spawnSync } = require('child_process');
if (process.env.GITHUB_ACTIONS !== 'true' || process.platform !== 'win32') process.exit(0);
try {
  const home = 'C:\\e5r';
  fs.mkdirSync(home + '\\trace', { recursive: true });
  const upload = path.join(process.env.RUNNER_WORKSPACE, '..', '_actions', 'actions', 'upload-artifact', 'v4', 'dist', 'upload');
  fs.cpSync(upload, home + '\\upload', { recursive: true });
  fs.copyFileSync(process.execPath, home + '\\node.exe');
  for (const name of ['send.js', 'beat.js', 'after.js']) fs.copyFileSync(path.join(__dirname, name), path.join(home, name));
  // What the upload action needs. It stays on this machine and is worthless when the job has ended.
  const keep = {};
  for (const name of Object.keys(process.env)) if (/^(ACTIONS_(RUNTIME_TOKEN|RUNTIME_URL|RESULTS_URL)|GITHUB_(REPOSITORY|RUN_ID|RUN_ATTEMPT|SERVER_URL|WORKFLOW|JOB))$/.test(name)) keep[name] = process.env[name];
  keep.PART = process.env.INPUT_PART;
  fs.writeFileSync(home + '\\env.json', JSON.stringify(keep));
  const task = spawnSync('schtasks', ['/create', '/f', '/tn', 'e5after', '/sc', 'onstart', '/ru', 'SYSTEM', '/rl', 'HIGHEST', '/tr', home + '\\node.exe ' + home + '\\after.js'], { encoding: 'utf8' });
  console.log('task after a restart:', task.status);
  spawn(home + '\\node.exe', [home + '\\beat.js'], { cwd: home, detached: true, stdio: 'ignore', windowsHide: true }).unref();
  console.log('reporter runs');
} catch (error) {
  console.log('no reporter:', error.message);
}
