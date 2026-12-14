// Exposes a minimal, safe API to the page: window.dxlog
const { contextBridge, ipcRenderer } = require('electron');

contextBridge.exposeInMainWorld('dxlog', {
  onMessage: (cb) => ipcRenderer.on('bridge:message', (_e, msg) => cb(msg)),
  onStatus: (cb) => ipcRenderer.on('bridge:status', (_e, s) => cb(s)),
  getStatus: () => ipcRenderer.invoke('bridge:status'),
  setFrequency: (radio, freq, vfo = 'A') => ipcRenderer.send('bridge:send', { cmd: 'setFreq', radio, vfo, freq }),
  send: (msg) => ipcRenderer.send('bridge:send', msg),
});
