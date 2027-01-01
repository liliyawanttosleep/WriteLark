// Drives Chrome for Testing with the extension over the DevTools protocol. The extension's messages go through the real
// WriteLarkHost.exe to a trial copy of the program. Only start this through the machine-wide gate:
//   python <chrome_profile.py> run -- node tests/extension/<script>.mjs <data folder of the running trial copy>
import { spawn } from 'node:child_process';
import crypto from 'node:crypto';
import fs from 'node:fs';
import http from 'node:http';
import path from 'node:path';

const root = path.resolve(import.meta.dirname, '../..');
const CHROME = process.env.CHROME_FOR_TESTING ?? 'D:/idm/data/chrome-for-testing/chrome-win64/chrome.exe';
const PROGRAM = process.env.WRITELARK_PROGRAM ?? path.join(root, 'artifacts/app/bin/WriteLark.App/release');
const ORIGIN = 'chrome-extension://iinioobofemhejoidohhocenaibejapf/';
export const sleep = ms => new Promise(done => setTimeout(done, ms));
export async function until(what, check, timeout = 12_000) {
  const end = Date.now() + timeout; let last;
  for (;;) { try { last = await check(); } catch (e) { last = undefined; if (Date.now() > end) throw new Error(`${what}: ${e.message}`); } if (last) return last; if (Date.now() > end) throw new Error('timed out: ' + what); await sleep(40); }
}

/** The test pages, on any host name (see --host-resolver-rules), so that site rules can be tried. */
export async function startSite(folder = path.join(import.meta.dirname, 'pages')) {
  const server = http.createServer((req, res) => {
    const file = path.join(folder, path.basename(new URL(req.url, 'http://x').pathname) || 'index.html');
    if (!fs.existsSync(file)) { res.writeHead(404); return res.end(); } res.writeHead(200, { 'Content-Type': file.endsWith('.js') ? 'text/javascript' : 'text/html; charset=utf-8' }); res.end(fs.readFileSync(file));
  });
  await new Promise(done => server.listen(0, '127.0.0.1', done)); const { port } = server.address();
  return { port, url: (page, host = '127.0.0.1') => `http://${host}:${port}/${page}`, close() { server.close(); server.closeAllConnections(); } };
}

/** What Chrome itself does with a native host: one process per port, frames on stdio. */
class Hosts {
  #children = new Map(); down = false;
  constructor(data) { this.pipe = 'WriteLark.Bridge.' + crypto.createHash('sha256').update(path.resolve(data).toUpperCase()).digest('hex').slice(0, 8).toUpperCase(); }
  open(id, deliver, dropped) {
    if (this.down) return setTimeout(dropped, 20);
    const child = spawn(path.join(PROGRAM, 'WriteLarkHost.exe'), [ORIGIN], { env: { DOTNET_ROOT: 'D:/Tools/dotnet', ...process.env, WRITELARK_PIPE: this.pipe }, stdio: ['pipe', 'pipe', 'inherit'], windowsHide: true });
    this.#children.set(id, child); let buffer = Buffer.alloc(0); child.stdin.on('error', () => {});
    child.stdout.on('data', chunk => { buffer = Buffer.concat([buffer, chunk]); while (buffer.length >= 4 && buffer.length >= 4 + buffer.readUInt32LE()) { const end = 4 + buffer.readUInt32LE(); deliver(buffer.subarray(4, end).toString()); buffer = buffer.subarray(end); } });
    child.on('exit', () => { if (this.#children.delete(id)) dropped(); });
  }
  send(id, json) { const body = Buffer.from(json), head = Buffer.alloc(4); head.writeUInt32LE(body.length); this.#children.get(id)?.stdin.write(Buffer.concat([head, body])); }
  close(id) { const c = this.#children.get(id); this.#children.delete(id); c?.stdin.end(); }
  kill() { for (const c of [...this.#children.values()]) c.kill(); }
  stop() { for (const id of [...this.#children.keys()]) this.close(id); }
}
// Stands in for the registry entry that a real browser needs. Put in front of the service worker of the test copy only.
const STUB = `(() => { const ports = new Map(); let next = Date.now();
  globalThis.__native = (id, action, payload) => { const p = ports.get(id); if (!p) return; if (action === 'message') p.message.forEach(f => f(JSON.parse(payload))); else { ports.delete(id); p.gone.forEach(f => f()); } };
  chrome.runtime.connectNative = name => { const id = String(next++), p = { message: [], gone: [] }; ports.set(id, p); __toHost(JSON.stringify({ id, open: name }));
    return { name, onMessage: { addListener: f => p.message.push(f) }, onDisconnect: { addListener: f => p.gone.push(f) }, postMessage: m => __toHost(JSON.stringify({ id, message: JSON.stringify(m) })), disconnect: () => { ports.delete(id); __toHost(JSON.stringify({ id, close: true })); } }; };
})();\n`;

export class Browser {
  #socket; #next = 1; #waiting = new Map(); #sessions = new Map(); #child; errors = []; sent = []; hosts;
  static async start(data, { dark = false, width = 1280, height = 800, extension: use = true, online = false } = {}) {
    const profile = process.env.CHROME_TEST_PROFILE; if (!profile) throw new Error('Run this through chrome_profile.py run -- node …');
    const b = new Browser(); b.hosts = new Hosts(data); b.use = use; const extension = path.join(path.resolve(data), 'extension-under-test'); fs.rmSync(extension, { recursive: true, force: true }); fs.cpSync(path.join(PROGRAM, 'extension'), extension, { recursive: true });
    const worker = path.join(extension, 'sw.js'); fs.writeFileSync(worker, STUB + fs.readFileSync(worker, 'utf8')); const file = path.join(profile, 'DevToolsActivePort'); fs.rmSync(file, { force: true });
    b.#child = spawn(CHROME, ['--headless=new', '--user-data-dir=' + profile, '--remote-debugging-port=0', ...(use ? ['--load-extension=' + extension] : []), '--no-first-run', '--no-default-browser-check', '--disable-background-networking', '--disable-component-update', '--disable-sync', '--mute-audio', '--lang=zh-CN',
      ...(online ? [] : ['--host-resolver-rules=MAP * 127.0.0.1']), `--window-size=${width},${height}`, '--blink-settings=preferredColorScheme=' + (dark ? 0 : 1), 'about:blank'], { stdio: 'ignore' });
    const [port, address] = (await until('Chrome', () => fs.existsSync(file) && fs.readFileSync(file, 'utf8').trim().split('\n').length === 2 && fs.readFileSync(file, 'utf8'), 20_000)).trim().split('\n');
    b.#socket = new WebSocket(`ws://127.0.0.1:${port}${address}`); await new Promise((done, fail) => { b.#socket.onopen = done; b.#socket.onerror = fail; }); b.#socket.onmessage = e => b.#receive(JSON.parse(e.data));
    await b.send('Target.setAutoAttach', { autoAttach: true, waitForDebuggerOnStart: true, flatten: true, filter: [{ type: 'browser', exclude: true }, { type: 'tab', exclude: true }, {}] }); if (use) await until('service worker', () => b.worker, 15_000); return b;
  }
  send(method, params = {}, sessionId) { const id = this.#next++; return new Promise((resolve, reject) => { this.#waiting.set(id, { resolve, reject, method }); this.#socket.send(JSON.stringify({ id, method, params, sessionId })); }); }
  #receive(m) {
    if (m.id) { const w = this.#waiting.get(m.id); this.#waiting.delete(m.id); if (m.error) w.reject(new Error(`${w.method}: ${m.error.message}`)); else w.resolve(m.result); return; }
    const quiet = () => {}, p = m.params;
    if (m.method === 'Target.attachedToTarget') {
      const { sessionId, targetInfo } = p; if (targetInfo.type === 'service_worker' && m.sessionId) { void this.send('Runtime.runIfWaitingForDebugger', {}, sessionId).then(() => this.send('Target.detachFromTarget', { sessionId }, m.sessionId)).catch(quiet); return; }
      const session = { id: sessionId, ...targetInfo }; this.#sessions.set(sessionId, session);
      void (async () => {
        if (targetInfo.type === 'service_worker' && targetInfo.url.startsWith(ORIGIN)) { await this.send('Runtime.enable', {}, sessionId); await this.send('Runtime.addBinding', { name: '__toHost' }, sessionId); session.ready = true; }
        else if (targetInfo.type === 'page' || targetInfo.type === 'iframe') { await this.send('Runtime.enable', {}, sessionId); await this.send('Page.enable', {}, sessionId); await this.send('Target.setAutoAttach', { autoAttach: true, waitForDebuggerOnStart: true, flatten: true }, sessionId); }
        await this.send('Runtime.runIfWaitingForDebugger', {}, sessionId);
      })().catch(quiet);
    } else if (m.method === 'Target.detachedFromTarget') this.#sessions.delete(p.sessionId);
    else if (m.method === 'Fetch.requestPaused') {
      const f = path.join(this.folder, path.basename(new URL(p.request.url).pathname) || 'index.html'), found = fs.existsSync(f) && fs.statSync(f).isFile();
      void this.send('Fetch.fulfillRequest', { requestId: p.requestId, responseCode: found ? 200 : 404, responseHeaders: [{ name: 'Content-Type', value: f.endsWith('.js') ? 'text/javascript' : 'text/html; charset=utf-8' }], body: found ? fs.readFileSync(f).toString('base64') : '' }, m.sessionId).catch(quiet);
    }
    else if (m.method === 'Target.targetInfoChanged') { for (const s of this.#sessions.values()) if (s.targetId === p.targetInfo.targetId) Object.assign(s, p.targetInfo); }
    else if (m.method === 'Runtime.exceptionThrown') this.errors.push(p.exceptionDetails.exception?.description ?? p.exceptionDetails.text);
    else if (m.method === 'Runtime.consoleAPICalled' && p.type === 'error') this.errors.push(p.args.map(a => a.value ?? a.description).join(' '));
    else if (m.method === 'Runtime.bindingCalled' && p.name === '__toHost') {
      const { id, open, message, close } = JSON.parse(p.payload), tell = (action, payload) => this.send('Runtime.evaluate', { expression: `__native(${JSON.stringify(id)}, ${JSON.stringify(action)}, ${JSON.stringify(payload ?? '')})` }, m.sessionId).catch(quiet);
      if (open) this.hosts.open(id, json => tell('message', json), () => tell('gone')); if (message) { this.sent.push(JSON.parse(message)); this.hosts.send(id, message); } if (close) this.hosts.close(id);
    }
  }
  get worker() { return [...this.#sessions.values()].find(s => s.type === 'service_worker' && s.url.startsWith(ORIGIN) && s.ready); }
  async evaluate(session, expression) { const r = await this.send('Runtime.evaluate', { expression, awaitPromise: true, returnByValue: true, userGesture: true }, session.id); if (r.exceptionDetails) throw new Error(r.exceptionDetails.exception?.description ?? r.exceptionDetails.text); return r.result.value; }
  async open(url) { const { targetId } = await this.send('Target.createTarget', { url }), session = await until('page', () => [...this.#sessions.values()].find(s => s.targetId === targetId)); await until('page loaded', async () => await this.evaluate(session, 'document.readyState') === 'complete' && session.url !== 'about:blank'); await sleep(120); return new Page(this, session); }
  /** A page of the folder under any https address. Nothing goes to the network: every request of the tab is answered from the folder. */
  async openAs(host, file, folder) {
    this.folder = folder; const { targetId } = await this.send('Target.createTarget', { url: 'about:blank' }), session = await until('page', () => [...this.#sessions.values()].find(s => s.targetId === targetId)), page = new Page(this, session);
    await page.send('Fetch.enable', { patterns: [{ urlPattern: '*' }] }); await page.send('Page.navigate', { url: `https://${host}/${file}` }); await until('page loaded', async () => await page.eval('location.protocol + document.readyState') === 'https:complete'); await sleep(150); return page;
  }
  async stop() { this.hosts.stop(); const closed = new Promise(done => this.#child.once('exit', done)); await Promise.race([this.send('Browser.close').catch(() => {}), sleep(1500)]); await Promise.race([closed, sleep(6000)]); if (this.#child.exitCode === null) this.#child.kill(); }
}

const CODES = { Enter: 13, Escape: 27, Tab: 9, Backspace: 8, Delete: 46, ArrowLeft: 37, ArrowUp: 38, ArrowRight: 39, ArrowDown: 40, Home: 36, End: 35 };
export class Page {
  constructor(browser, session) { this.browser = browser; this.session = session; }
  send(method, params) { return this.browser.send(method, params, this.session.id); }
  eval(expression) { return this.browser.evaluate(this.session, expression); }
  /** Everything the extension has drawn: [{tag, class, text, node, attributes}] of what is not hidden. */
  async drawn() {
    const { root } = await this.send('DOM.getDocument', { depth: -1, pierce: true }), out = [];
    const attributes = n => Object.fromEntries((n.attributes ?? []).reduce((a, v, i, all) => i % 2 ? a : [...a, [v, all[i + 1]]], [])), text = n => n.nodeType === 3 ? n.nodeValue : n.localName === 'style' || 'hidden' in attributes(n) ? '' : (n.children ?? []).map(text).join('');
    const collect = n => { if (n.nodeType !== 1 || n.localName === 'style') return; const a = attributes(n); if ('hidden' in a) return; out.push({ tag: n.localName, class: ` ${a.class ?? ''} `, text: text(n).trim(), node: n.nodeId, attributes: a }); (n.children ?? []).forEach(collect); };
    const walk = n => { if (n.localName === 'writelark-ui') for (const s of n.shadowRoots ?? []) (s.children ?? []).forEach(collect); else for (const c of [...(n.children ?? []), ...(n.shadowRoots ?? []), ...(n.contentDocument ? [n.contentDocument] : [])]) walk(c); }; walk(root); return out;
  }
  async find(cls, text = '') { return (await this.drawn()).find(e => (e.class.includes(` ${cls} `) || e.tag === cls) && e.text.includes(text)); }
  wait(cls, text = '', timeout) { return until(`.${cls} "${text}"`, () => this.find(cls, text), timeout); }
  gone(cls) { return until(`.${cls} gone`, async () => !await this.find(cls)); }
  async box(e) { const { model } = await this.send('DOM.getBoxModel', { nodeId: e.node }), [x, y, , , x2, y2] = model.border; return { x, y, w: x2 - x, h: y2 - y }; }
  mouse(type, x, y, extra = {}) { return this.send('Input.dispatchMouseEvent', { type, x, y, button: 'none', ...extra }); }
  async clickAt(x, y, count = 1) { await this.mouse('mouseMoved', x, y); await this.mouse('mousePressed', x, y, { button: 'left', clickCount: count }); await this.mouse('mouseReleased', x, y, { button: 'left', clickCount: count }); }
  async click(cls, text = '') { const e = await this.wait(cls, text), b = await this.box(e); await this.clickAt(b.x + b.w / 2, b.y + b.h / 2); }
  async place(selector) { return this.eval(`(() => { const e = document.querySelector(${JSON.stringify(selector)}); e.scrollIntoView({ block: 'nearest' }); const r = e.getBoundingClientRect(); return { x: r.x, y: r.y, w: r.width, h: r.height }; })()`); }
  async clickOn(selector) { const r = await this.place(selector); await this.clickAt(r.x + Math.min(r.w / 2, 40), r.y + Math.min(r.h / 2, 14)); }
  /** Moves over the n-th underline of a kind. */
  async hover(kind = 'i', n = 0) { const e = await until('underline', async () => (await this.drawn()).filter(e => e.tag === 'i' && (kind === 'i' || e.class.includes(` ${kind} `)))[n]), b = await this.box(e); await this.mouse('mouseMoved', b.x + b.w / 2 - 3, b.y - 6); await this.mouse('mouseMoved', b.x + b.w / 2, b.y - 4); return b; }
  async key(key, modifiers = 0) { const text = key === 'Enter' ? '\r' : key.length === 1 && !(modifiers & 3) ? key : undefined, base = { key, modifiers, code: key.length === 1 && /[a-z]/i.test(key) ? 'Key' + key.toUpperCase() : key === '.' ? 'Period' : key, windowsVirtualKeyCode: CODES[key] ?? (/^[a-z0-9 ]$/i.test(key) ? key.toUpperCase().charCodeAt(0) : key === '.' ? 190 : 0) }; const commands = modifiers === 2 ? { z: ['undo'], a: ['selectAll'], y: ['redo'] }[key] : undefined;
    await this.send('Input.dispatchKeyEvent', { type: text ? 'keyDown' : 'rawKeyDown', ...base, ...(text ? { text } : {}), ...(commands ? { commands } : {}) }); await this.send('Input.dispatchKeyEvent', { type: 'keyUp', ...base }); }
  async type(text, pause = 0) { for (const c of text) { await this.key(c === '\n' ? 'Enter' : c); if (pause) await sleep(pause); } }
  async shot(file) { const { data } = await this.send('Page.captureScreenshot', { format: 'png' }); fs.mkdirSync(path.dirname(file), { recursive: true }); fs.writeFileSync(file, Buffer.from(data, 'base64')); }
  close() { return this.browser.send('Target.closeTarget', { targetId: this.session.targetId }); }
}
