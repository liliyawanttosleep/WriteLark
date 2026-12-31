// Pictures of the popup, dark theme and narrow windows: node shots.mjs <data folder>, through chrome_profile.py run.
import path from 'node:path'; import { Browser, sleep, startSite } from './lib.mjs';
const data = path.resolve(process.argv[2]), out = path.join(data, 'shots'), site = await startSite(), b = await Browser.start(data, { dark: true, width: 1100 });
try {
  const m = await b.open(site.url('mail.html')); await m.clickOn('#body'); await m.type('Dear Daniel, I recieved you message.'); await sleep(1300); await m.hover('spelling'); await m.wait('card'); await m.shot(path.join(out, 'dark-card.png')); await m.key('Escape'); await m.click('badge'); await m.wait('panel'); await m.click('button', '整体建议'); await m.wait('notes', '', 20000).catch(() => {}); await sleep(200); await m.shot(path.join(out, 'dark-panel.png'));
  const p = await b.open('chrome-extension://iinioobofemhejoidohhocenaibejapf/popup.html'); await sleep(600); await p.shot(path.join(out, 'popup.png')); console.log(b.errors);
} finally { await b.stop(); site.close(); }
