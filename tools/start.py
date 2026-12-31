"""Starts a trial copy on the invisible desktop and waits until it answers: start.py <data folder> [exe]"""
import os, subprocess, sys, time
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__))); import ui
data = os.path.abspath(sys.argv[1]); here = os.path.dirname(os.path.abspath(__file__))
try: ui.call(data, 'quit', timeout=1.5); time.sleep(2.5)
except TimeoutError: pass
for f in ('ui-request.json', 'ui-answer.json'):
    if os.path.exists(os.path.join(data, f)): os.remove(os.path.join(data, f))
print(subprocess.run(['powershell', '-NoProfile', '-File', os.path.join(here, 'trial.ps1'), data, *sys.argv[2:]], capture_output=True, text=True).stdout.strip())
end = time.time() + 60
while time.time() < end:
    try:
        if '"model":"ready"' in (r := ui.call(data, 'state', timeout=3)).replace(' ', '').lower() or 'loading' not in r.lower(): print(r[:300]); break
    except TimeoutError: pass
    time.sleep(.5)
else: sys.exit('not ready')
