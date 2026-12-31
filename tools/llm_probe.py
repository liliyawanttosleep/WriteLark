"""Measures a local model as sentence corrector and as completer: python llm_probe.py <port> <key>"""
import json, sys, time, re, urllib.request, concurrent.futures as cf
sys.path.insert(0, __file__.rsplit('\\', 1)[0].rsplit('/', 1)[0]); from baseline import load, expected
port, key = sys.argv[1:3]
SYS = ("You correct English written by a Chinese learner. Fix only spelling, grammar, word form, article, preposition and punctuation errors. "
       "Make the smallest change possible. Do not improve style, do not rephrase, do not change casual wording, names, numbers, LaTeX, code or URLs. "
       "If the text is already correct, return it unchanged. Output only the text.")
def post(path, body, stream=False):
    r = urllib.request.Request(f'http://127.0.0.1:{port}{path}', json.dumps(body).encode(), {'Content-Type': 'application/json', 'Authorization': 'Bearer ' + key})
    return urllib.request.urlopen(r, timeout=60)
def fix(text):
    t = time.perf_counter()
    d = json.load(post('/v1/chat/completions', {'messages': [{'role': 'system', 'content': SYS}, {'role': 'user', 'content': text}], 'temperature': 0, 'max_tokens': 200, 'cache_prompt': True, 'chat_template_kwargs': {'enable_thinking': False}}))
    return re.sub(r'(?s)<think>.*?</think>', '', d['choices'][0]['message']['content']).strip(), time.perf_counter() - t
n = lambda s: re.sub(r'\s+', ' ', s).strip().lower()
if __name__ == '__main__':
    errs, clean = load(); fix('Warm up.')
    with cf.ThreadPoolExecutor(2) as ex:
        a = list(ex.map(lambda e: fix(e[1]), errs)); b = list(ex.map(lambda c: fix(c[1]), clean))
    ok = [n(o) in expected(t, s) for (o, _), (_, t, s) in zip(a, errs)]; bad = [(s, x, o) for (o, _), (s, x) in zip(b, clean) if n(o) != n(x)]
    ts = sorted(t for _, t in a); print(f'exact fix {sum(ok)}/{len(errs)}, clean changed {len(bad)}/{len(clean)}, median {ts[len(ts)//2]*1000:.0f} ms, p95 {ts[int(len(ts)*.95)]*1000:.0f} ms (2 parallel)')
    for (c, t, s), (o, _), k in zip(errs, a, ok):
        if not k: print('  DIFF', c, '|', t, '->', o)
    for x in bad: print('  CHANGED', *x, sep=' | ')
    for p in ['Dear Professor Smith,\n\nI am writing to ask whether it would be possible to', 'Thanks for the invite! I would love to come, but', 'In this paper, we propose a new method for estimating']:
        t = time.perf_counter(); first = None; out = ''
        for l in post('/completion', {'prompt': p, 'n_predict': 16, 'temperature': 0.2, 'stream': True, 'stop': ['\n']}):
            if l.startswith(b'data: '):
                c = json.loads(l[6:]).get('content', '');
                if c and first is None: first = time.perf_counter() - t
                out += c
        print(f'  COMPLETE first {first*1000:.0f} ms, all {(time.perf_counter()-t)*1000:.0f} ms:{out!r}')
