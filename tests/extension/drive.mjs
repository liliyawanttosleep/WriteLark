// One browser session for a person or an agent: node drive.mjs <data folder> <steps.json>, through chrome_profile.py run (see tools/browse.sh).
// steps.json: a list of steps, done in order; the outcome of each is printed. Coordinates are never needed.
//   {"open":"mail.html","host":"mail.google.com"}   a page of tests/extension/pages or of <data>/pages; host is optional and only a name
//   {"focus":"#body"}                click into a field            {"type":"Hello","pause":60}   type like a person; \n = Enter
//   {"paste":"long text"}            insert at once                {"key":"Tab"}  {"key":"z","ctrl":true}  {"key":".","ctrl":true}
//   {"hover":"recieve"}              move to the underline of a word and wait for the card     {"hover":0}  the n-th underline
//   {"click":"更正式"}               click a button, card line or label drawn by WriteLark that contains the text   {"click":"改为","n":1}
//   {"select":"some words"}          select these words in the focused field with the keyboard  {"wait":800}
//   {"see":true}                     what WriteLark shows now       {"text":"#body"}  what is in the field        {"shot":"a.png"}   into <data>/shots
//   {"sent":true}                what the extension asked the program since the last "sent"
//   {"clickPage":"#send"}  {"eval":"document.title"}
import fs from 'node:fs'; import path from 'node:path'; import { Browser, sleep, startSite, until } from './lib.mjs';
const data = path.resolve(process.argv[2]), steps = JSON.parse(fs.readFileSync(process.argv[3], 'utf8')); const own = path.join(data, 'pages'), all = path.join(data, 'site'); fs.rmSync(all, { recursive: true, force: true }); fs.cpSync(path.join(import.meta.dirname, 'pages'), all, { recursive: true }); if (fs.existsSync(own)) fs.cpSync(own, all, { recursive: true });
const site = await startSite(all), b = await Browser.start(data, { width: 1280, height: 860 }); let page, failed = 0; const FIELD = `(() => { let e = document.activeElement; while (e?.shadowRoot?.activeElement) e = e.shadowRoot.activeElement; return e; })()`;
const see = async () => { const d = await page.drawn(), marks = d.filter(e => e.tag === 'i').map(e => e.class.trim()), seen = new Set(), out = []; for (const e of d) { if (['i', 'svg', 'path'].includes(e.tag) || !e.text || !(e.tag === 'button' || /card|badge|panel|ghost|bar|note|title|why|gloss/.test(e.class))) continue; const line = `${e.tag}${e.class.trim() ? '.' + e.class.trim().split(' ').join('.') : ''}: ${e.text.slice(0, 700)}`; if (!seen.has(line)) { seen.add(line); out.push(line); } } return `underlines ${marks.length} [${marks.join(', ')}]\n    ` + out.join('\n    '); };
const run = async s => {
  if (s.open) { page = s.host ? await b.openAs(s.host, s.open, all) : await b.open(site.url(s.open)); return page.eval('document.title'); }
  if (s.focus) return page.clickOn(s.focus); if (s.clickPage) return page.clickOn(s.clickPage);
  if (s.type !== undefined) { const t = Date.now(); await page.type(s.type, s.pause ?? 45); return `${s.type.length} keys in ${Date.now() - t} ms`; }
  if (s.paste !== undefined) return page.send('Input.insertText', { text: s.paste }).then(() => {});
  if (s.key) return page.key(s.key, (s.ctrl ? 2 : 0) + (s.shift ? 8 : 0) + (s.alt ? 1 : 0)); if (s.wait) return sleep(s.wait);
  if (s.hover !== undefined) {
    if (typeof s.hover === 'number') await page.hover('i', s.hover);
    else { const n = (await until('underlines', async () => { const l = (await page.drawn()).filter(e => e.tag === 'i'); return l.length && l; }, 6000)).length; let hit = false; for (let k = 0; k < n && !hit; k++) { await page.hover('i', k); await sleep(260); hit = !!await page.find('card', s.hover); } if (!hit) throw new Error('no underline whose card mentions ' + s.hover); }
    await page.wait('card', '', 4000); return (await page.find('card')).text; }
  if (s.click !== undefined) { const hits = await until(`something to click with "${s.click}"`, async () => { const l = (await page.drawn()).filter(e => e.text.includes(s.click) || (e.attributes.title ?? e.attributes['aria-label'] ?? '').includes(s.click)), best = l.filter(e => e.tag === 'button' || /fix|badge|chip/.test(e.class)); return (best.length ? best : l.slice(-1)).length > (s.n ?? 0) && (best.length ? best : l.slice(-1)); }, s.timeout ?? 6000), e = hits[s.n ?? 0], r = await page.box(e); await page.clickAt(r.x + r.w / 2, r.y + r.h / 2); return `clicked ${e.tag} "${e.text.slice(0, 80)}"`; }
  if (s.select) { const r = await page.eval(`(() => { const e = ${FIELD}, w = ${JSON.stringify(s.select)}; if ('selectionStart' in e) { const k = e.value.indexOf(w); if (k < 0) return null; e.setSelectionRange(k, k); return true; } const t = document.createTreeWalker(e, 4); for (let n; n = t.nextNode();) { const k = n.data.indexOf(w); if (k >= 0) { getSelection().collapse(n, k); return true; } } return null; })()`); if (!r) throw new Error('words not found (they must be within one text run)'); for (let k = 0; k < s.select.length; k++) await page.key('ArrowRight', 8); await page.key('Shift'); return page.eval('String(getSelection())'); }
  if (s.sent) { const l = b.sent.splice(0); return l.map(m => `${m.type} ${JSON.stringify(m).slice(0, 160)}`).join('\n    '); }
  if (s.see) return see(); if (s.text) return page.eval(`(e => e.value ?? e.innerText)(document.querySelector(${JSON.stringify(s.text)}))`); if (s.eval) return page.eval(s.eval);
  if (s.shot) { const f = path.join(data, 'shots', path.basename(s.shot)); await page.shot(f); return f; } throw new Error('unknown step');
};
try { for (const s of steps) { const t = Date.now(); try { const r = await run(s); console.log(`ok   ${JSON.stringify(s).slice(0, 110)}  ${Date.now() - t} ms${r === undefined || r === null ? '' : '\n    ' + (typeof r === 'string' ? r : JSON.stringify(r))}`); } catch (e) { failed++; console.log(`FAIL ${JSON.stringify(s).slice(0, 110)}  ${e.message}`); if (s.must) break; } } if (b.errors.length) console.log('page errors:', b.errors); }
finally { await b.stop(); site.close(); } process.exit(failed ? 1 : 0);
