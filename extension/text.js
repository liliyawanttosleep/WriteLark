// Reads and changes the text of an input box, a text area or a rich editor, always through what the browser offers for typing,
// so that the page notices and Ctrl+Z works.
'use strict';
var WL = globalThis.WL ?? {};
WL.text = (() => {
  const BLOCK = /^(?:address|article|aside|blockquote|dd|div|dl|dt|fieldset|figcaption|figure|footer|form|h[1-6]|header|hr|li|main|nav|ol|p|pre|section|table|td|th|tr|ul)$/i;
  const SKIP = '.gmail_quote, .gmail_signature, [contenteditable="false"], script, style, #divRplyFwdMsg, #appendonsend, .cm-gutters, .cm-widgetBuffer';
  const isInput = f => f.tagName === 'TEXTAREA' || f.tagName === 'INPUT';

  // Text of a rich editor plus, for every character, where it is in the page.
  function read(field) {
    if (isInput(field)) return { text: field.value, parts: null };
    let text = ''; const parts = [];
    const line = () => { if (text && !text.endsWith('\n')) text += '\n'; };
    (function walk(node) {
      for (const n of node.childNodes) {
        if (n.nodeType === 3) { if (n.data) { parts.push({ at: text.length, node: n }); text += n.data.replace(/[\u200b\ufeff]/g, '\u200b'); } continue; }
        if (n.nodeType !== 1 || n.matches(SKIP)) continue;
        if (n.tagName === 'BR') { text += '\n'; continue; }
        const block = BLOCK.test(n.tagName) || n.classList.contains('cm-line'); if (block) line(); walk(n); if (block) line();
      }
    })(field);
    return { text: text.replace(/\u00a0/g, ' '), parts };
  }

  function place(parts, at, end) {
    let lo = 0, hi = parts.length - 1;
    while (lo < hi) { const mid = (lo + hi + 1) >> 1; if (parts[mid].at <= at) lo = mid; else hi = mid - 1; }
    let p = parts[lo]; if (!p) return null;
    if (end && at === p.at && lo > 0) p = parts[lo - 1];            // the end of a word belongs to the piece before
    return [p.node, Math.max(0, Math.min(at - p.at, p.node.length))];
  }
  function range(doc, start, end) {
    const a = place(doc.parts, start, false), b = place(doc.parts, end, end > start); if (!a || !b || !a[0].isConnected || !b[0].isConnected) return null;
    const r = document.createRange(); try { r.setStart(...a); r.setEnd(...b); } catch { return null; } return r;
  }

  function caret(field, doc) {
    if (isInput(field)) return field.selectionStart === field.selectionEnd ? field.selectionStart : -1;
    const s = field.getRootNode().getSelection?.() ?? getSelection(); if (!s || !s.isCollapsed || !s.anchorNode || !field.contains(s.anchorNode)) return -1;
    return offset(doc, s.anchorNode, s.anchorOffset);
  }
  function offset(doc, node, k) {
    if (node.nodeType === 3) { const p = doc.parts.find(p => p.node === node); return p ? p.at + k : -1; }
    const after = node.childNodes[k]; let best = -1;
    for (const p of doc.parts) { if (after && (after === p.node || after.contains(p.node) || after.compareDocumentPosition(p.node) & 4)) return best < 0 ? p.at : best; if (node.contains(p.node)) best = p.at + p.node.length; }
    return best;
  }
  function selected(field, doc) {
    if (isInput(field)) return [field.selectionStart, field.selectionEnd];
    const s = field.getRootNode().getSelection?.() ?? getSelection(); if (!s?.rangeCount || s.isCollapsed) return null; const r = s.getRangeAt(0);
    // A triple click reaches to the start of whatever comes after the box.
    if (!field.contains(r.startContainer)) return null; const a = offset(doc, r.startContainer, r.startOffset); let b = field.contains(r.endContainer) ? offset(doc, r.endContainer, r.endOffset) : doc.text.length; while (b > a && doc.text[b - 1] === '\n') b--; return a < 0 || b < 0 ? null : [Math.min(a, b), Math.max(a, b)];
  }

  function putCaret(field, at) {
    if (isInput(field)) { field.setSelectionRange(at, at); return; }
    const doc = read(field), p = place(doc.parts, Math.min(at, doc.text.length), true); if (!p) return; (field.getRootNode().getSelection?.() ?? getSelection()).collapse(...p);
  }
  /** Editors with their own model put the caret back where they think it is, so this looks again until it stays. */
  async function setCaret(field, at) {
    putCaret(field, at); if (!slow(field)) return;
    for (let k = 0, good = 0; k < 8 && good < 2; k++) { await pause(20); if (caret(field, read(field)) === at) good++; else { good = 0; putCaret(field, at); } }
  }
  /** Where a caret at c is after the edits [{start, length, text}]. */
  const moved = (c, edits) => { let d = 0; for (const e of [...edits].sort((a, b) => a.start - b.start)) { if (c >= e.start + e.length) d += e.text.length - e.length; else if (c > e.start) return e.start + d + e.text.length; } return c + d; };

  // Editors that keep their own model learn of a new selection a moment later.
  const slow = f => f.closest?.('[data-lexical-editor], [data-slate-editor], .public-DraftEditor-content, .ProseMirror, .cm-editor, .ql-editor, .ck-editor__editable, trix-editor');
  const pause = ms => new Promise(d => setTimeout(d, ms));

  function command(text) {
    if (!text) document.execCommand('delete');
    else for (const [k, line] of text.split('\n').entries()) { if (k) document.execCommand('insertParagraph'); if (line) document.execCommand('insertText', false, line); }
  }
  function event(text, field) {
    const places = () => { const s = field.getRootNode().getSelection?.() ?? getSelection(); return s?.rangeCount ? [new StaticRange(s.getRangeAt(0))] : []; };
    const send = (inputType, data = null) => field.dispatchEvent(new InputEvent('beforeinput', { inputType, data, targetRanges: places(), bubbles: true, cancelable: true, composed: true }));
    if (!text) send('deleteContentBackward'); else for (const [k, line] of text.split('\n').entries()) { if (k) send('insertParagraph'); if (line) send('insertText', line); }
  }

  async function replace(field, start, end, text) {
    const doc = read(field), old = doc.text.slice(start, end);
    if (isInput(field)) {
      field.focus({ preventScroll: true }); field.setSelectionRange(start, end);
      const ok = text ? document.execCommand('insertText', false, text) : start === end || document.execCommand('delete');
      if (!ok || field.value.slice(start, start + text.length) !== text) { field.setRangeText(text, start, end, 'end'); field.dispatchEvent(new InputEvent('input', { bubbles: true, inputType: 'insertReplacementText', data: text })); }
      return true;
    }
    let r = range(doc, start, end);
    if (!r) { if (doc.text.trim() || start !== end) return false; r = document.createRange(); let n = field; while (n.firstElementChild && !/^(?:BR|IMG)$/.test(n.firstElementChild.tagName)) n = n.firstElementChild; r.setStart(n, 0); r.collapse(true); }      // an empty box: <div><br></div>
    field.focus({ preventScroll: true }); const s = field.getRootNode().getSelection?.() ?? getSelection(); s.removeAllRanges(); s.addRange(r);
    if (!slow(field)) { command(text); return read(field).text !== doc.text || old === text; }
    await pause(25);
    // Slate and CKEditor only listen to beforeinput, which the browser does not send for its own commands.
    for (const way of field.closest('[data-slate-editor], .ck-editor__editable') ? [event, command] : [command, event]) {
      way(text, field); await pause(way === event ? 30 : 10); if (old === text || read(field).text !== doc.text) { await pause(25); if (read(field).text !== doc.text) return true; }      // some take a change back a moment later
      if (old === text) return true; const again = range(read(field), start, end); if (!again) return false; s.removeAllRanges(); s.addRange(again); await pause(25);
    }
    return false;
  }

  // Many places at once, back to front. Remembers how it was, so that one Ctrl+Z takes all of it back.
  async function replaceAll(field, edits) {
    const before = read(field).text, list = [...edits].sort((a, b) => b.start - a.start); if (!list.length) return null;
    if (isInput(field)) {
      let text = before; for (const e of list) text = text.slice(0, e.start) + e.text + text.slice(e.start + e.length);
      const first = list.at(-1).start, tail = before.length - (list[0].start + list[0].length); await replace(field, first, before.length - tail, text.slice(first, text.length - tail)); return null;
    }
    let steps = 0; for (const e of list) if (await replace(field, e.start, e.start + e.length, e.text)) steps++;
    return { before, steps, after: read(field).text };
  }
  async function undo(field, batch) {
    field.focus({ preventScroll: true });
    for (let k = 0; k < batch.steps * 3 && read(field).text !== batch.before; k++) { const was = read(field).text; document.execCommand('undo'); if (slow(field)) await pause(10); if (read(field).text === was) break; }
    return read(field).text === batch.before;
  }
  return { read, range, caret, setCaret, moved, selected, replace, replaceAll, undo, isInput };
})();
globalThis.WL = WL;
