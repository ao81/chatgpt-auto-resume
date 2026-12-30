// Electronの実行ファイルを ChatGPT.exe に改名し、本物と同じプロセス名で起動できるようにする。
const fs = require('fs');
const path = require('path');

const out = path.join(__dirname, 'dist');
fs.rmSync(out, { recursive: true, force: true });
fs.cpSync(path.join(__dirname, 'node_modules', 'electron', 'dist'), out, { recursive: true });
fs.renameSync(path.join(out, 'electron.exe'), path.join(out, 'ChatGPT.exe'));

const app = path.join(out, 'resources', 'app');
for (const name of ['package.json', 'main.js', 'index.html', 'renderer.js']) {
  fs.cpSync(path.join(__dirname, name), path.join(app, name));
}
fs.cpSync(path.join(__dirname, 'node_modules'), path.join(app, 'node_modules'), {
  recursive: true,
  filter: (source) => !/node_modules[\\/](electron|@electron)([\\/]|$)/.test(source),
});
