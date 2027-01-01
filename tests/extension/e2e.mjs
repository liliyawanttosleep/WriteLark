// python <chrome_profile.py> run -- node tests/extension/e2e.mjs <data folder of a running trial copy> [part of a test name]
import assert from 'node:assert/strict';
import path from 'node:path';
import { Browser, sleep, startSite, until } from './lib.mjs';
const data = path.resolve(process.argv[2]), only = process.argv[3] ?? '', shots = path.join(data, 'shots'), site = await startSite(), b = await Browser.start(data), results = [];
const value = (p, id) => p.eval(`(() => { const e = document.getElementById('${id}') ; return e.value ?? e.innerText.replace(/\\u00a0/g, ' '); })()`);
async function test(name, page, run) {
  if (!name.includes(only)) return; const p = await b.open(site.url(page)), t = Date.now(); b.errors.length = 0;
  try { await run(p); assert.deepEqual(b.errors, []); results.push(['ok  ', name, Date.now() - t]); } catch (e) { results.push(['FAIL', name, e.message.slice(0, 600)]); await p.shot(path.join(shots, 'fail-' + results.length + '.png')).catch(() => {}); } console.log(results.at(-1).join('  ')); await p.close();
}
const lines = async (p, n) => until(n + ' underlines', async () => { const l = (await p.drawn()).filter(e => e.tag === 'i'); return l.length === n && l; });
const settled = p => until('checked', async () => (await p.drawn()).some(e => e.class.includes(' badge ')));
const watch = setTimeout(() => { console.log('FAIL  longer than 150 s'); b.stop().finally(() => process.exit(1)); }, 150_000);
try {
  await test('text area: underline, card, accept, next, undo', 'fields.html', async p => {
    await p.clickOn('#area'); await p.type('I recieve your letter yesterday and she go home. '); await sleep(1300); await lines(p, 2); const over = await p.hover('i', 0); const card = await p.wait('card', 'receive'); assert.match(card.text, /收到|接/); await p.shot(path.join(shots, 'area-card.png'));
    const at = await p.eval(`(() => { const r = document.getElementById('area').getBoundingClientRect(); return [r.x, r.y]; })()`); assert.ok(over.x > at[0] + 10 && over.x < at[0] + 60 && over.y > at[1] + 18 && over.y < at[1] + 36, JSON.stringify([over, at]));
    await p.click('fix'); await until('replaced', async () => (await value(p, 'area')).startsWith('I received your letter')); await p.wait('card', 'goes').catch(() => p.wait('card', 'went')); await p.click('fix'); await until('second', async () => /she (goes|went) home\. $/.test(await value(p, 'area')));
    await p.key('z', 2); await until('undone', async () => (await value(p, 'area')).includes('she go home')); assert.ok(await p.eval('inputs') > 0);
  });
  await test('rich editor: replace keeps bold, one undo for all', 'fields.html', async p => {
    await p.eval(`document.getElementById('rich').innerHTML = '<div>He <b>have two brother</b> in London.</div><div>We discussed about the plan yesterday.</div>'; 0`); await p.clickOn('#rich'); await settled(p); await until('two or more', async () => (await p.drawn()).filter(e => e.tag === 'i').length >= 3); await p.shot(path.join(shots, 'rich.png'));
    await p.click('badge'); await p.wait('panel'); await p.shot(path.join(shots, 'panel.png')); await p.click('main', '一键修正'); await until('fixed', async () => /He has two brothers in London\.\n+We discussed the plan yesterday\./.test(await value(p, 'rich')));
    assert.match(await p.eval(`document.getElementById('rich').innerHTML`), /<b>has two brothers?/); await p.clickOn('#rich'); await p.key('z', 2); await until('all undone', async () => /He have two brother in London\.\n+We discussed about the plan/.test(await value(p, 'rich')));
  });
  await test('single line, shadow root, long scrolled editor', 'fields.html', async p => {
    await p.clickOn('#line'); await p.type('Question about my homeworks '); await sleep(1300); const l = await lines(p, 1), box = await p.box(l[0]), r = await p.place('#line'); assert.ok(box.y > r.y + 10 && box.y < r.y + r.h, JSON.stringify([box, r]));
    await p.eval(`document.getElementById('shadow').shadowRoot.getElementById('in').textContent = 'Their going to the libary.'; 0`); const s = await p.place('#shadow'); await p.clickAt(s.x + 30, s.y + 18); await until('underlines', async () => (await p.drawn()).filter(e => e.tag === 'i').length >= 1); await p.hover('spelling'); await p.wait('card', 'library'); await p.click('fix', 'library'); await until('shadow replaced', () => p.eval(`document.getElementById('shadow').shadowRoot.getElementById('in').textContent.includes('library')`));
    await p.eval(`document.getElementById('long').innerHTML = '<p>He go to school.</p>'.repeat(12); 0`); await p.clickOn('#long'); await settled(p); await sleep(900); const box2 = await p.place('#long'); for (const i of (await p.drawn()).filter(e => e.tag === 'i')) { const q = await p.box(i); assert.ok(q.y >= box2.y - 1 && q.y <= box2.y + box2.h, 'outside: ' + JSON.stringify([q, box2])); }
  });
  await test('after a correction the caret is where the writer was', 'fields.html', async p => {
    await p.clickOn('#area'); await p.type('I recieve your letter and I am happy'); await sleep(1500); await p.hover('i', 0); await p.wait('card'); await p.click('fix'); await until('replaced', async () => !(await value(p, 'area')).includes('recieve')); await p.type(' today'); assert.match(await value(p, 'area'), /I am happy today$/);
    await p.clickOn('#rich'); await p.type('She recieve it and I am glad'); await sleep(1500); await p.hover('i', 0); await p.wait('card'); await p.click('fix'); await until('replaced', async () => !(await value(p, 'rich')).includes('recieve')); await p.type(' today'); assert.match(await value(p, 'rich'), /I am glad today\s*$/);
  });
  await test('clicked twice: corrected once', 'fields.html', async p => {
    await p.clickOn('#area'); await p.type('We tested three vendor in May. She need a laptop. '); await sleep(2500); await p.click('badge'); await p.wait('panel'); await p.click('main', '一键修正'); await p.click('main', '一键修正').catch(() => {}); await sleep(1500); await p.click('main', '一键修正').catch(() => {}); await sleep(600); assert.equal((await value(p, 'area')).trim(), 'We tested three vendors in May. She needs a laptop.');
  });
  await test('sent messages: a spelling that was left stays unmarked', 'fields.html', async p => {
    await p.clickOn('#area'); await p.type('tom said he forgor again'); await sleep(3600); assert.ok((await p.drawn()).some(e => e.tag === 'i')); await p.eval(`(() => { const e = document.getElementById('area'); e.value = ''; e.dispatchEvent(new Event('input', { bubbles: true })); })()`); await p.type('lol i forgor too'); await sleep(2200); assert.equal((await p.drawn()).filter(e => e.tag === 'i').length, 0);
  });
  await test('empty reply box: a suggestion goes in', 'mail.html', async p => {
    await p.eval(`(() => { const e = document.getElementById('body'); e.innerHTML = '<div><br></div>'; })()`); await p.clickOn('#body'); await sleep(900); await p.click('badge'); await p.wait('panel'); await p.click('button', '接下来写什么'); await p.wait('idea', '', 20000); await p.click('main', '插入'); await sleep(500); const t = (await value(p, 'body')).trim(); assert.ok(t.length > 10, t);
  });
  await test('secret and search boxes are left alone', 'fields.html', async p => {
    b.sent.length = 0; for (const id of ['password', 'card', 'mail', 'q', 'code']) { await p.clickOn('#' + id); await p.type('He go home yesterdy'); } await sleep(700); assert.equal(b.sent.filter(m => m.type === 'check').length, 0);
  });
  await test('ignore, dictionary, unheeded words', 'fields.html', async p => {
    await p.clickOn('#area'); await p.type('This is skool and a wierdo zorbly thing. '); await sleep(1300); const n = (await p.drawn()).filter(e => e.tag === 'i').length; assert.ok(n >= 2, String(n)); await p.hover('i', 0); await p.wait('card'); await p.click('button', '忽略'); await lines(p, n - 1); await p.type('Skool good. '); await sleep(1500); assert.equal((await p.drawn()).filter(e => e.tag === 'i').length, n - 1);
  });
  await test('Chinese input: nothing happens before the text is committed', 'fields.html', async p => {
    await p.clickOn('#area'); b.sent.length = 0; for (const t of ['n', 'ni', 'nih', 'niha']) { await p.send('Input.imeSetComposition', { text: t, selectionStart: t.length, selectionEnd: t.length }); await sleep(150); } await sleep(500); assert.equal(b.sent.filter(m => m.type === 'check').length, 0); await p.send('Input.insertText', { text: '你好' }); await p.type(' he go home. '); await sleep(1400); await lines(p, 1); assert.match(await value(p, 'area'), /^你好 he go home/);
  });
  await test('grey completion: Tab accepts, Esc refuses, Tab stays normal otherwise', 'mail.html', async p => {
    await p.clickOn('#body'); await p.type('Dear Mr. Reed,\nThank you for your message about the invoice. If you have any questions, please do not'); await p.wait('ghost', '', 8000); const g = (await p.find('ghost')).text; await p.shot(path.join(shots, 'ghost.png')); await p.key('Tab'); await until('accepted', async () => (await value(p, 'body')).includes(g.trim().slice(0, 12))); console.log('      续写:', JSON.stringify(g)); assert.equal(await p.eval('document.activeElement.id'), 'body');
    await p.type('\nWe look forward to hearing'); await p.wait('ghost', '', 8000); await p.key('Escape'); await p.gone('ghost'); await p.key('Tab'); await sleep(100); assert.notEqual(await p.eval('document.activeElement.id'), 'body');
  });
  await test('scene from the page, rewrite with differences, next ideas', 'mail.html', async p => {
    await p.clickOn('#body'); await p.type('Hi Daniel,\nsorry we forget to pay, will do it soon. The adress is correct.'); await sleep(1400); await p.click('badge'); await p.wait('option', '自动：'); console.log('      场景:', (await p.find('option', '自动：')).text); await p.click('button', '更正式'); await p.wait('diff', '', 20000); await p.shot(path.join(shots, 'rewrite.png')); await p.click('main', '应用'); await until('applied', async () => !(await value(p, 'body')).includes('adress')); console.log('      改写:', JSON.stringify(await value(p, 'body')));
    await p.click('button', '撤销'); await until('undone', async () => (await value(p, 'body')).includes('sorry we forget')); await p.click('button', '接下来写什么'); await p.wait('idea', '', 20000); console.log('      建议:', (await p.drawn()).filter(e => e.class.includes(' idea ')).map(e => e.text).join(' | ')); await p.shot(path.join(shots, 'ideas.png'));
  });
  await test('selection bar', 'fields.html', async p => {
    await p.eval(`document.getElementById('rich').innerHTML = '<p>I am very interesting in this job.</p>'; 0`); const r = await p.place('#rich'); await p.clickAt(r.x + 60, r.y + 36); await settled(p); await p.clickAt(r.x + 60, r.y + 36, 1); await p.mouse('mousePressed', r.x + 60, r.y + 36, { button: 'left', clickCount: 3 }); await p.mouse('mouseReleased', r.x + 60, r.y + 36, { button: 'left', clickCount: 3 }); await p.wait('bar'); await p.shot(path.join(shots, 'bar.png')); await p.click('main', '修正'); await p.wait('diff', 'interested', 15000); await p.click('main', '应用'); await until('applied', async () => (await value(p, 'rich')).includes('interested'));
  });
  await test('page scripts cannot press our buttons; typing sends nothing to a cloud', 'fields.html', async p => {
    b.sent.length = 0; await p.clickOn('#area'); await p.type('She go to work by car every day. '); await sleep(1500); assert.deepEqual([...new Set(b.sent.map(m => m.type))].filter(t => !['check', 'complete'].includes(t)), []); assert.equal(await p.eval(`document.querySelector('writelark-ui').shadowRoot`), null);
  });
  await test('typing stays fast in a long text', 'fields.html', async p => {
    const text = 'The results of the experiment was compared with earlier work and discussed in detail by the group. '.repeat(100); await p.eval(`document.getElementById('area').value = ${JSON.stringify(text)}; 0`); await p.clickOn('#area'); await sleep(2500);
    await p.eval(`window.slow = []; new PerformanceObserver(l => l.getEntries().forEach(e => slow.push(Math.round(e.duration)))).observe({ type: 'longtask', buffered: false }); 0`); await p.type('We think that this is a good idea and we will try', 45); await sleep(300); const slow = await p.eval('slow'); console.log('      超过 50 毫秒的任务:', JSON.stringify(slow)); assert.ok(slow.every(x => x < 120), JSON.stringify(slow));
  });
  await test('drawn documents: a button instead of underlines', 'fields.html', async p => {
    await sleep(500); assert.ok(!await p.find('grab')); const pages = path.join(import.meta.dirname, 'pages'), d = await b.openAs('docs.google.com', 'document/d/1/fields.html', pages).catch(() => null); assert.ok(d); await d.wait('grab');
    await d.eval(`document.querySelectorAll('writelark-ui').forEach(e => e.click()); 0`); b.sent.length = 0; await sleep(300); assert.equal(b.sent.filter(m => m.type === 'grab').length, 0); await d.click('grab'); await d.wait('say', 'Ctrl+A'); assert.equal(b.sent.filter(m => m.type === 'grab').length, 1); await d.shot(path.join(shots, 'grab.png'));
  });
  await test('program closed: quiet, and back when it returns', 'fields.html', async p => {
    b.hosts.down = true; b.hosts.kill(); await sleep(200); await p.clickOn('#area'); await p.type('He go home. '); await sleep(1200); assert.equal((await p.drawn()).filter(e => e.tag === 'i').length, 0); b.hosts.down = false; await sleep(4000); await p.type('Yes. '); await until('back', async () => (await p.drawn()).some(e => e.tag === 'i'), 9000);
  });
} finally { clearTimeout(watch); await b.stop(); site.close(); }
console.log(results.filter(r => r[0] === 'ok  ').length + '/' + results.length); process.exit(results.some(r => r[0] === 'FAIL') ? 1 : 0);
