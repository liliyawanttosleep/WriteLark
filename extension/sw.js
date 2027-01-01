// Passes requests between web pages and the WriteLark program. Keeps no text.
const HOST = 'io.github.writelark';
let port = null, next = 1, quietUntil = 0;
const waiting = new Map();

function connect() {
  const p = port = chrome.runtime.connectNative(HOST);
  p.onMessage.addListener(m => {
    if (m.type === 'refresh') { broadcast({ type: 'refresh' }); return; }
    const w = waiting.get(m.id); if (!w) return; waiting.delete(m.id);
    if (m.error === 'app_not_running') quietUntil = Date.now() + 4000;
    w(m);
  });
  p.onDisconnect.addListener(() => {
    const missing = /not found|forbidden|not registered/i.test(chrome.runtime.lastError?.message ?? '');
    if (port === p) port = null; quietUntil = Date.now() + 4000;
    for (const w of waiting.values()) w({ ok: false, error: missing ? 'app_not_installed' : 'app_not_running' }); waiting.clear();
  });
}

function ask(message) {
  // While the program is closed, pages do not keep knocking; a click in the popup does.
  if (!message.wake && Date.now() < quietUntil) return Promise.resolve({ ok: false, error: 'app_not_running' });
  return new Promise(done => {
    const id = next++; waiting.set(id, done);
    try { if (!port) connect(); port.postMessage({ ...message, id }); quietUntil = 0; } catch { waiting.delete(id); port = null; done({ ok: false, error: 'app_not_running' }); }
  });
}

// The program brings a newer extension into the same folder; Chrome keeps running the old one until it is loaded again.
async function renew() { try { const disk = await (await fetch(chrome.runtime.getURL('manifest.json'), { cache: 'no-store' })).json(); if (disk.version !== chrome.runtime.getManifest().version) chrome.runtime.reload(); } catch {} }
renew();

async function broadcast(message) { for (const t of await chrome.tabs.query({})) chrome.tabs.sendMessage(t.id, message).catch(() => {}); }

chrome.runtime.onMessage.addListener((m, sender, reply) => {
  if (sender.id !== chrome.runtime.id) return;
  if (m.badge !== undefined) { if (sender.tab) { chrome.action.setBadgeText({ tabId: sender.tab.id, text: m.badge ? String(m.badge) : '' }).catch(() => {}); chrome.action.setBadgeBackgroundColor({ color: '#E5484D' }); } return; }
  ask(m).then(reply); return true;
});
