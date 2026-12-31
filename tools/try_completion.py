"""Prints what the grey completion text would be for a few beginnings: python try_completion.py <data folder>"""
import json, sys, time; from ui import call
sys.stdout.reconfigure(encoding='utf-8')
for t in ["Hi Anna, I am writing to ask you about", "Dear Professor Smith,\n\nThank you for your reply. I would like to", "omg that movie was", "In this paper, we propose a method for", "Thanks for your help yesterday. ", "I have five years of experience in", "Although online courses are convenient, "]:
    call(sys.argv[1], 'set', ''); call(sys.argv[1], 'type', t, '1'); time.sleep(1.1); s = json.loads(call(sys.argv[1], 'state')); print(repr(t[-45:]), '->', repr(s['ghost']), s['tone']['mode'], s['tone']['level'])
