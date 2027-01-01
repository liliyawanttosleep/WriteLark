"""Rewrites every text of data/cmp/list.json with the model that is running now: compare_models.py <name>. Output: data/cmp/<name>.json"""
import json, os, re, subprocess, sys
from concurrent.futures import ThreadPoolExecutor
E = os.path.abspath('artifacts/eval/bin/Eval/release/Eval.exe')


def run(job):
    kind, name, goal, level, mode = job
    r = subprocess.run([E, '--rewrite', f'{goal}:{level}:{mode}', f'data/cmp/{kind}/{name}.txt'], capture_output=True).stdout.decode('gbk', 'replace').replace('\r', '')
    m = re.search(r'####.*?\n(.*)\n\[(\d+) changes, (\d+) ms\] ?(.*)$', r, re.S)
    return dict(kind=kind, name=name, goal=goal, text=m[1] if m else 'FAILED ' + r[-300:], changes=int(m[2]) if m else -1, ms=int(m[3]) if m else 0, warned=m[4].strip() if m else '')


jobs = json.load(open('data/cmp/list.json'))
with ThreadPoolExecutor(3) as pool: out = list(pool.map(run, jobs))      # the server has three places
json.dump(out, open(f'data/cmp/{sys.argv[1]}.json', 'w', encoding='utf-8'), ensure_ascii=False, indent=1)
alone = sorted(run(j)['ms'] for j in jobs[::7])
print(len(out), 'rewrites; alone: median', alone[len(alone) // 2], 'ms, max', alone[-1], 'ms; unchanged', sum(o['changes'] == 0 for o in out), ', warned', sum(bool(o['warned']) for o in out), ', failed', sum(o['changes'] < 0 for o in out))
