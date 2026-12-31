"""Word and plain desktop programs against a trial copy, all on the invisible desktop: desk_test.py <data folder> [word|text|rich ...]"""
import json, os, subprocess, sys, time
sys.stdout.reconfigure(encoding='utf-8'); H = os.path.dirname(os.path.abspath(__file__)); R = os.path.dirname(H); sys.path.insert(0, H); import ui
data = os.path.abspath(sys.argv[1]); wanted = sys.argv[2:] or ['word', 'text', 'rich', 'wpf']; results = []
app = lambda *a, t=20: ui.call(data, *map(str, a), timeout=t)
def bg(*a): return subprocess.run(['powershell', '-NoProfile', '-File', os.path.expanduser('~/.claude/standards/tools/bg.ps1'), *a], capture_output=True, text=True, env=dict(os.environ, DOTNET_ROOT='D:\\Tools\\dotnet')).stdout.strip()
def rig_for(name):
    folder = os.path.join(data, 'rig-' + name); os.makedirs(folder, exist_ok=True); [os.remove(os.path.join(folder, f)) for f in os.listdir(folder)]
    bg(os.path.join(R, 'artifacts/rig/bin/DeskRig/release/DeskRig.exe'), folder); return lambda *a, t=60: ui.call(folder, *map(str, a), timeout=t)
live = lambda: json.loads(app('live'))
def until(what, f, t=12):
    end = time.time() + t; last = None
    while time.time() < end:
        last = live()
        if f(last): return last
        time.sleep(.06)
    raise AssertionError(f'timed out: {what}; ' + json.dumps({k: last[k] for k in ('target', 'model', 'slow', 'recent', 'busy', 'ghost', 'card', 'caret', 'text', 'places', 'issues') if k in last}, ensure_ascii=False)[:1500])
def test(name, f):
    t = time.time()
    try: note = f(); results.append(True); print(f'ok    {name}  {time.time()-t:.1f} s  {note or ""}', flush=True)
    except Exception as e: results.append(False); print(f'FAIL  {name}  {type(e).__name__} {e}', flush=True)
words = lambda s: [p['original'] for p in s['places']]
def common(rig, name):
    def basic():
        rig('set', 'I recieve your letter yesterday.\nShe go home every day.\nThis line is correct.'); rig('caret', -1); s = until('underlines', lambda s: 'recieve' in words(s) and 'go' in words(s) and s['issues'][0]['fixes'][0]['text'] == 'received'); app('live-shot', os.path.join(data, name + '-sheet.png'), 'sheet'); return s['places']
    def fix():
        app('live-card', 0); until('card', lambda s: s['card'] == 'recieve'); app('live-shot', os.path.join(data, name + '-card.png'), 'card'); r = app('click', '改为 received'); assert 'clicked' in r, r
        until('next card', lambda s: s['card'] == 'go'); assert rig('get').startswith('I received your letter'), rig('get'); app('click', '改为 goes'); until('no more', lambda s: not s['places']); assert 'She goes home' in rig('get'), rig('get')
        rig('undo'); assert 'She go home' in rig('get') and 'received' in rig('get') or name != 'word', rig('get')
    def ghost():
        rig('set', ''); rig('type', 'Dear Mr. Reed,\nThank you for your message about the invoice. If you have any questions, please do not', 12); s = until('ghost', lambda s: s['ghost']); app('live-shot', os.path.join(data, name + '-ghost.png'), 'ghost'); app('live-ghost', 'yes'); time.sleep(.4); assert s['ghost'].strip()[:12] in rig('get'), rig('get'); return s['ghost']
    def panel():
        rig('set', 'We discussed about the plan.\nHe have two brother.'); rig('caret', -1); until('text', lambda s: s['issues']); app('live-panel'); time.sleep(.5); end = time.time() + 10
        while time.time() < end and 'clicked' not in (r := app('click', '一键修正')): time.sleep(.2)
        time.sleep(1.2); app('click', '一键修正'); time.sleep(.3); app('click', '放回原处'); time.sleep(1); assert 'We discussed the plan.' in rig('get') and 'He has two brothers.' in rig('get'), rig('get'); rig('undo'); assert 'discussed about' in rig('get'), 'one undo: ' + rig('get')
    for f in (basic, fix, ghost, panel): test(f'{name}: {f.__name__}', f)
for name in wanted:
    rig = rig_for(name); closed = False
    try:
        if name == 'wpf':
            app('watch', rig('wpf').split()[0])
            def read_and_place():
                text = 'I recieve your letter yesterday.\nShe go home every day.'; rig('set', text); s = until('underlines', lambda s: 'recieve' in words(s) and 'go' in words(s)); app('live-shot', os.path.join(data, 'wpf-sheet.png'), 'sheet')
                for p, at in zip(s['places'], (2, text.index('go') + 1)):          # + 1: the line break has two characters there
                    x, y = map(float, p['rects'][0].split(' ')[0].split(',')); wx, wy = map(float, rig('at', at).split(',')); assert abs(x - wx) <= 3 and abs(y - wy) <= 4, (p, wx, wy)
                return s['places']
            def presses_no_keys(): app('live-card', 0); app('click', '改为 received'); time.sleep(.4); assert 'recieve' in rig('get') and 'received' not in rig('get'), rig('get')
            test('wpf: read_and_place', read_and_place); test('wpf: presses_no_keys (trial copy)', presses_no_keys); continue
        def unasked():
            # Every question wakes the watcher, so this one waits without asking.
            rig('type', 'I recieve it.', 20); time.sleep(1.6); s = live(); assert 'recieve' in words(s), s
        window = rig('word' if name == 'word' else 'form', *([] if name == 'word' else [name])).split(); app('watch', window[0]); test(name + ': in time right after opening, without being asked', unasked); common(rig, name)
        if name == 'word':
            def put_back_after_other_changes():
                rig('set', 'First line stays.\nWe discussed about the plan.'); a = rig('get').replace('\r', '\n').index('We disc'); until('text', lambda s: s['issues']); rig('select', a, a + 28); app('live-panel'); time.sleep(.5); end = time.time() + 10
                while time.time() < end and 'clicked' not in app('click', '一键修正'): time.sleep(.2)
                time.sleep(1.2); rig('caret', 0); rig('type', 'NEW START. ', 5); time.sleep(.3); app('click', '放回原处'); time.sleep(1.5); g = rig('get'); assert g.startswith('NEW START. First line stays.') and 'We discussed the plan.' in g, g
            test('word: put back after text was added before it', put_back_after_other_changes)
            def format_and_fields():
                rig('set', 'See the report about recieve things and wierd words.'); rig('link', 8, 14); a, b = rig('where', 'wierd').split(); rig('bold', a, b, 'on'); s = until('after a link', lambda s: 'wierd' in words(s)); assert s['text'].startswith('See the report about'), s['text']
                app('live-card', words(s).index('wierd')); until('card', lambda s: s['card'] == 'wierd'); app('click', '改为 weird'); time.sleep(.4); a, b = rig('where', 'weird').split(); assert rig('bold', a, b) == '-1', 'bold lost'
            def tracked():
                rig('set', 'She go home.'); rig('track', 'on'); until('issue', lambda s: 'go' in words(s)); app('live-card', 0); app('click', '改为 goes'); time.sleep(.5); n = rig('track', 'off'); assert n != '0', 'no revision recorded'; s = until('clean', lambda s: s['text'].strip() == 'She goes home.'); return n + ' revisions'
            def table(): rig('set', 'Some text here.'); rig('table'); until('in a cell', lambda s: 'go' in words(s))
            def scroll_and_zoom():
                rig('set', '\n'.join(f'Paragraph {k}: she go to the libary every day.' for k in range(80))); rig('caret', 0); a = until('first page', lambda s: words(s).count('go') >= 3); rig('scroll', 15); b = until('scrolled', lambda s: s['text'] and not s['text'].startswith('Paragraph 0:') and words(s).count('go') >= 3); y = [float(p['rects'][0].split(' ')[0].split(',')[1]) for p in b['places']]; box = [float(v) for v in b['bounds'].split(',')]; assert all(box[1] - 30 <= v <= box[1] + box[3] for v in y), (y, box)
                rig('zoom', 150); until('zoomed', lambda s: s['places'] and s['places'][0]['rects'] != b['places'][0]['rects']); rig('zoom', 100)
            def typing_speed():
                t = time.time(); rig('type', 'This is a sentence that we type quickly to see whether Word stays fast. ' * 3, 0); with_us = time.time() - t; app('watch', 0); time.sleep(.5); t = time.time(); rig('type', 'This is a sentence that we type quickly to see whether Word stays fast. ' * 3, 0); alone = time.time() - t; app('watch', window[0]); return f'216 characters: {with_us:.2f} s with us, {alone:.2f} s alone'
            def word_can_close(): until('attached', lambda s: s['target'] == 'WordTarget'); r = rig('close'); assert r == 'Word ended', r; time.sleep(1); assert live()['target'] is None
            for f in (format_and_fields, tracked, table, scroll_and_zoom, typing_speed, word_can_close): test('word: ' + f.__name__, f)
    except Exception as e: results.append(False); print('FAIL ', name, type(e).__name__, e)
    finally:
        app('watch', 0)
        try: rig('quit')
        except TimeoutError: pass
print(f'{sum(results)}/{len(results)}'); sys.exit(not all(results))
