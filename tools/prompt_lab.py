"""Compares prompts for the local corrector: python prompt_lab.py <llama-server> <model.gguf>. Starts its own server, ends it afterwards."""
import json, os, re, secrets, socket, subprocess, sys, time, urllib.request, concurrent.futures as cf
ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
src = open(f'{ROOT}/src/WriteLark.Ai/Prompts.cs', encoding='utf-8').read()
unq = lambda s: json.loads('"' + s + '"')
SYS = ''.join(unq(x) for x in re.findall(r'"((?:[^"\\]|\\.)*)"', src[src.index('Correct ='):src.index('/// <summary>Correct sentences')]))
SHOTS = [(unq(a), unq(b)) for a, b in re.findall(r'\("((?:[^"\\]|\\.)*)", "((?:[^"\\]|\\.)*)"\),', src[src.index('CorrectShots'):src.index('Describe')])]
def load(name):
    out = []
    for l in open(f'{ROOT}/tests/corpus/{name}', encoding='utf-8').read().splitlines():
        if not l or l[0] == '#': continue
        cat, s = l.split('|', 1); alts = [('', '')]; pos = 0; text = ''
        res = ['']
        for m in re.finditer(r'\[([^\]]*?)=>([^\]]*)\]', s):
            text += s[pos:m.start()] + m[1]; res = [r + s[pos:m.start()] + a for r in res for a in m[2].split('/')]; pos = m.end()
        text += s[pos:]; out.append((cat, text, [n(r + s[pos:]) for r in res]))
    return out
n = lambda s: re.sub(r'\s+', ' ', s).strip().lower().replace('’', "'").replace(' .', '.')
def main():
    server, model = sys.argv[1:3]
    with socket.socket() as s: s.bind(('127.0.0.1', 0)); port = s.getsockname()[1]
    key = secrets.token_hex(16)
    p = subprocess.Popen([server, '-m', model, '--host', '127.0.0.1', '--port', str(port), '-ngl', '99', '-c', '16384', '-np', '3', '--jinja', '--no-webui', '--cache-ram', '0'], env={**os.environ, 'LLAMA_API_KEY': key}, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL, creationflags=0x08000000)
    def post(body): return json.load(urllib.request.urlopen(urllib.request.Request(f'http://127.0.0.1:{port}/v1/chat/completions', json.dumps(body).encode(), {'Content-Type': 'application/json', 'Authorization': 'Bearer ' + key}), timeout=60))
    def ask(sys_, shots, text):
        t = time.perf_counter(); msgs = [{'role': 'system', 'content': sys_}]
        for a, b in shots: msgs += [{'role': 'user', 'content': a}, {'role': 'assistant', 'content': b}]
        r = post({'messages': msgs + [{'role': 'user', 'content': text}], 'temperature': 0, 'max_tokens': 200, 'cache_prompt': True, 'chat_template_kwargs': {'enable_thinking': False}})
        return r['choices'][0]['message']['content'].strip(), (time.perf_counter() - t) * 1000
    try:
        for _ in range(400):
            try: urllib.request.urlopen(f'http://127.0.0.1:{port}/health', timeout=2); break
            except Exception: time.sleep(.2)
        own, held = load('errors.txt'), load('heldout_errors.txt'); clean = load('clean.txt') + load('heldout_clean.txt')
        variants = {'now': (ask, SYS, SHOTS), 'no examples': (ask, SYS, [])}      # add wordings to compare here
        only = [a[5:] for a in sys.argv if a.startswith('only=')]
        for name, (f, s, sh) in variants.items():
            if only and name not in only: continue
            f(s, sh, 'Warm up, please.')
            with cf.ThreadPoolExecutor(2) as ex: r = list(ex.map(lambda x: f(s, sh, x[1]), own + held + clean))
            ok = [n(o) in x[2] for (o, _), x in zip(r, own + held)]; ts = sorted(t for _, t in r)
            bad = [(x[1], o) for (o, _), x in zip(r[len(ok):], clean) if n(o).rstrip('.') != n(x[1]).rstrip('.')]
            print(f'== {name}: own {sum(ok[:len(own)])}/{len(own)}, held {sum(ok[len(own):])}/{len(held)}, clean changed {len(bad)}/{len(clean)}, median {ts[len(ts)//2]:.0f} ms, p95 {ts[int(len(ts)*.95)]:.0f} ms', flush=True)
            for b in bad: print('   CHANGED', *b, sep=' | ')
            if '-v' in sys.argv:
                for k, x, (o, _) in zip(ok, own + held, r):
                    if not k: print('   MISS', x[0], x[1], '->', o, sep=' | ')
    finally: p.kill()
if __name__ == '__main__': main()
