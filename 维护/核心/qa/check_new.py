import os
from pathlib import Path
ROOT=Path(__file__).resolve().parents[3]
TMP=ROOT/'work'/'apicheck'
(TMP/'logs').mkdir(parents=True,exist_ok=True)
os.chdir(TMP)
from pathlib import Path as P
import json,sys
def read(tag='current'):
 rows=[json.loads(x) for x in P('logs',tag+'.jsonl').read_text(encoding='utf8').splitlines()]
 assert len(rows)==len({r['tag'] for r in rows})
 return {r['tag']:r for r in rows}
if __name__=='__main__':
 rows=read()
 for k,v in dict(deadline=408,badclock=400,cancel2=422,badmode=400,clipped=422).items():
  assert rows[k]['status']==v and rows[k]['answer']=='',k
 for k in ('afterclock','tiny','external','constraints','jsonformat','auto2','noverify','proofcalc','autobudget'):
  a=rows[k];m=a['meta']
  print(k,repr(a['answer']),m.get('reasoning_effort'),m.get('thinking_budget'),m.get('verified_tool'),m.get('attempts'))
  assert not m['dropped_turns'] and m['choices'][0]['finish_reason']=='stop'
 for k,v in dict(afterclock='72',tiny='11',external='rtto',constraints='7',auto2='214',proofcalc='62',autobudget='5').items():
  assert rows[k]['answer'].strip()==v,(k,rows[k]['answer'])
 for k in ('constraints','proofcalc'):assert rows[k]['meta']['verified_tool'] and rows[k]['meta']['attempts']==0
 assert not rows['noverify']['meta']['verified_tool']
 assert rows['tiny']['meta']['usage']['thinking_tokens']==1
 assert rows['autobudget']['meta']['thinking_budget']==1024
 assert json.loads(rows['jsonformat']['answer'])==dict(k=82)
 print('PASS',len(rows))