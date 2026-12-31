const $ = id => document.getElementById(id), ask = m => chrome.runtime.sendMessage(m); let context = {}, state;
async function load(wake) {
  const [tab] = await chrome.tabs.query({ active: true, currentWindow: true }); try { const u = new URL(tab.url); context = { host: u.host + u.pathname, title: tab.title }; } catch { }
  const r = await ask({ type: 'hello', context, wake });
  if (!r?.ok) { $('on').hidden = true; $('say').textContent = r?.error === 'app_not_installed' ? '还没有找到文雀程序。请先下载并运行一次 WriteLark.exe。' : '文雀程序没有运行。'; $('open').hidden = r?.error === 'app_not_installed'; return; }
  show(r.data);
}
function show(s) {
  state = s; $('on').hidden = false; $('say').textContent = s.paused ? '已暂停' : s.model === 'ready' ? '已连接，本地模型就绪' : s.model === 'loading' ? '已连接，本地模型加载中' : s.model === 'notInstalled' ? '已连接，未安装本地模型（只做基础检查）' : '已连接'; $('here').checked = !s.offHere; $('run').checked = !s.paused; $('here').disabled = !context.host;
  $('mode').replaceChildren(new Option('自动判断场景', ''), ...s.modes.map(m => new Option(m.name, m.id))); $('mode').value = s.mode ?? ''; const level = s.level ?? s.modes.find(m => m.id === s.mode)?.level; $('level').value = level ?? 50; $('value').textContent = level ?? '自动'; $('note').textContent = s.lockedHere ? '只对这个网站生效' : s.mode || s.level != null ? '你在程序里选择的，对全部网站生效；在这里改只影响这个网站' : '按网站和内容自动判断';
}
const tone = (mode, level) => ask({ type: 'tone', here: true, mode, level, context }).then(r => r.ok && show(r.data));
$('here').onchange = () => ask({ type: 'off', off: !$('here').checked, context }).then(r => r.ok && show(r.data)); $('run').onchange = () => ask({ type: 'pause', on: !$('run').checked, context }).then(r => r.ok && show(r.data));
$('mode').onchange = () => tone($('mode').value || null, null); $('level').onchange = () => tone(state.mode, +$('level').value); $('level').oninput = () => { $('value').textContent = $('level').value; };
$('open').onclick = async () => { $('say').textContent = '正在启动…'; await ask({ type: 'show', wake: true }); load(true); }; load(false);
