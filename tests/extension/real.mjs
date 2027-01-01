// The extension in the real editors that web sites are built on, on their makers' public example pages. Types, waits for underlines, accepts a
// correction, and looks whether the editor itself kept it. Needs the internet, so it is not part of e2e.
// python <chrome_profile.py> run -- node tests/extension/real.mjs <data folder of a running trial copy> [part of a name]
import path from 'node:path';
import { Browser, sleep, startSite, until } from './lib.mjs';
const data = path.resolve(process.argv[2]), only = process.argv[3] ?? '', b = await Browser.start(data, { online: true }), site = await startSite();
const EDITORS = [
  ['Lexical (Facebook, WhatsApp)', 'https://playground.lexical.dev/?emptyEditor=true', '[data-lexical-editor]'],
  ['ProseMirror (many document sites)', 'https://prosemirror.net/examples/basic/', '.ProseMirror'],
  ['Slate', 'https://www.slatejs.org/examples/richtext', '[data-slate-editor]'],
  ['Quill', 'https://v1.quilljs.com/standalone/full/', '.ql-editor'],
  ['Draft.js', 'https://draftjs.org/', '.public-DraftEditor-content'],
  ['CKEditor 5', site.url('ck.html'), '.ck-editor__editable'],
  ['TinyMCE (in a frame)', site.url('tiny.html'), 'body', 'iframe'],
  ['Trix (Basecamp, HEY)', 'https://trix-editor.org/', 'trix-editor'],
  ['BlockNote (Notion-like)', 'https://www.blocknotejs.org/examples/basic/minimal', '.ProseMirror'],
];
setTimeout(() => { console.log('FAIL  longer than 110 s'); b.stop().finally(() => process.exit(1)); }, 110_000);
for (const [name, url, css, frame] of EDITORS.filter((_, k) => !process.argv[4] || k % 2 === +process.argv[4])) {
  if (!name.toLowerCase().includes(only.toLowerCase())) continue; const t = Date.now(); let p, step = 'open'; const root = (frame ? `document.querySelector('${frame}')?.contentDocument?.` : 'document.') + `querySelector(${JSON.stringify(css)})`;
  const text = () => p.eval(`${root}?.innerText ?? ''`);
  try {
    p = await b.open(url); step = 'editor on the page'; await until(step, () => p.eval(`!!${root}?.isContentEditable`), 12000); await sleep(600);
    await p.eval(`(${frame ? `document.querySelector('${frame}')` : root}).scrollIntoView({ block: 'center' }); 0`); await sleep(200); step = 'type'; await p.eval(`${root}.editor?.loadHTML?.(''); 0`); await p.clickOn(frame ?? css); await p.key('a', 2); await p.key('Backspace'); await p.type('I recieve your letter yesterday.'); await until(step, async () => (await text()).includes('recieve'));
    step = 'underline'; await until(step, async () => (await p.drawn()).some(e => e.tag === 'i'), 6000); await sleep(1300); step = 'card'; await p.hover('i', 0); await p.wait('card'); step = 'accept'; await p.click('fix'); await until(step, async () => !(await text()).includes('recieve'), 4000);
    step = 'editor keeps it'; await sleep(400); await p.type(' Thanks.'); await sleep(500); const now = (await text()).trim(); if (!/received? your letter/.test(now) || !now.includes('Thanks')) throw new Error(JSON.stringify(now.slice(0, 120)));
    step = 'undo'; for (let k = 0; k < 12 && !(await text()).includes('recieve'); k++) { await p.key('z', 2); await sleep(60); } const undone = (await text()).includes('recieve');
    step = 'correct all'; await p.key('a', 2); await p.key('Backspace'); await p.type('She recieve it. He have two brother in London.'); await until(step, async () => (await p.drawn()).filter(e => e.tag === 'i').length >= 2, 6000); await sleep(1300); await p.click('badge'); await p.wait('panel'); await p.click('main', '一键修正');
    await until(step, async () => { const t = await text(); return !/recieve|have/.test(t); }, 6000); await sleep(400); await p.type(' Bye.'); await sleep(400); const all = (await text()).trim(); if (!/Bye\.$/.test(all) || /recieve/.test(all)) throw new Error(JSON.stringify(all.slice(0, 120)));
    console.log('ok   ', name, ((Date.now() - t) / 1000).toFixed(1) + ' s', undone ? '' : '(undo did not bring the old word back)');
  } catch (e) { console.log('FAIL ', name, 'at:', step, '-', String(e.message).slice(0, 200)); await p?.shot(path.join(data, 'shots', 'real-' + name.slice(0, 5).trim() + '.png')).catch(() => {}); }
}
await b.stop(); process.exit(0);
