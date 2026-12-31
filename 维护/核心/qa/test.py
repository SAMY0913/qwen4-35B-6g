import os
from pathlib import Path
ROOT=Path(__file__).resolve().parents[3]
TMP=ROOT/'work'/'apicheck'
(TMP/'logs').mkdir(parents=True,exist_ok=True)
os.chdir(TMP)
import requests,time,subprocess,sys,json,pathlib,psutil,threading,ctypes as c
P=pathlib.Path
base='http://127.0.0.1:18087'
s=requests.Session();s.trust_env=False
def get(path='/health'):return s.get(base+path,timeout=3).json()
def post(path,d={}):return s.post(base+path,json=d,timeout=600)
def user(t):return dict(role='user',content=t)
def wait(state):
 for _ in range(600):
  try:
   h=get()
   if h['status']==state:return h
  except requests.RequestException:pass
  time.sleep(.25)
 raise Exception('Timeout '+state)
def ask(tag,q,expected=200,**kw):
 d=dict(messages=[user(q)] if isinstance(q,str) else q,max_tokens=96)
 d.update(kw);a=time.monotonic();r=post('/v1/chat/completions',d)
 assert '<think>' not in r.text and '</think>' not in r.text and 'reasoning_content' not in r.text
 if r.status_code==200 and d.get('stream'):
  rows=[json.loads(x[6:]) for x in r.text.splitlines() if x.startswith('data: {')]
  result=rows[-1]
  text=''.join(x.get('choices',[{'delta':{}}])[0]['delta'].get('content','') for x in rows)
  if 'error' not in result:assert '[DONE]' in r.text
 else:
  result=r.json();text=result['choices'][0]['message']['content'] if 'choices' in result else ''
 rec=dict(tag=tag,status=r.status_code,wall=round(time.monotonic()-a,3),answer=text,meta=result)
 print(tag,r.status_code,rec['wall'],text[:80],result.get('usage'),result.get('error'),flush=True)
 with open('logs/'+sys.argv[1]+'.jsonl','a',encoding='utf8') as f:f.write(json.dumps(rec,ensure_ascii=False)+'\n')
 assert r.status_code==expected
 return rec
def samples(p):
 nv=c.WinDLL('nvml.dll');nv.nvmlInit_v2();h=c.c_void_p();nv.nvmlDeviceGetHandleByIndex_v2(0,c.byref(h))
 with open('logs/'+sys.argv[1]+'.csv','w') as f:
  print('seconds,freeRAM,totalGPUused,combinedRSS,combinedPrivate',file=f)
  while p.poll()==None:
   try:
    mem=[x.memory_info() for x in [p]+p.children(recursive=True)]
    arr=(c.c_ulonglong*3)();nv.nvmlDeviceGetMemoryInfo(h,c.byref(arr))
    print(round(time.monotonic()-start,2),psutil.virtual_memory().available>>20,arr[2]>>20,sum(x.rss for x in mem)>>20,sum(x.private for x in mem)>>20,sep=',',file=f,flush=True)
   except psutil.Error:pass
   time.sleep(.3)
if __name__=='__main__':
 assert not any(x.info['name'].lower() in ['strata-poly.exe','wide.exe','disk.exe','audit.exe','llama-server.exe','bigfatfish.exe','qwen4-2060.exe'] for x in psutil.process_iter(['name']))
 start=time.monotonic()
 p=psutil.Popen([str(ROOT/'Qwen4-2060.exe'),'--no-browser']+(['--wide'] if 'wide' in sys.argv else []),creationflags=0x8000000)
 threading.Thread(target=samples,args=(p,),daemon=True).start()
 try:
  print(wait('ready'),time.monotonic()-start,flush=True)
  assert get()['edition']=='Current' and get()['build']=='Desk' and get()['pid'] in [z.pid for z in p.children()]
  assert s.get(base+'/',timeout=3).status_code==404 and s.get(base+'/desktop',timeout=3).status_code==404
  assert [m['id'] for m in get('/v1/models')['data']]==['IQ2','Q4']
  assert 'IQ3' not in ask('retired','你好',404,model='IQ3')['meta']['error']['message']
  if 'resume' not in sys.argv:
   assert ask('exact','(5327-19)*31/4',stream=True)['answer']=='41137'
   ask('invalidcpu','你好',400,cpu_schedule='bad')
   ask('bad','1/0',400);ask('oversize','鱼'*5000,400);ask('model','a',404,model='bad')
   ask('wrongctx','a',400,model='Q4',context=32768)
   ask('plain','只回复这串字符：LX930',stream=True)
   ask('auto','计算：仓库原有84盒，均分给7组后每组又收到5盒，每组现有多少盒？只输出整数。',stream=True)
   ask('formula','列式计算：16 件商品每件 128.5 元，优惠 370 元后，6 人平摊，每人多少元？',stream=True)
   for effort in ('low','high','xhigh'):
    ask(effort,'求 92 减去 37 的差。只输出整数。',reasoning_effort=effort,stream=True)
   ask('noanswer','请证明勾股定理。',422,reasoning_effort='low',thinking_budget=1)
   task=threading.Thread(target=ask,args=('stop','写一篇长篇小说。',422),kwargs=dict(reasoning_effort='off',max_tokens=900))
   task.start();wait('generating');ask('busy','3+8',429);post('/stop');task.join()
   ask('after','只输出 JSON 对象，字段 n 为整数 73。',reasoning_effort='off')
   first=user('周六想带小朋友去公园观察树叶，请用两句话给点建议。')
   reply=ask('outing',[first],reasoning_effort='off',max_tokens=220,stream=True)
   ask('follow',[first,dict(role='assistant',content=reply['answer']),user('如果下雨，改成室内能做的活动呢？请给两个简短建议。')],reasoning_effort='off',max_tokens=256,stream=True)
   ask('tea','为什么把茶叶放在热水里，水很快就变了颜色？请用两句通俗的话解释。',reasoning_effort='off',max_tokens=220,stream=True)
  if 'final' in sys.argv:
   ask('badclock','你好',400,enhance=True,time_budget_s=-1)
   ask('deadline','写 1000 字散文，以夏日为题。',408,enhance=True,time_budget_s=0.1,reasoning_effort='high')
   ask('afterclock','只输出整数，8乘9。',enhance=True,reasoning_effort='off')
   ask('tiny','只输出整数，13减2。',enhance=True,reasoning_effort='low',thinking_budget=1)
   ask('external','Python 3 中 print("rotation"[::2]) 的输出是什么？只输出结果。',enhance=True,stream=True)
   ask('constraints','求除以 5 余 2、除以 3 余 1 的最小正整数。只输出整数。'.replace('、','，'),enhance=True)
   ask('jsonformat','只输出 JSON 对象，字段 k 为整数 82。',enhance=True,stream=True)
   ask('auto2','只输出整数，136 + 78。',enhance=True)
   ask('badmode','你好',400,enhance='yes')
   ask('noverify','只输出整数，计算 73-11。',enhance=True,verify=False,reasoning_effort='off')
   ask('proofcalc','只输出整数，计算 73-11。',enhance=True,reasoning_effort='auto',stream=True)
   ask('autobudget','只输出整数，12 减去 7。',enhance=True,stream=True)
   ask('clipped','只输出整数，计算一万五千三百加上二百零六。',422,enhance=True,max_tokens=1,reasoning_effort='off',calculator=False)
   task=threading.Thread(target=ask,args=('cancel2','请写一篇长文论证城市交通的未来。',422),kwargs=dict(enhance=True,reasoning_effort='xhigh',max_tokens=512))
   task.start();wait('generating');post('/stop');task.join()

  wait('ready')
  if 'final' in sys.argv:
   ask('cap','写三段关于江南的散文。',max_tokens=4,reasoning_effort='off',stream=True)
   ask('badrole',[dict(role='assistant',content='列式计算：三加二')],400)
   original=next(x for x in p.children(recursive=True) if x.name() in ('strata-poly.exe','wide.exe'))
   original.terminate();original.wait(10)
   for _ in range(180):
    if any(x.name() in ('strata-poly.exe','wide.exe') and x.pid!=original.pid for x in p.children(recursive=True)):break
    time.sleep(.25)
   wait('ready')
   ask('recovered','请只输出 OK。',reasoning_effort='off')
  if 'final' in sys.argv:
   ask('badprefix','1+1',400,prefix_cache=1)
   doc='仓储编号 RX812。'+'仓库门窗完好，周末无人值班。'*23+'只输出开头的仓储编号。'
   for tag,text in [('cpfirst',doc),('cpretry',doc),('cpother',doc.replace('RX812','FA523'))]:
    ask(tag,text,reasoning_effort='off',prefix_cache=True,stream=True)
   q='资料记录。青鸟站编号3174，白鹭站编号9286，红雀站编号5631。'+''.join(f'第{i}段巡查记录，河水清澈，桥梁完好。\n' for i in range(1,11))+'根据开头资料，青鸟站编号是多少？只输出四位数字。'
   hist=[user(q),dict(role='assistant',content='3174')]
   for tag,text in [('rfirst',q),('rretry',q),('rextend',hist+[user('白鹭站编号是多少？只输出四位数字。')]),('rfork',hist+[user('红雀站编号是多少？只输出四位数字。')]),('rmiss',q.replace('3174','8602'))]:
    ask(tag,text,reasoning_effort='off',prefix_cache='branch',max_tokens=16)
  msgs=[user('请记住橙色货箱的代号是 UV712。'),dict(role='assistant',content='记住了。'),user('橙色货箱的代号是什么？请仅返回代号。')]
  for model in ('Q4','IQ2'):
   ask(model,msgs,model=model,enhance=True,reasoning_effort='low',stream=True,cpu_schedule='baseline')
  filler='日常日志，今日船只均已离港，码头无需维修。'
  length=460 if 'final' in sys.argv else 300
  ask('long','请提取三个标签。甲标签为 HK16。'+filler*length+'乙标签为 MN74。'+filler*length+'丙标签为 DR28。只返回甲乙丙三个标签，用逗号分隔。',enhance=True,context=262144 if 'final' in sys.argv else 8192,reasoning_effort='off',max_tokens=64)
  print('completed',flush=True)
 finally:
  try:post('/shutdown')
  finally:p.wait(timeout=25)

