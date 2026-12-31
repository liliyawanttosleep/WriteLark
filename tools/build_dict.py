"""ECDICT (MIT) -> assets/dict.db: word, phonetic, short Chinese gloss, lemma, frequency rank and inflections.
usage: python tools/build_dict.py <ecdict.csv> <lemma.en.txt> <out.db>"""
import csv, re, sqlite3, sys, os
src, lem, out = sys.argv[1:4]
csv.field_size_limit(10**7)
POS = {'n': 'n', 'v': 'v', 'vt': 'v', 'vi': 'v', 'a': 'a', 'adj': 'a', 'ad': 'r', 'adv': 'r', 'r': 'r', 'prep': 'i', 'conj': 'c', 'pron': 'p', 'num': 'm', 'art': 'd', 'aux': 'x', 'int': 'u', 'interj': 'u'}
def weights(pos):   # ECDICT "pos": corpus share per part of speech, e.g. "n:46/v:54"
    return {k: int(v) for k, v in re.findall(r'([a-z]+):(\d+)', pos or '')}
def short(tr, pos):
    w = weights(pos); lines = []
    for i, l in enumerate(tr.replace('\\n', '\n').split('\n')):
        l = l.strip()
        if not l or l.startswith('['): continue          # [网络], [计], [医] ...
        m = re.match(r'([a-z]+)\.\s*(.*)', l); tag, body = (m[1], m[2]) if m else ('', l)
        body = re.sub(r'\([^)]*\)|（[^）]*）|<[^>]*>|\[[^\]]*\]', '', body)
        senses = []
        for s in re.split(r'[,，;；、]', body):
            s = s.strip(' .。…')
            if s and s not in senses and (len(s) <= 12 or re.search('过去|分词|复数|比较级|最高级|单数', s) and len(s) < 40): senses.append(s)
        if senses: lines.append((-w.get(POS.get(tag, ''), 0), i, tag, senses))
    lines.sort(key=lambda x: x[:2])
    parts = [((t + '. ') if t else '') + '；'.join(s[:3 if k == 0 else 2]) for k, (_, _, t, s) in enumerate(lines[:2])]
    return '  '.join(parts)[:60]
if os.path.exists(out): os.remove(out)
db = sqlite3.connect(out); db.execute('create table w(word text primary key collate nocase, ph text, zh text, lemma text, frq int, tags text, ex text) without rowid')
lemma = {}
for l in open(lem, encoding='utf-8'):
    if l[0] == ';' or '->' not in l: continue
    a, b = l.strip().split(' -> '); a = a.split('/')[0]
    for f in b.split(','): lemma.setdefault(f, a)
n = 0
for r in csv.DictReader(open(src, encoding='utf-8')):
    w = r['word']; frq = int(r['frq'] or 0) or int(r['bnc'] or 0)
    if not re.fullmatch(r"[A-Za-z][A-Za-z'\-]*[A-Za-z]|[AaIi]", w) or not r['translation']: continue
    if not (frq or r['tag'] or r['collins'] or r['oxford'] or r['exchange']): continue
    zh = short(r['translation'], r['pos'])
    if not zh: continue
    tags = ' '.join(sorted({POS.get(t, t) for t in re.findall(r'(?:^|\n)([a-z]+)\.', r['translation'].replace('\\n', '\n'))}))
    ex = r['exchange']; m = re.search(r'(?:^|/)0:([^/]+)', ex); base = m[1] if m else lemma.get(w, '')
    db.execute('insert or ignore into w values(?,?,?,?,?,?,?)', (w, r['phonetic'], zh, base if base.lower() != w.lower() else '', frq, tags, ex)); n += 1
db.commit(); db.execute('vacuum'); print(n, 'words', os.path.getsize(out)//1024, 'KB')
for w in 'receive attachment definitely affect effect went information advice heteroskedasticity whether lose economy accommodate can the'.split(): print(w, db.execute('select ph,zh,lemma,frq,tags,ex from w where word=?', (w,)).fetchone())
