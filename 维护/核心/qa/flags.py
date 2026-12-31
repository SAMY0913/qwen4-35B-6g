"""Headless desktop CLI smoke: inherited parameters, API-only routes, stop and clean shutdown."""
from pathlib import Path as P
import psutil,subprocess,time,sys,requests,json
root=P(__file__).resolve().parents[3];base='http://127.0.0.1:18087'
assert not any((p.info['name'] or '').lower() in ('wide.exe','qwen4-2060.exe','strata-poly.exe','qwen4-core.exe') for p in psutil.process_iter(['name']))
s=requests.Session();s.trust_env=False
p=psutil.Popen([str(root/'Qwen4-2060.exe'),'--no-browser','--serial-load','--baseline','--no-checkpoint'],cwd=root,creationflags=0x8000000)
own=False
try:
 for _ in range(600):
  if p.poll()!=None:raise RuntimeError('early exit')
  try:
   h=s.get(base+'/health',timeout=2).json()
   assert h['build']=='Desk' and h['pid'] in [c.pid for c in p.children()]
   own=True
   if h['status']=='ready':break
  except requests.RequestException:pass
  time.sleep(.5)
 else:raise TimeoutError()
 for url in ('/','/desktop','/old'):assert s.get(base+url,timeout=3).status_code==404
 assert [d['id'] for d in s.get(base+'/v1/models',timeout=5).json()['data']]==['IQ2','Q4']
 assert h['cpu_schedule']=='baseline' and not h['checkpoint']
 packet=dict(messages=[dict(role='user',content='只输出数字，13加上29。')],max_tokens=50,enhance=True,reasoning_effort='low')
 r=s.post(base+'/v1/chat/completions',json=packet,timeout=175)
 assert r.status_code==200 and 'reasoning_content' not in r.text and '<think>' not in r.text
 v=r.json()
 assert v['choices'][0]['message']['content'].strip()=='42'
 assert v['cpu_schedule']=='baseline'
 assert s.post(base+'/stop',json={},timeout=2).ok
 print('PASS CLI flags, actual API health, models, message, stop, no browser UI',flush=True)
finally:
 if own:assert s.post(base+'/shutdown',json={},timeout=4).ok
 p.wait(timeout=30)
assert p.returncode==0
print('PASS /shutdown, exit',flush=True)
