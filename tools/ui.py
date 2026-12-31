"""Operates a trial copy of WriteLark: python ui.py <data folder> <command> [arguments...]. See Dev/TrialDriver.cs for the commands."""
import json, os, sys, time
def call(data, *args, timeout=20):
    q, a = os.path.join(data, 'ui-request.json'), os.path.join(data, 'ui-answer.json')
    if os.path.exists(a): os.remove(a)
    open(q + '.tmp', 'w', encoding='utf-8').write(json.dumps(args)); os.replace(q + '.tmp', q); end = time.time() + timeout
    while time.time() < end:
        if os.path.exists(a):
            try: return open(a, encoding='utf-8').read()
            except PermissionError: pass
        time.sleep(.03)
    raise TimeoutError('no answer: ' + ' '.join(args)[:80])
if __name__ == '__main__':
    sys.stdout.reconfigure(encoding='utf-8'); r = call(os.path.abspath(sys.argv[1]), timeout=120 if sys.argv[2] == 'type' else 20, *[a.replace('\\n', '\n') for a in sys.argv[2:]]); print(r); sys.exit(r.startswith('error'))
