"""Two Word programs at once: each window must show, and correct, its own document. Needs a trial copy: two_words.py <data folder>"""
import sys,os,json,time,subprocess; sys.path.insert(0,'tools'); import ui
D=os.path.abspath(sys.argv[1]); rigs={k:os.path.abspath(os.path.join(sys.argv[1], 'rig' + k)) for k in 'AB'}; exe=r'D:\WriteLark\artifacts\rig\bin\DeskRig\release\DeskRig.exe'; win={}
for k,r in rigs.items():
    os.makedirs(r, exist_ok=True)
    for f in os.listdir(r): os.remove(os.path.join(r,f))
    subprocess.run(['powershell','-NoProfile','-Command',f"$env:DOTNET_ROOT='D:\\Tools\\dotnet'; & \"$env:USERPROFILE\\.claude\\standards\\tools\\bg.ps1\" '{exe}' '{r}'"],capture_output=True)
for k,r in rigs.items(): win[k]=ui.call(r,'word',timeout=60); print(k,win[k])
for k,r in rigs.items(): ui.call(r,'type',f'Window {k} have two brother. ','15',timeout=30)
for n in range(2):
    for k in 'AB':
        ui.call(D,'watch',win[k].split()[0]); time.sleep(1.2); s=json.loads(ui.call(D,'live')); assert f'Window {k} ' in s['text'], s['text']; print(n,k,repr(s['text']),[p for p in s.get('places',[])][:2])
ui.call(D,'watch',win['A'].split()[0]); time.sleep(1.5); print(ui.call(D,'live-card','0'), ui.call(D,'click','改为 has')); time.sleep(.4)
for k,r in rigs.items(): print(k,'own:',ui.call(r,'get').strip()); print(ui.call(r,'close',timeout=30)); ui.call(r,'quit')
