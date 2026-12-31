"""Compares raw engines on tests/corpus: how many errors are found (and fixed as expected), and false alarms on correct text."""
import json, re, subprocess, sys, time, collections, urllib.request, urllib.parse, threading
from pathlib import Path
ROOT = Path(__file__).resolve().parent.parent
def load():
    errs = []
    for line in (ROOT/'tests/corpus/errors.txt').read_text(encoding='utf-8').splitlines():
        if not line or line[0] == '#': continue
        cat, s = line.split('|', 1); out = ''; spans = []; pos = 0
        for m in re.finditer(r'\[([^\]]*?)=>([^\]]*)\]', s):
            out += s[pos:m.start()]; a = len(out); out += m[1]; spans.append((a, len(out), m[1], m[2].split('/'))); pos = m.end()
        errs.append((cat, out + s[pos:], spans))
    clean = [l.split('|', 1) for l in (ROOT/'tests/corpus/clean.txt').read_text(encoding='utf-8').splitlines() if l and l[0] != '#']
    return errs, clean
class Harper:
    def __init__(s, exe):
        s.p = subprocess.Popen([exe, '--stdio'], stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.DEVNULL); s.id = 0; s.v = 0
        s.call('initialize', {'processId': None, 'rootUri': None, 'capabilities': {'textDocument': {'publishDiagnostics': {}}, 'workspace': {'configuration': True}}})
        s.send({'method': 'initialized', 'params': {}})
    def send(s, m):
        b = json.dumps({'jsonrpc': '2.0', **m}).encode(); s.p.stdin.write(b'Content-Length: %d\r\n\r\n' % len(b) + b); s.p.stdin.flush()
    def read(s):
        n = 0
        while (l := s.p.stdout.readline().strip()):
            if l.lower().startswith(b'content-length'): n = int(l.split(b':')[1])
        m = json.loads(s.p.stdout.read(n))
        if 'id' in m and 'method' in m:
            s.send({'id': m['id'], 'result': [{'harper-ls': {}}] if m['method'] == 'workspace/configuration' else None})
        return m
    def call(s, method, params):
        s.id += 1; i = s.id; s.send({'id': i, 'method': method, 'params': params})
        while True:
            m = s.read()
            if m.get('id') == i and 'method' not in m: return m.get('result')
    def check(s, text):
        s.v += 1; uri = f'file:///c:/x/{s.v}.txt'
        s.send({'method': 'textDocument/didOpen', 'params': {'textDocument': {'uri': uri, 'languageId': 'plaintext', 'version': 1, 'text': text}}})
        while True:
            m = s.read()
            if m.get('method') == 'textDocument/publishDiagnostics' and m['params']['uri'].endswith(f'/{s.v}.txt'): break
        out = []
        for d in m['params']['diagnostics']:
            acts = s.call('textDocument/codeAction', {'textDocument': {'uri': uri}, 'range': d['range'], 'context': {'diagnostics': [d]}}) or []
            fixes = []
            for a in acts:
                for es in ((a.get('edit') or {}).get('changes') or {}).values():
                    e = es[0]; fixes.append(text[:e['range']['start']['character']] + e['newText'] + text[e['range']['end']['character']:])
            out.append((d['range']['start']['character'], d['range']['end']['character'], str(d.get('code') or d.get('source')), d['message'], fixes))
        return out
class LT:
    def __init__(s, port): s.u = f'http://127.0.0.1:{port}/v2/check'
    def check(s, text):
        r = json.load(urllib.request.urlopen(s.u, urllib.parse.urlencode({'language': 'en-US', 'text': text}).encode(), timeout=20))
        return [(m['offset'], m['offset']+m['length'], m['rule']['id'], m['message'], [text[:m['offset']]+x['value']+text[m['offset']+m['length']:] for x in m['replacements'][:5]]) for m in r['matches']]
def expected(text, spans):
    outs = {text}
    for a, b, w, rights in reversed(spans): outs = {o[:a] + r + o[b:] for o in outs for r in rights}
    return {re.sub(r'\s+', ' ', o).strip().lower() for o in outs}
def run(name, e, verbose):
    errs, clean = load(); c = collections.defaultdict(lambda: [0, 0, 0]); t = []; miss = []
    for cat, text, spans in errs:
        t0 = time.perf_counter(); r = e.check(text); t.append(time.perf_counter()-t0); want = expected(text, spans)
        hit = any(x[0] <= spans[-1][1] + 1 and x[1] >= spans[-1][0] - 1 for x in r); fix = any(re.sub(r'\s+', ' ', f).strip().lower() in want for x in r for f in x[4][:3])
        c[cat][0] += 1; c[cat][1] += hit; c[cat][2] += fix
        if not fix: miss.append((cat, text, [(text[x[0]:x[1]], x[2]) for x in r]))
    fp = [(s, x, [(x[a:b], k) for a, b, k, *_ in r]) for s, x in clean if (r := e.check(x))]
    tot = [sum(v[i] for v in c.values()) for i in range(3)]
    print(f'== {name}: found {tot[1]}/{tot[0]}, right fix in top 3 {tot[2]}/{tot[0]}, clean sentences flagged {len(fp)}/{len(clean)}, median {sorted(t)[len(t)//2]*1000:.0f} ms')
    print('   ' + '  '.join(f'{k} {v[2]}/{v[0]}' for k, v in c.items()))
    if verbose:
        for x in fp: print('   FALSE', x)
        for x in miss: print('   MISS', x)
if __name__ == '__main__':
    v = '-v' in sys.argv
    for a in sys.argv[1:]:
        if a.startswith('harper='): run('Harper', Harper(a[7:]), v)
        if a.startswith('lt='): run('LanguageTool', LT(a[3:]), v)
