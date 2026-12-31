import os
from pathlib import Path
ROOT=Path(__file__).resolve().parents[3]
TMP=ROOT/'work'/'apicheck'
(TMP/'logs').mkdir(parents=True,exist_ok=True)
os.chdir(TMP)
import csv,json,re
from pathlib import Path as P
def load(v):return json.loads(P('logs',v+'.json').read_text(encoding='utf8'))
def qa(group):
 rows=[json.loads(x) for x in P('logs',group+'.jsonl').read_text(encoding='utf8').splitlines()]
 assert len(rows)==len(set(x['tag'] for x in rows))
 return {x['tag']:x for x in rows}
def resources(group):
 rows=list(csv.reader(P('logs',group+'.csv').open()))[1:]
 return '/'.join(str(max(int(x[i]) for x in rows)) for i in [2,3,4])+'/'+str(min(int(x[1]) for x in rows))
r=qa('current')
assert r['retired']['status']==404
for tag,code in dict(badprefix=400,invalidcpu=400,bad=400,oversize=400,model=404,wrongctx=400,noanswer=422,busy=429,stop=422,badrole=400).items():
 assert r[tag]['status']==code and not r[tag]['answer']
assert r['cap']['meta']['choices'][0]['finish_reason']=='length'
assert r['cap']['meta']['usage']['answer_tokens']<=4
assert r['auto']['meta']['reasoning_effort']=='low' and r['plain']['meta']['reasoning_effort']=='off'
try:
 valid=json.loads(r['after']['answer'])=={'n':73}
except ValueError:valid=False
assert ('JSON 语法通过' in r['after']['meta']['checks'][0])==valid
print('JSON strict',valid,r['after']['meta']['checks'][0])
assert r['formula']['answer'].endswith('= 281')
for tag in ['high','low','xhigh']:
 assert r[tag]['meta']['reasoning_effort']==tag and r[tag]['meta']['usage']['thinking_tokens']>0
for tag,v in dict(exact='41137',auto='17',plain='LX930',high='55',low='55',xhigh='55',Q4='UV712',IQ2='UV712',recovered='OK').items():
 assert r[tag]['answer'].strip().strip('。')==v,(tag,r[tag]['answer'])
y=r['long']
assert y['answer'].replace(' ','').strip()=='HK16,MN74,DR28',y
assert y['meta']['usage']['prompt_tokens']==12021 and y['meta']['dropped_turns']==0
for name in ['IQ2','Q4']:
 assert r[name]['meta']['model']==name
 assert r[name]['meta']['cpu_schedule']=='baseline'
for name in ['plain','cap','formula','high','low','recovered']:
 assert r[name]['meta']['cpu_schedule']=='wide'
assert r['long']['meta']['cpu_schedule']=='baseline'
for k in ['outing','follow','tea']:
 x=r[k]
 assert x['answer'].strip() and x['meta']['choices'][0]['finish_reason']=='stop'
 assert x['meta']['usage']['thinking_tokens']==0 and x['meta']['timings']['first_flush_ms']>0
for key,value in [('cpfirst','RX812'),('cpretry','RX812'),('cpother','FA523'),('rfirst','3174'),('rretry','3174'),('rextend','9286'),('rfork','5631'),('rmiss','8602')]:
 assert r[key]['answer'].strip()==value,(key,r[key]['answer'])
 assert r[key]['meta']['dropped_turns']==0
for key in ['cpretry','rretry','rfork']:
 assert r[key]['meta']['usage']['reused_tokens']>=192
for key in ['cpother','rmiss']:
 assert r[key]['meta']['usage']['reused_tokens']==0
assert r['cpfirst']['meta']['checkpoint']==True and r['rfork']['meta']['checkpoint']=='branch'
print('功能与校验路径通过。整卡/合计RSS/合计私有/最低可用主存 MiB',resources('current'))
print('请求 | 实际模型 | 档位 | 输入/思考/最终展示 | 首字秒 | 请求秒 | 结果')
print('---|---|---|---|---|---|---')
for key in ['exact','plain','auto','formula','low','high','xhigh','after','cap','recovered','cpfirst','cpretry','cpother','rfirst','rretry','rextend','rfork','rmiss','Q4','IQ2','long']:
 x=r[key];m=x['meta'];u=m['usage'];t=m['timings']
 print(key,m['model'],m['reasoning_effort'],str(u['prompt_tokens'])+'/'+str(u['thinking_tokens'])+'/'+str(u.get('rendered_tokens',u['answer_tokens'])),t['first_s'],x['wall'],x['answer'].strip().replace('\n',' '),sep=' | ')