// DXLog Electron panel — main process.
//
// Launched by the DXLogBridge custom form inside DXLog:
//   electron.exe <this folder> --port=52100 [--embedded]
// Or standalone for development:  npm start   (start "Bridge (feed only)" in DXLog first)
//
// The main process owns the TCP connection to DXLogBridge and relays messages to the
// renderer over IPC (see preload.js), so the page itself needs no Node access.

const { app, BrowserWindow, ipcMain } = require('electron');
const net = require('net');
const path = require('path');

const arg = (name) => {
  const hit = process.argv.find((a) => a.startsWith(`--${name}=`));
  return hit ? hit.split('=')[1] : undefined;
};
const PORT = parseInt(arg('port') || '52100', 10);
const EMBEDDED = process.argv.includes('--embedded');

let win = null;
let sock = null;
let connected = false;
let lastState = null; // the bridge only pushes on change, so replay this to a (re)loaded page

function toRenderer(channel, payload) {
  if (win && !win.isDestroyed()) win.webContents.send(channel, payload);
}

function connect() {
  sock = net.createConnection({ host: '127.0.0.1', port: PORT });
  sock.setNoDelay(true);
  let buf = '';

  sock.on('connect', () => {
    connected = true;
    toRenderer('bridge:status', { connected, port: PORT });
    sock.write(JSON.stringify({ cmd: 'getState' }) + '\n');
  });
  sock.on('data', (chunk) => {
    buf += chunk.toString('utf8');
    let i;
    while ((i = buf.indexOf('\n')) >= 0) {
      const line = buf.slice(0, i);
      buf = buf.slice(i + 1);
      let msg;
      try { msg = JSON.parse(line); } catch { continue; }
      if (msg.type === 'state') lastState = msg;
      toRenderer('bridge:message', msg);
    }
  });
  sock.on('error', () => {}); // 'close' follows
  sock.on('close', () => {
    connected = false;
    toRenderer('bridge:status', { connected, port: PORT });
    setTimeout(connect, 1000);
  });
}

ipcMain.on('bridge:send', (_e, msg) => {
  if (connected) sock.write(JSON.stringify(msg) + '\n');
});
ipcMain.handle('bridge:status', () => ({ connected, port: PORT }));

app.whenReady().then(() => {
  win = new BrowserWindow({
    width: 560,
    height: 300,
    frame: !EMBEDDED,          // borderless when DXLog re-parents it
    backgroundColor: '#17171c',
    autoHideMenuBar: true,
    title: 'DXLog Electron Panel',
    webPreferences: {
      preload: path.join(__dirname, 'preload.js'),
      contextIsolation: true,
      nodeIntegration: false,
      sandbox: true,
    },
  });
  win.webContents.on('did-finish-load', () => {
    toRenderer('bridge:status', { connected, port: PORT });
    if (lastState) toRenderer('bridge:message', lastState);
  });
  win.loadFile(path.join(__dirname, 'renderer', 'index.html'));
  connect();
});

app.on('window-all-closed', () => app.quit());
