// Renderer: draws the state pushed by DXLogBridge. Talks to DXLog only via window.dxlog (preload.js).
const $ = (sel, root = document) => root.querySelector(sel);
const cards = [1, 2].map((n) => $(`.radio[data-radio="${n}"]`));

function setStatus({ connected, port }) {
  const el = $('#status');
  el.textContent = connected ? 'DXLog connected' : `Waiting for DXLog bridge on 127.0.0.1:${port} …`;
  el.className = connected ? 'ok' : 'wait';
}

function render(state) {
  for (const r of state.radios) {
    const card = cards[r.radio - 1];
    if (!card) continue;
    card.classList.toggle('focused', state.focusedRadio === r.radio);
    $('.freq', card).textContent = Number(r.freq).toFixed(2);
    $('.meta', card).textContent = `${r.band}m  ${r.mode}  VFO ${r.vfo}`;
    const tx = $('.tx', card);
    tx.textContent = r.tx ? 'TX' : 'RX';
    tx.classList.toggle('on', r.tx);
  }
  $('#op').textContent = state.operator ? `op ${state.operator}` : '';
}

window.dxlog.onStatus(setStatus);
window.dxlog.getStatus().then(setStatus);
window.dxlog.onMessage((msg) => {
  if (msg.type === 'state') { render(msg); $('#err').textContent = ''; }
  else if (msg.type === 'error') $('#err').textContent = msg.message;
});

cards.forEach((card, i) => {
  $('form', card).addEventListener('submit', (e) => {
    e.preventDefault();
    const f = parseFloat($('input', card).value);
    if (f > 0) window.dxlog.setFrequency(i + 1, f);
  });
});
