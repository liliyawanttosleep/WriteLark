// Underlines, correction card, grey completion text and the small panel. Everything is drawn in a closed shadow tree on top of
// the page; the page's own content only changes when the user accepts something.
'use strict';
(() => {
  if (WL.started || !/^(?:https?|about|blob|data):/.test(location.protocol)) return; WL.started = true;
  const T = WL.text, el = (tag, props = {}, ...kids) => { const { style, on, attrs, ...rest } = props, e = Object.assign(document.createElement(tag), rest); if (style) Object.assign(e.style, style); for (const [k, v] of Object.entries(attrs ?? {})) e.setAttribute(k, v); for (const [k, f] of Object.entries(on ?? {})) e.addEventListener(k, f); e.append(...kids.filter(k => k != null)); return e; };
  const fill = (box, ...kids) => box.replaceChildren(...kids.filter(k => k != null));
  const ask = async m => { try { return await chrome.runtime.sendMessage(m) ?? { ok: false, error: 'gone' }; } catch { return { ok: false, error: 'gone' }; } };
  const english = s => (s.match(/[A-Za-z]/g) ?? []).length, docIds = new WeakMap();
  const KINDS = { spelling: '拼写', grammar: '语法', style: '风格' };

  // ---- which boxes
  const SECRET = /pass|pwd|card|cvv|cvc|otp|captcha|verif|token|secret|iban|ssn|login|user-?name|phone|mobile|zip|postal|search|e-?mail|url/i;
  // Documents whose text is painted or kept in the site's own model: a page script can neither read nor change them safely. They get a button instead.
  const DRAWN = /^docs\.google\.com$/.test(location.hostname) ? /^\/(?:document|presentation)\//.test(location.pathname) : /^(?:docs\.qq\.com|(?:.+\.)?kdocs\.cn|(?:.+\.)?shimo\.im)$|^(?:word|.*word-edit).*\.officeapps\.live\.com$/.test(location.hostname);
  const typingFrame = (() => { try { return /docs-texteventtarget/.test(window.frameElement?.className ?? ''); } catch { return false; } })();
  function fieldOf(node) {
    if (!(node instanceof Element) || typingFrame) return null;
    if (DRAWN && node.isContentEditable && /officeapps/.test(location.hostname)) return null;
    if (node.tagName === 'TEXTAREA') return node.readOnly || node.disabled || node.closest('.CodeMirror, .monaco-editor, .ace_editor') || node.offsetWidth < 120 || node.offsetHeight < 18 || SECRET.test(node.name + ' ' + node.autocomplete) && /pass|card|otp|code/i.test(node.name + node.autocomplete) ? null : node;
    if (node.tagName === 'INPUT') return (node.type !== 'text') || node.readOnly || node.disabled || node.offsetWidth < 200 || SECRET.test([node.name, node.id, node.autocomplete, node.placeholder, node.getAttribute('aria-label'), node.getAttribute('role')].join(' ')) || node.getAttribute('role') === 'combobox' ? null : node;
    if (!node.isContentEditable) return null;
    let host = node; while (host.parentElement?.isContentEditable) host = host.parentElement;
    if (host === document.body && document.designMode !== 'on' && !host.isContentEditable) return null;
    // Source code is not prose. Overleaf is the exception.
    if (host.closest('.monaco-editor, .ace_editor, .CodeMirror') || host.closest('.cm-editor') && !/overleaf\./.test(location.hostname)) return null;
    return host.offsetWidth < 80 ? null : host;
  }

  // ---- drawing surface
  let shadow, host, layer, mirror, ghostBox, badge, card, panel, bar;
  function surface(field) {
    const home = field.closest?.('dialog[open], [popover]:popover-open') ?? document.fullscreenElement ?? document.documentElement;
    if (!host) {
      host = el('writelark-ui', { attrs: { 'aria-live': 'off' }, style: { all: 'initial', position: 'fixed', inset: '0', width: '0', height: '0', zIndex: '2147483646', pointerEvents: 'none' } }); shadow = host.attachShadow({ mode: 'closed' });
      layer = el('div', { className: 'layer' }); mirror = el('div', { className: 'mirror' }); ghostBox = el('div', { className: 'ghost', hidden: true });
      badge = el('button', { className: 'badge', hidden: true, attrs: { 'aria-label': '文雀' }, on: { click: e => e.isTrusted && togglePanel() } });
      card = el('div', { className: 'pop card', hidden: true, attrs: { role: 'dialog', 'aria-label': '修改建议' } }); panel = el('div', { className: 'pop panel', hidden: true, attrs: { role: 'dialog', 'aria-label': '文雀面板' } }); bar = el('div', { className: 'pop bar', hidden: true, attrs: { role: 'toolbar', 'aria-label': '改写选中的文字' } });
      shadow.append(el('style', { textContent: CSS }), mirror, layer, ghostBox, badge, bar, card, panel);
      // A click here must not take the caret out of the text.
      for (const p of [badge, card, panel, bar]) p.addEventListener('mousedown', e => { if (!e.target.closest('select, input')) e.preventDefault(); e.stopPropagation(); });
      for (const t of ['mouseup', 'click', 'pointerdown', 'pointerup', 'keydown', 'keyup', 'input', 'focusin', 'wheel']) host.addEventListener(t, e => e.stopPropagation());
      card.addEventListener('mouseenter', () => clearTimeout(leaveTimer)); card.addEventListener('mouseleave', leaveSoon);
    }
    if (host.parentNode !== home) home.append(host);
  }

  // ---- the field in use
  let field = null, doc = null, issues = [], result = null, state = null, seq = 0, typedAt = 0, composing = false, off = false, ghost = '', ghostAt = -1, batch = null, wasSpell = null;
  let checkTimer, ghostTimer, hoverTimer, leaveTimer, barTimer, drawFrame, watchTimer, places = [], open = null, byKey = false, nearby = '', clips = [], sizes, edits = null, editTimer = 0, keyAt = 0;

  function attach(f) {
    if (f === field) return; detach(); field = f; surface(f); issues = []; result = null; doc = T.read(f); nearby = around(f); off = false;
    if (!docIds.has(f)) docIds.set(f, location.host + location.pathname + '#' + Math.random().toString(36).slice(2));
    clips = []; for (let p = f.parentElement; p && p !== document.documentElement; p = p.parentElement) if (getComputedStyle(p).overflow !== 'visible') clips.push(p);
    wasSpell = f.getAttribute('spellcheck');
    sizes = new ResizeObserver(draw); sizes.observe(f);
    // CKEditor and others change their text themselves and send no input event.
    if (!T.isInput(f)) { edits = new MutationObserver(() => { if (!editTimer) editTimer = setTimeout(() => { editTimer = 0; if (field !== f || busy || composing || !f.isConnected || T.read(f).text === doc.text) return; if (Date.now() - keyAt < 400) typedAt = Date.now(); changed(); }, 40); }); edits.observe(f, { childList: true, characterData: true, subtree: true }); }
    watchTimer = setInterval(moved, 400); schedule(60);
  }
  function detach() {
    if (!field) return; if (wasSpell === null) field.removeAttribute('spellcheck'); else field.setAttribute('spellcheck', wasSpell);
    sizes?.disconnect(); edits?.disconnect(); edits = null; clearTimeout(editTimer); editTimer = 0; clearInterval(watchTimer); for (const t of [checkTimer, ghostTimer, hoverTimer, barTimer]) clearTimeout(t); seq++; field = null; doc = null; issues = []; places = []; ghost = ''; batch = null;
    closeCard(); bar.hidden = panel.hidden = badge.hidden = ghostBox.hidden = true; layer.replaceChildren(); host.remove();
  }
  let lastBox = '';
  function moved() { if (!field.isConnected || !field.offsetWidth) return detach(); const r = field.getBoundingClientRect(), k = [r.x, r.y, r.width, r.height, field.scrollTop].join(); if (k !== lastBox) { lastBox = k; draw(); } else if (T.isInput(field) && field.value !== doc.text) changed(); }

  // Words around the box (the message being answered). Used on this computer to guess the scene.
  function around(f) {
    let p = f; for (let k = 0; k < 9 && p.parentElement && p.parentElement !== document.documentElement; k++) { p = p.parentElement; if ((p.textContent?.length ?? 0) > (f.textContent?.length ?? 0) + 400) break; }
    const w = document.createTreeWalker(p, NodeFilter.SHOW_TEXT, n => f.contains(n) || !n.data.trim() || /^(?:SCRIPT|STYLE|NOSCRIPT|TEXTAREA)$/.test(n.parentElement?.tagName) ? NodeFilter.FILTER_REJECT : NodeFilter.FILTER_ACCEPT);
    let s = ''; while (w.nextNode() && s.length < 2500) s += w.currentNode.data.trim() + '\n'; return s;
  }
  const context = () => ({ host: location.host + location.pathname.slice(0, 80), title: document.title.slice(0, 200), nearby, docId: docIds.get(field), caret: Math.max(0, T.caret(field, doc)) });

  // ---- checking
  let pending = false;
  // An empty answer box below a message: there is nothing to check, but something to suggest.
  const waiting = () => !!field && !doc?.text.trim() && field.tagName !== 'INPUT' && english(nearby) >= 40;
  function schedule(ms = 320) { clearTimeout(checkTimer); checkTimer = setTimeout(check, ms); }
  function changed() {
    const old = doc.text; doc = T.read(field); const text = doc.text; if (old === text) { draw(); return; }
    let a = 0; const max = Math.min(old.length, text.length); while (a < max && old[a] === text[a]) a++;
    let b = 0; while (b < max - a && old[old.length - 1 - b] === text[text.length - 1 - b]) b++;
    const end = old.length - b, shift = text.length - old.length; const cut = (l, m) => /[\p{L}\p{N}]/u.test(l ?? '') && /[\p{L}\p{N}]/u.test(m ?? '');
    // "answer" that became "answers" is another word, although the change came after its last letter.
    issues = issues.filter(i => i.start + i.length <= a && !(i.length && i.start + i.length === a && cut(text[a - 1], text[a])) || i.start >= end && !(i.length && i.start === end && cut(text[i.start + shift - 1], text[i.start + shift]))).map(i => i.start >= end ? { ...i, start: i.start + shift } : i);
    const added = shift > 0 && end === a ? text.slice(a, a + shift) : '';
    if (ghost && added && a === ghostAt && ghost.startsWith(added)) { ghostAt += added.length; ghost = ghost.slice(added.length); } else ghost = '';
    if (!busy) closeCard(); bar.hidden = true; draw(); pending = english(text) > 1; schedule(); clearTimeout(ghostTimer); if (!ghost) ghostTimer = setTimeout(complete, 420);
  }
  async function check() {
    if (!field || composing) return; const f = field, text = doc.text, my = ++seq;
    if (english(text) < 2) { issues = []; result = null; pending = false; if (waiting()) { const r = await ask({ type: 'check', text: '', deep: false, context: context() }); if (my !== seq || f !== field) return; if (r.ok) { state = r.data.state; off = !!r.data.off; result = off ? null : r.data; } } draw(); showBadge(); return; }
    pending = true;
    for (let turn = 0; turn < 400; turn++) {
      const r = await ask({ type: 'check', text, deep: turn > 0, context: context() });
      if (my !== seq || f !== field) return;
      if (!r.ok) { if (r.error !== 'cancelled') { pending = false; issues = []; result = null; state = null; badge.hidden = true; draw(); schedule(6000); } return; }
      state = r.data.state; off = !!r.data.off; if (off) { pending = false; issues = []; result = null; ghost = ''; draw(); showBadge(); return; }
      if (T.isInput(field) || !/overleaf\./.test(location.hostname)) if (field.spellcheck) field.spellcheck = false;      // otherwise two red lines under each word; put back in detach
      const d = r.data, more = d.more, keep = more || d.deepReady && turn === 0;
      // The quick look must not make findings of the thorough one flicker.
      issues = keep ? keepKnown(d.issues, text).sort((x, y) => x.start - y.start) : d.issues;
      result = d; if (open && !card.hidden) { const i = issues.find(i => i.start === open.start && i.original === open.original); if (i && i.fixes[0]?.text !== open.fixes[0]?.text) { paint(); openCard(i, byKey); } } draw(); showBadge(); if (working && shown && T.read(field).text.substr(shown.start, shown.text.length) !== shown.text) working = false; if (!panel.hidden && !working) listIssues();
      if (!d.more && (turn > 0 || !d.deepReady)) break;
    }
    pending = false; setTimeout(draw, Math.max(0, 1250 - (Date.now() - typedAt)));
  }

  // ---- places on screen
  function rectOf(start, end) {
    if (!T.isInput(field)) return T.range(doc, start, end);
    if (mirror.textContent !== doc.text + '\u200b') mirror.textContent = doc.text + '\u200b';
    const n = mirror.firstChild, r = document.createRange(); r.setStart(n, Math.min(start, n.length)); r.setEnd(n, Math.min(end, n.length)); return r;
  }
  const COPY = ['fontFamily', 'fontSize', 'fontWeight', 'fontStyle', 'fontVariant', 'fontStretch', 'letterSpacing', 'wordSpacing', 'lineHeight', 'textIndent', 'textTransform', 'textAlign', 'tabSize', 'direction', 'paddingTop', 'paddingLeft', 'paddingRight', 'paddingBottom', 'fontKerning', 'fontFeatureSettings'];
  function layMirror() {
    const c = getComputedStyle(field), r = field.getBoundingClientRect(), one = field.tagName === 'INPUT', s = mirror.style; for (const k of COPY) s[k] = c[k];
    s.left = r.left + field.clientLeft - field.scrollLeft + 'px'; s.top = r.top + field.clientTop - field.scrollTop + 'px'; s.width = one ? 'max-content' : field.clientWidth + 'px'; s.whiteSpace = one ? 'pre' : 'pre-wrap'; s.overflowWrap = 'break-word';
    if (one) { s.lineHeight = field.clientHeight - parseFloat(c.paddingTop) - parseFloat(c.paddingBottom) + 'px'; }
  }
  function visibleBox() {
    let { left, top, right, bottom } = field.getBoundingClientRect(); left = Math.max(left, 0); top = Math.max(top, 0); right = Math.min(right, innerWidth); bottom = Math.min(bottom, innerHeight);
    for (const c of clips) { const r = c.getBoundingClientRect(); left = Math.max(left, r.left); top = Math.max(top, r.top); right = Math.min(right, r.right); bottom = Math.min(bottom, r.bottom); }
    return { left, top, right, bottom };
  }
  function draw() { if (!drawFrame) drawFrame = requestAnimationFrame(() => { drawFrame = 0; if (field) paint(); }); }
  function paint() {
    if (!field.isConnected) return detach();
    if (T.isInput(field)) layMirror(); const box = visibleBox(), lines = []; places = []; const at = Date.now() - typedAt < 1200 ? T.caret(field, doc) : -1;
    for (const i of issues) {
      if (at >= i.start && at <= i.start + i.length) continue;            // still typing this word
      const r = rectOf(i.start, Math.max(i.start + i.length, i.start + 1)); if (!r) continue; const rects = [...r.getClientRects()].filter(q => q.width > 0 && q.bottom > box.top + 2 && q.top < box.bottom - 2 && q.right > box.left && q.left < box.right);
      if (!rects.length) { if (r.getBoundingClientRect().top > innerHeight + 400) break; continue; }
      places.push({ issue: i, rects }); for (const q of rects) { const l = Math.max(q.left, box.left), w = Math.min(q.right, box.right) - l; lines.push(el('i', { className: i.kind, style: { left: l + 'px', top: Math.min(q.bottom - 2, box.bottom - 3) + 'px', width: Math.max(w, 4) + 'px' } })); }
    }
    layer.replaceChildren(...lines); paintGhost(box); placeBadge(box); if (open && !card.hidden) { const p = places.find(p => p.issue.start === open.start); if (p) placeAt(card, p.rects[0]); else closeCard(); }
  }
  function caretRect(at) { let r = rectOf(at, at)?.getClientRects()[0]; if (!r && at > 0) { const q = rectOf(at - 1, at)?.getClientRects(); const l = q?.[q.length - 1]; if (l) r = { left: l.right, right: l.right, top: l.top, bottom: l.bottom, height: l.height }; } return r; }
  function paintGhost(box) {
    const r = ghost && T.caret(field, doc) === ghostAt ? caretRect(ghostAt) : null; if (!r || r.top < box.top - 2 || r.bottom > box.bottom + 4) { ghostBox.hidden = true; return; }
    const from = T.isInput(field) ? field : (rectOf(Math.max(0, ghostAt - 1), ghostAt)?.startContainer.parentElement ?? field), c = getComputedStyle(from), f = getComputedStyle(field), s = ghostBox.style, b = field.getBoundingClientRect(), left = b.left + parseFloat(f.paddingLeft) + field.clientLeft, right = b.right - parseFloat(f.paddingRight);
    for (const k of ['fontFamily', 'fontSize', 'fontWeight', 'fontStyle', 'letterSpacing']) s[k] = c[k]; const lh = parseFloat(c.lineHeight) || r.height;
    const one = field.tagName === 'INPUT'; s.lineHeight = lh + 'px'; s.left = left + 'px'; s.top = r.top - (lh - r.height) / 2 + 'px'; s.width = one ? 'max-content' : right - left + 'px'; s.whiteSpace = one ? 'pre' : 'pre-wrap'; s.textIndent = r.left - left + 'px'; s.color = c.color; ghostBox.textContent = ghost; ghostBox.hidden = false;
  }
  function placeAt(box, r, above = false) {
    box.hidden = false; const w = box.offsetWidth, h = box.offsetHeight, x = Math.max(6, Math.min(r.left - 6, innerWidth - w - 6)); let y = above ? r.top - h - 8 : r.bottom + 6; if (!above && y + h > innerHeight - 4 && r.top - h - 6 > 0) y = r.top - h - 6; if (above && y < 4) y = r.bottom + 8;
    box.style.left = x + 'px'; box.style.top = Math.max(4, Math.min(y, innerHeight - h - 4)) + 'px';
  }
  function placeBadge(box) {
    if (badge.hidden) return; const other = document.querySelector('grammarly-extension, grammarly-desktop-integration, [data-grammarly-part]') ? 34 : 0, small = box.bottom - box.top < 44;
    badge.style.left = box.right - 30 - other + 'px'; badge.style.top = (small ? (box.top + box.bottom) / 2 - 11 : box.bottom - 28) + 'px'; if (box.right - box.left < 90 || box.bottom - box.top < 16) badge.style.left = '-99px';
  }
  function showBadge() {
    const idle = waiting(); badge.hidden = !state || off || !idle && english(doc?.text ?? '') < 6; const n = issues.length; badge.textContent = n ? (n > 99 ? '99+' : n) : ''; badge.className = 'badge ' + (n ? 'has' : idle ? 'idea' : 'fine');
    const t = result?.tone; badge.title = t ? `${t.auto ? '自动：' : ''}${result.toneName} · ${t.mode === 'academic' ? '学术浓度' : '正式度'} ${t.level}\n${n ? n + ' 处建议，点开查看' : idle ? '点开看看可以怎么回复' : '暂时没有发现问题，点开可以改写'}` : '文雀'; if (window === top) ask({ badge: n }); draw();
  }

  // ---- card
  let busy = false;
  const btn = (text, act, cls = '', title = '') => el('button', { textContent: text, className: cls, title, on: { click: e => e.isTrusted && act(e) } });
  function openCard(i, key = false) {
    const p = places.find(p => p.issue === i || p.issue.start === i.start); if (!p) return; open = i; byKey = key; clearTimeout(leaveTimer); const n = issues.indexOf(i) + 1, old = i.original.trim();
    fill(card, el('div', { className: 'head' }, el('b', { className: 'dot ' + i.kind }), KINDS[i.kind], el('span', { textContent: issues.length > 1 && n ? `${n} / ${issues.length}` : '' })),
      ...i.fixes.slice(0, 3).map((f, k) => { const b = btn('', () => accept(i, f), 'fix' + (k ? '' : ' first')); b.setAttribute('aria-label', '改为 ' + (f.text.trim() || '删除')); b.append(el('div', {}, ...(k || !old || old.length > 40 ? [] : [el('s', { textContent: old }), ' → ']), el('strong', { textContent: f.text.trim() || '删除' })), ...(f.gloss ? [el('small', { textContent: f.gloss })] : [])); return b; }),
      ...(i.why && i.why !== '拼写错误' ? [el('p', { textContent: i.why })] : []),
      el('div', { className: 'foot' }, btn('忽略', () => { ask({ type: 'ignore', original: i.original, rule: i.rule, spelling: i.kind === 'spelling', context: context() }); forget(x => x.original.toLowerCase() === i.original.toLowerCase() && (i.kind === 'spelling' || x.rule === i.rule), i.start); }, '', '在这篇文字里不再提示'), i.kind === 'spelling' ? btn('加入词典', () => { ask({ type: 'learn', word: i.original }); forget(x => x.original.toLowerCase() === i.original.toLowerCase(), i.start); }, '', '以后都不再提示这个词') : null));
    placeAt(card, p.rects[0]);
  }
  function closeCard() { if (!card) return; card.hidden = true; open = null; byKey = false; clearTimeout(hoverTimer); }
  function leaveSoon() { clearTimeout(leaveTimer); leaveTimer = setTimeout(() => { if (!byKey) closeCard(); }, 320); }
  function forget(gone, from) { issues = issues.filter(i => !gone(i)); showBadge(); paint(); nextCard(from); if (!panel.hidden && !working) listIssues(); }
  function nextCard(from) { const i = issues.find(i => i.start >= from && places.some(p => p.issue === i)) ?? null; if (i) openCard(i, byKey); else closeCard(); }
  async function accept(i, f) {
    const key = byKey; doc = T.read(field); if (doc.text.substr(i.start, i.length) !== i.original) { closeCard(); schedule(0); return; }
    const c = T.caret(field, doc), e = { start: i.start, length: i.length, text: f.text }; busy = true; await T.replace(field, i.start, i.start + i.length, f.text); if (c >= 0) await T.setCaret(field, T.moved(c, [e])); changed(); busy = false; issues = issues.filter(x => x !== i); paint(); byKey = key; nextCard(i.start); showBadge(); if (!panel.hidden && !working) listIssues();
  }
  // The quick look must not replace what the thorough one knows ("eated" was "ate" and does not become "eater" for a second).
  function keepKnown(quick, text) {
    const over = (a, b) => a.start < b.start + b.length && b.start < a.start + a.length || a.start === b.start;
    const stay = issues.filter(o => text.substr(o.start, o.length) === o.original && (o.source === 'model' && !quick.some(q => q.source === 'rules' && over(o, q)) || quick.some(q => q.start === o.start && q.original === o.original)));
    return [...stay, ...quick.filter(q => !stay.some(o => over(q, o)))];
  }
  let applying = false;
  async function apply(edits, end) { if (applying || !edits.length) return; applying = true; issues = issues.filter(i => !edits.some(e => e.start === i.start && e.length === i.length)); try { await replaceIn(edits, end); } finally { applying = false; } }
  async function replaceIn(edits, end) { doc = T.read(field); const c = end ?? T.caret(field, doc);   /* after a rewrite the writer goes on behind it */
    busy = true; closeCard(); batch = await T.replaceAll(field, edits); if (c >= 0) await T.setCaret(field, T.moved(c, edits)); changed(); busy = false; schedule(50); }
  async function fixAll() {
    const text = doc.text, f = field; if (pending) { schedule(0); fill(body, el('div', { className: 'title', textContent: '正在检查，马上就改…' }), el('div', { className: 'load' })); for (let n = 0; n < 150 && pending; n++) await new Promise(r => setTimeout(r, 100)); if (f !== field || doc.text !== text) return; }
    const sure = issues.filter(i => i.kind !== 'style' && !i.unsure && i.fixes.length); if (!sure.length && issues.length) { listIssues(); body.prepend(el('p', { className: 'warn', textContent: '没有必须改的错误。剩下的是风格或不确定的建议，请逐条选择。' })); return; }
    await apply(sure.map(i => ({ start: i.start, length: i.length, text: i.fixes[0].text }))); if (!working) listIssues();
  }

  // ---- panel
  let working = false, job = 0; const body = el('div', { className: 'body' });
  function togglePanel() { if (!panel.hidden) { panel.hidden = true; return; } closeCard(); bar.hidden = true; working = false; fillPanel(); }
  const GOALS = [['improve', '润色'], ['formal', '更正式'], ['natural', '更自然'], ['concise', '更简洁'], ['polite', '更礼貌'], ['academic', '学术化']];
  // The two or three rewrites that fit the scene, for the short bar.
  const barGoals = () => { const m = result?.tone?.mode, want = m === 'academic' ? ['improve', 'academic', 'concise', 'natural'] : m === 'email' || m === 'business' ? ['improve', 'polite', 'formal', 'concise'] : ['improve', 'formal', 'natural', 'concise']; return want.map(g => GOALS.find(x => x[0] === g)); };
  function fillPanel() {
    if (!state) return; const t = result?.tone, academic = t?.mode === 'academic', value = el('span', { textContent: t?.level ?? '' });
    const here = el('input', { type: 'checkbox', checked: true }); let timer;
    const set = (mode, level) => ask({ type: 'tone', here: here.checked, mode, level, context: context() }).then(r => { if (r.ok) { state = r.data; schedule(0); } });
    const mode = el('select', { attrs: { 'aria-label': '写作场景' }, on: { change: () => set(mode.value || null, null).then(() => setTimeout(fillPanel, 350)) } }, el('option', { value: '', textContent: t?.auto ? `自动：${result.toneName}` : '自动' }), ...state.modes.map(m => el('option', { value: m.id, textContent: m.name }))); mode.value = state.mode ?? '';
    const level = el('input', { type: 'range', min: 0, max: 100, value: t?.level ?? 50, attrs: { 'aria-label': academic ? '学术浓度' : '正式度' }, on: { input: () => { value.textContent = level.value; clearTimeout(timer); timer = setTimeout(() => set(state.mode, +level.value).then(() => setTimeout(fillPanel, 350)), 160); } } });
    fill(panel, el('div', { className: 'head' }, el('strong', { textContent: '文雀' }), btn('×', () => { panel.hidden = true; }, 'x', '关闭')),
      el('div', { className: 'tone' }, mode, el('label', {}, academic ? '学术浓度 ' : '正式度 ', value), level, t && !t.auto ? el('div', { className: 'fixed' }, el('small', { textContent: t.reason ? '已固定（' + t.reason + '）' : '已固定' }), btn('恢复自动', () => ask({ type: 'tone', here: !!state.lockedHere, mode: null, level: null, context: context() }).then(r => { if (r.ok) { state = r.data; schedule(0); setTimeout(fillPanel, 350); } }))) : null, el('label', { className: 'here' }, here, '只用于这个网站')),
      el('div', { className: 'acts' }, btn('一键修正', fixAll, 'main', '改正所有拼写和语法问题'), ...GOALS.map(([g, n]) => btn(n, () => rewrite(g))), btn('整体建议', review), btn('接下来写什么', nextIdeas)),
      state.cloud ? el('p', { className: 'note', textContent: `改写使用 ${state.engineName}：点击后会把${'选中的文字或全文'}发给它` }) : null, body,
      el('div', { className: 'foot' }, btn('在此网站关闭', async () => { const c = context(); await ask({ type: 'off', off: true, context: c }); schedule(0); job++; working = true; fill(body, el('div', { className: 'title', textContent: '已在此网站关闭' }), el('div', { className: 'acts' }, btn('重新打开', async () => { await ask({ type: 'off', off: false, context: c }); working = false; panel.hidden = true; schedule(0); }, 'main'))); }, '', '可在扩展图标里重新打开'), btn('打开文雀', () => ask({ type: 'show', wake: true }))));
    if (!working) listIssues(); showPanel();
  }
  function showPanel() { const box = field.getBoundingClientRect(), r = badge.hidden ? box : badge.getBoundingClientRect(); panel.hidden = false;
    // Beside the text if there is room, so that the text stays readable.
    if (innerWidth - box.right > 364) { panel.style.left = box.right + 8 + 'px'; panel.style.top = Math.max(4, Math.min(box.top, innerHeight - panel.offsetHeight - 4)) + 'px'; return; }
    placeAt(panel, { left: r.right - 350, right: r.right, top: r.top, bottom: r.bottom }, r.top > innerHeight / 2); }
  function listIssues() {
    shown = null;
    fill(body, el('div', { className: 'title', textContent: issues.length ? `${issues.length} 处建议` : '暂时没有发现问题' }), ...issues.slice(0, 40).map(i => el('div', { className: 'item' }, el('b', { className: 'dot ' + i.kind }), el('div', { className: 'what' }, ...(i.original.trim() ? [el('s', { textContent: i.original.trim().slice(0, 50) }), ' → '] : []), el('strong', { textContent: i.fixes[0] ? i.fixes[0].text.trim() || '删除' : '请检查' }), el('small', { textContent: [i.fixes[0]?.gloss, i.why === '拼写错误' && i.fixes[0]?.gloss ? '' : i.why].filter(Boolean).join('　') })), i.fixes[0] ? btn('改', () => accept(i, i.fixes[0]), 'main', '改为 ' + i.fixes[0].text) : null)),
      ...(result?.tips?.length ? [el('div', { className: 'title', textContent: '还可以注意' }), ...result.tips.map(t => el('p', { textContent: '· ' + t }))] : []),
      ...(result?.skipped?.length ? [el('p', { className: 'note', textContent: '已跳过：' + result.skipped.slice(0, 8).map(s => s.split('|').pop()).join('、') }), btn('重新提示这些', () => ask({ type: 'restore', context: context() }).then(() => schedule(0)))] : []));
  }
  const back = () => btn('返回', () => { job++; working = false; listIssues(); });
  async function run(label, message, show) {
    const my = ++job; working = true; if (panel.hidden) fillPanel(); bar.hidden = true; fill(body, el('div', { className: 'title', textContent: label }), el('div', { className: 'load' }), back()); showPanel();
    const r = await ask(message); if (my !== job) return; if (!r.ok) { fill(body, el('p', { textContent: r.message ?? (r.error === 'app_not_running' ? '文雀程序没有运行，请先打开它' : '没有成功，请再试一次') }), back()); return; } show(r.data); showPanel();
  }
  function part() { doc = T.read(field); const s = T.selected(field, doc); return s && english(doc.text.slice(...s)) > 2 ? s : [0, doc.text.length]; }
  function rewrite(goal) { const [a, b] = part(), text = doc.text.slice(a, b); if (english(text) < 3) return; run('正在改写…', { type: 'rewrite', text, goal, context: context() }, r => diff(a, text, r)); }
  function review() { const [a, b] = part(), text = doc.text.slice(a, b); if (english(text) < 3) return; run('正在通读…', { type: 'review', text, rich: !T.isInput(field), context: context() }, r => diff(a, text, r.better, r.notes)); }
  // A whole sentence: never inside a word or a sentence, and with spaces around it.
  async function insertSentence(s) {
    doc = T.read(field); const t = doc.text, c = T.caret(field, doc); let at = c >= 0 ? c : t.length;
    if (at > 0 && at < t.length && t[at] !== '\n' && !/(?:^|[.!?\n]\s*)$/.test(t.slice(0, at))) { const m = /[.!?]+(?=\s|$)|(?=\n)|$/.exec(t.slice(at)); at += m.index + m[0].length; }
    const put = (at > 0 && !/\s/.test(t[at - 1]) ? ' ' : '') + s + (at < t.length && !/\s/.test(t[at]) ? ' ' : ''); await T.replace(field, at, at, put); await T.setCaret(field, at + put.length);
  }
  function nextIdeas() {
    const c = T.caret(field, doc), at = c > 0 ? c : doc.text.length, text = doc.text.slice(0, at);
    run('正在想…', { type: 'next', text, context: context() }, r => fill(body, el('div', { className: 'title', textContent: '接下来可以写' }), ...r.ideas.map(i => el('div', { className: 'idea' }, el('div', { textContent: i.text }), el('small', { textContent: i.zh }), btn('插入', async () => { busy = true; await insertSentence(i.text); changed(); busy = false; working = false; listIssues(); }, 'main'))), r.ideas.length ? null : el('p', { textContent: '没有想到合适的句子，多写几句再试。' }), back()));
  }
  let shown = null;
  function diff(start, text, r, notes) {
    shown = { start, text };
    const list = r?.changes ?? [], on = list.map(() => true), view = el('div', { className: 'diff' });
    let clean = false; const result = () => { let s = text; [...list].map((c, k) => [c, on[k]]).reverse().forEach(([c, y]) => { if (y) s = s.slice(0, c.start) + c.text + s.slice(c.start + c.length); }); return s; };
    const swap = btn('只看改后的文字', () => { clean = !clean; swap.textContent = clean ? '显示修改之处' : '只看改后的文字'; show(); });
    const show = () => { if (clean) { view.replaceChildren(result()); return; } const out = []; let p = 0; const fold = (s, head, tail) => s.length < 260 ? s : (head ? s.slice(0, 90) : '') + ' ⋯ ' + (tail ? s.slice(-90) : ''); list.forEach((c, k) => { out.push(fold(text.slice(p, c.start), p > 0, true)); const s = el('span', { className: on[k] ? 'on' : 'off', title: on[k] ? '点一下保留原文' : '点一下采用修改', on: { click: e => { if (e.isTrusted) { on[k] = !on[k]; show(); } } } }); if (c.old) s.append(el('del', { textContent: c.old })); if (c.text) s.append(el('ins', { textContent: c.text })); out.push(s); p = c.start + c.length; }); out.push(fold(text.slice(p), true, false)); view.replaceChildren(...out); }; show();
    fill(body, ...[notes ? el('div', { className: 'notes', textContent: notes }) : null, ...(list.length ? [el('div', { className: 'title', textContent: `${list.length} 处修改 · ${r.engine}` }), el('small', { textContent: '点某处可以保留原文' + (r.engine.startsWith('本地模型') ? '。本地模型偶尔会改变意思，应用前请核对事实、日期和条件。' : '') }), r.lost?.length ? el('p', { className: 'warn', textContent: '请核对：' + r.lost.slice(0, 6).join('；') }) : null,
      el('div', { className: 'acts' }, btn('应用', async () => { doc = T.read(field); if (doc.text.substr(start, text.length) !== text) { body.prepend(el('p', { className: 'warn', textContent: '原文已经变了，请重新改写' })); return; } working = false; await apply(list.filter((_, k) => on[k]).map(c => ({ start: start + c.start, length: c.length, text: c.text })), start + text.length); done(); }, 'main'),
        btn('复制结果', () => navigator.clipboard.writeText(result())), swap, back()), view] : [el('p', { textContent: notes ? '' : issues.length ? `整体不用重写，还有 ${issues.length} 处提示可以逐条处理，点“返回”查看。` : '这段文字已经符合要求，没有需要改的地方。' }), back()])].filter(Boolean));
  }
  function done() { fill(body, el('div', { className: 'title', textContent: '已应用' }), el('p', { textContent: '不满意可以按 Ctrl+Z，或点这里。' }), el('div', { className: 'acts' }, btn('撤销', async () => { if (batch) { busy = true; const b = batch; batch = null; await T.undo(field, b); busy = false; } else { field.focus(); document.execCommand('undo'); } changed(); listIssues(); }), back())); }

  // ---- selected text: a short bar with the most used actions
  function offerBar() {
    if (!field || off || !state || !panel.hidden) return; doc = T.read(field); const s = T.selected(field, doc); if (!s || s[1] - s[0] < 6 || english(doc.text.slice(...s)) < 5 || !/\s/.test(doc.text.slice(...s).trim())) { bar.hidden = true; return; }
    if (T.isInput(field)) layMirror(); const r = rectOf(...s)?.getClientRects()[0]; if (!r) return; closeCard(); fill(bar, btn('修正', () => rewrite('fix'), 'main', '改正选中文字的语法、拼写和用词'), ...barGoals().map(([g, n]) => btn(n, () => rewrite(g)))); placeAt(bar, r, true);
  }

  // ---- grey completion text
  async function complete() {
    if (!field || composing || off || document.activeElement === null) return; if (!state) { ghostTimer = setTimeout(complete, 500); return; } if (!state.completion) return; const f = field; doc = T.read(field); const at = T.caret(field, doc), text = doc.text; if (at < 1 || at < text.length && text[at] !== '\n' || english(text) < 8) return;
    const r = await ask({ type: 'complete', before: text.slice(Math.max(0, at - 2000), at), context: context() }); if (f === field && r.ok && r.data.loading && T.read(field).text === text) { clearTimeout(ghostTimer); ghostTimer = setTimeout(complete, 1500); return; } if (f !== field || !r.ok || !r.data.text || T.read(field).text !== text || T.caret(field, doc) !== at) return; ghost = r.data.text; ghostAt = at; draw();
  }

  // ---- events
  const target = e => e.composedPath()[0];
  document.addEventListener('focusin', e => { const f = fieldOf(target(e)); if (f) attach(f); else if (field && target(e) !== host) detach(); }, true);
  document.addEventListener('mousedown', e => { if (field && e.target !== host && !field.contains(target(e)) && field !== target(e)) { panel.hidden = true; closeCard(); } if (bar && e.target !== host) bar.hidden = true; if (!field) { const f = fieldOf(target(e)); if (f && document.activeElement === f) attach(f); } }, true);
  document.addEventListener('input', e => { if (!field || !(target(e) === field || field.contains(target(e)))) { const f = fieldOf(target(e)); if (f && f === document.activeElement) attach(f); else return; } if (busy) return; typedAt = Date.now(); if (!composing) changed(); }, true);
  document.addEventListener('compositionstart', () => { composing = true; ghost = ''; if (field) draw(); }, true);
  document.addEventListener('compositionend', () => { composing = false; if (field) setTimeout(() => field && changed(), 0); }, true);
  document.addEventListener('selectionchange', () => { if (!field || busy) return; if (ghost && T.caret(field, doc) !== ghostAt) { ghost = ''; draw(); } if (!bar.hidden) { const s = T.selected(field, doc); if (!s || s[0] === s[1]) bar.hidden = true; } });
  document.addEventListener('keyup', e => { if (field && (e.key === 'Shift' || e.shiftKey && /^(Arrow|Home|End)/.test(e.key) || e.ctrlKey && e.key === 'a')) { clearTimeout(barTimer); barTimer = setTimeout(offerBar, 450); } }, true);
  document.addEventListener('mouseup', e => { if (field && e.target !== host) { clearTimeout(barTimer); barTimer = setTimeout(offerBar, 180); } }, true);
  document.addEventListener('mousemove', e => {
    if (!places.length || e.buttons || e.target === host) return; const hit = places.find(p => p.rects.some(r => e.clientX >= r.left - 1 && e.clientX <= r.right + 1 && e.clientY >= r.top && e.clientY <= r.bottom + 3));
    if (!hit) { clearTimeout(hoverTimer); hoverTimer = 0; if (open && !byKey) { if (!leaveTimer || card.matches(':hover') === false) { if (!leaving) { leaving = true; leaveSoon(); } } } return; }
    leaving = false; clearTimeout(leaveTimer); if (open?.start === hit.issue.start || !panel.hidden && working) return; clearTimeout(hoverTimer); hoverTimer = setTimeout(() => { if (bar.hidden) openCard(hit.issue); }, 110);
  }, { capture: true, passive: true });
  let leaving = false;
  document.addEventListener('scroll', e => { if (field) { if (!e.target.contains || e.target.contains(field) || e.target === field) { bar.hidden = true; draw(); } } }, { capture: true, passive: true });
  addEventListener('resize', () => field && draw(), { passive: true });
  addEventListener('keydown', e => {
    if (!field || !e.isTrusted || composing || e.isComposing) return; keyAt = Date.now(); const take = () => { e.preventDefault(); e.stopImmediatePropagation(); };
    if (e.key === 'Tab' && !e.shiftKey && !e.ctrlKey && !e.altKey && ghost && !ghostBox.hidden) { take(); const g = ghost, at = ghostAt; ghost = ''; busy = true; T.replace(field, at, at, g).then(() => { busy = false; changed(); }); }
    else if (e.key === 'Escape' && (!card.hidden || ghost || !panel.hidden || !bar.hidden)) { if (!ghost || !card.hidden || !panel.hidden) take(); ghost = ''; closeCard(); panel.hidden = bar.hidden = true; draw(); }
    else if (e.key === '.' && e.ctrlKey && !e.altKey && issues.length) { take(); const c = T.caret(field, doc), i = issues.find(i => i.start + i.length >= c && places.some(p => p.issue === i)) ?? places[0]?.issue; if (i) openCard(i, true); }
    else if (byKey && open && e.key === 'Enter' && open.fixes.length) { take(); accept(open, open.fixes[0]); }
    else if (byKey && open && (e.key === 'ArrowDown' || e.key === 'ArrowUp')) { take(); const v = places.map(p => p.issue), k = v.findIndex(i => i.start === open.start) + (e.key === 'ArrowDown' ? 1 : -1); if (v[k]) openCard(v[k], true); }
    else if (e.key.toLowerCase() === 'z' && e.ctrlKey && !e.shiftKey && batch && T.read(field).text === batch.after) { take(); const b = batch; batch = null; busy = true; T.undo(field, b).then(() => { busy = false; changed(); }); }
    else if (!/^(?:Control|Shift|Alt|Meta)$/.test(e.key) && open) closeCard();
  }, true);
  chrome.runtime.onMessage.addListener(m => { if (m.type === 'refresh' && field) schedule(120); });

  const wave = c => `url("data:image/svg+xml,%3Csvg xmlns='http://www.w3.org/2000/svg' width='6' height='3'%3E%3Cpath d='M0 2.2 Q1.5 0 3 1.6 T6 2.2' fill='none' stroke='%23${c}' stroke-width='1.3'/%3E%3C/svg%3E")`;
  const CSS = `
  :host { color-scheme: light dark } * { box-sizing: border-box } [hidden] { display: none !important }
  .layer i { position: fixed; height: 3px; background-repeat: repeat-x; pointer-events: none } .layer .spelling { background-image: ${wave('E5484D')} } .layer .grammar { background-image: ${wave('2F7BF6')} } .layer .style { background-image: ${wave('8B5CF6')} }
  .mirror { position: fixed; visibility: hidden; pointer-events: none; border: 0; margin: 0 } .ghost { position: fixed; opacity: .45; pointer-events: none; overflow-wrap: break-word }
  .pop, .badge { --bg: #fff; --fg: #1b1f24; --dim: #667080; --line: #dfe3e8; --soft: #f3f5f7; --go: #0a7f65; color-scheme: light; font: 13px/1.5 "Segoe UI", "Microsoft YaHei UI", sans-serif; color: var(--fg); pointer-events: auto; position: fixed }
  @media (prefers-color-scheme: dark) { .pop, .badge { --bg: #25282d; --fg: #eceff3; --dim: #a2abb8; --line: #3d434c; --soft: #31363d; --go: #4cd6b2; color-scheme: dark } }
  .pop { scrollbar-width: thin; background: var(--bg); border: 1px solid var(--line); border-radius: 10px; box-shadow: 0 6px 24px #0003; padding: 10px 12px }
  button, select { font: inherit; color: inherit; background: var(--soft); border: 1px solid transparent; border-radius: 6px; padding: 3px 9px; cursor: pointer } button:hover { border-color: var(--line); filter: brightness(.97) } button:focus-visible, select:focus-visible { outline: 2px solid var(--go) } .main { background: var(--go); color: var(--bg) }
  .badge { width: 22px; height: 22px; border-radius: 11px; padding: 0; font-size: 11px; font-weight: 600; text-align: center; opacity: .85; background: var(--go); color: #fff } .badge:hover { opacity: 1 } .badge.has { background: #E5484D } .badge.fine::after { content: "✓" } .badge.idea { opacity: .6 } .badge.idea::after { content: "✎" }
  .card { width: max-content; min-width: 210px; max-width: 330px } .head { display: flex; align-items: center; gap: 6px; color: var(--dim); font-size: 12px } .head span, .head .x { margin-left: auto } .head strong { color: var(--fg); font-size: 14px }
  .dot { width: 8px; height: 8px; border-radius: 4px; flex: none; background: #8B5CF6 } .dot.spelling { background: #E5484D } .dot.grammar { background: #2F7BF6 }
  .fix { display: block; width: 100%; text-align: left; margin-top: 6px; padding: 5px 10px; background: none } .fix.first { background: var(--soft); font-size: 15px } s, del { color: var(--dim) } strong { color: var(--go) } small { display: block; color: var(--dim); font-size: 12px } p { margin: 6px 2px } .foot { display: flex; gap: 6px; margin-top: 8px } .foot button, .x { background: none; color: var(--dim); padding: 2px 6px; font-size: 12px }
  .bar { display: flex; gap: 4px; padding: 5px } .panel { width: 350px; max-height: min(520px, 90vh); display: flex; flex-direction: column } .tone { display: grid; grid-template-columns: 1fr auto; gap: 4px 10px; align-items: center; margin: 6px 0 } .tone input[type=range] { grid-column: 1 / 3; width: 100%; accent-color: var(--go) } .tone select { min-width: 0 } .here { grid-column: 1 / 3; color: var(--dim); font-size: 12px; display: flex; gap: 4px; align-items: center }
  .acts { display: flex; flex-wrap: wrap; gap: 5px; margin: 4px 0 } .body { overflow: auto; margin-top: 6px; min-height: 40px } .title { font-weight: 600; margin: 4px 0 } .item { display: flex; gap: 7px; align-items: flex-start; padding: 6px 0; border-top: 1px solid var(--line) } .item .dot { margin-top: 6px } .what { flex: 1; min-width: 0; overflow-wrap: anywhere } .note { color: var(--dim); font-size: 12px } .warn { color: #E5484D }
  .diff, .notes { white-space: pre-wrap; overflow-wrap: anywhere; background: var(--soft); border-radius: 8px; padding: 8px 10px; margin: 6px 0; line-height: 1.65 } .diff span { cursor: pointer; border-radius: 3px } .diff span:hover { background: var(--line) } .on ins { color: var(--go); font-weight: 600; text-decoration: none } .on del + ins { margin-left: 3px } .off del { color: inherit; text-decoration: none } .off ins { color: var(--dim); text-decoration: line-through; margin-left: 3px } .idea { border-top: 1px solid var(--line); padding: 7px 0 } .idea button { margin-top: 4px }
  .load { height: 3px; border-radius: 2px; margin: 10px 0; background: linear-gradient(90deg, var(--soft), var(--go), var(--soft)) 0 0 / 200% 100%; animation: go 1.2s linear infinite } @keyframes go { to { background-position: -200% 0 } } @media (prefers-reduced-motion: reduce) { .load { animation: none } }`;

  // ---- the button for drawn documents: the program copies the selection, like its hotkey does
  async function offerGrab() {
    if (!DRAWN || innerWidth < 500 || innerHeight < 300) return; const hello = await ask({ type: 'hello', context: { host: location.host + location.pathname.slice(0, 80), title: document.title.slice(0, 200) } });
    if (!hello.ok) { if (hello.error !== 'gone') setTimeout(offerGrab, 20000); return; } if (hello.data.offHere || hello.data.paused) return;
    const home = el('writelark-ui', { style: { all: 'initial', position: 'fixed', right: '28px', bottom: '28px', zIndex: '2147483645' } }), root = home.attachShadow({ mode: 'closed' });
    const say = el('div', { className: 'pop say', hidden: true, attrs: { role: 'status' } }), go = el('button', { className: 'main grab', textContent: '文雀：检查选中的文字', title: '先选中文字（全文按 Ctrl+A），再点这里。会在文雀窗口里检查和改写，然后放回原处。' });
    // The caret and the selection stay in the document, or there would be nothing to copy.
    for (const t of ['mousedown', 'pointerdown']) home.addEventListener(t, e => { e.preventDefault(); e.stopPropagation(); }); let timer; const tell = t => { say.textContent = t; say.hidden = false; clearTimeout(timer); timer = setTimeout(() => { say.hidden = true; }, 7000); };
    go.addEventListener('click', async e => { e.stopPropagation(); if (!e.isTrusted || go.disabled) return; go.disabled = true; const r = await ask({ type: 'grab', wake: true }); go.disabled = false; if (!r.ok) tell('文雀程序没有运行，请先打开它。'); else if (!r.data.found) tell('没有取到英文。请先选中要检查的文字（全文按 Ctrl+A），再点这里。'); else say.hidden = true; });
    root.append(el('style', { textContent: CSS + ' .say { position: absolute; right: 0; bottom: 42px; width: 250px } .grab { padding: 6px 14px; border-radius: 16px; box-shadow: 0 2px 10px #0004 } .grab:disabled { opacity: .5 } .grab { --go: #0a7f65; --bg: #fff; font: 13px/1.5 "Segoe UI", "Microsoft YaHei UI", sans-serif }' }), say, go); document.documentElement.append(home);
  }
  offerGrab();

  const now = fieldOf(document.activeElement); if (now) attach(now);
})();
