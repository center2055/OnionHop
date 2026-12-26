// Uploads a folder as an artifact, with GitHub's own upload action.
const fs = require('fs'), { spawnSync } = require('child_process');
const keep = JSON.parse(fs.readFileSync('C:\\e5r\\env.json', 'utf8'));
exports.part = keep.PART;
exports.send = (name, folder, days) => {
  const env = { ...process.env, ...keep, GITHUB_ACTIONS: 'true', RUNNER_TEMP: 'C:\\e5r', INPUT_NAME: name, INPUT_PATH: folder, 'INPUT_IF-NO-FILES-FOUND': 'warn', 'INPUT_RETENTION-DAYS': String(days),
    'INPUT_COMPRESSION-LEVEL': '6', INPUT_OVERWRITE: 'false', 'INPUT_INCLUDE-HIDDEN-FILES': 'false' };
  delete env.GITHUB_OUTPUT;
  delete env.GITHUB_STATE;
  const done = spawnSync('C:\\e5r\\node.exe', ['C:\\e5r\\upload\\index.js'], { env, cwd: 'C:\\e5r', encoding: 'utf8', timeout: 60000, windowsHide: true });
  return done.status === 0;
};
