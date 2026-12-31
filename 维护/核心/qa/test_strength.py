"""CPU tests for request policy and isolation from provisional replies."""
import sys,time,threading,unittest
sys.path.insert(0,str(__import__('pathlib').Path(__file__).resolve().parents[1]))
from strength import prepare,produce,limit_for,verified,classify
from formatcheck import clean,conforms,requirement
from engine import BudgetExpired,Engine

class T:
 def encode(self,text):return list(text)
 def chat(self,messages,limit,mode,ctx):
  if limit+20>ctx:raise ValueError('overflow')
  return list(range(20)),limit,0
class E:
 ctx=4096
 key='IQ2'
 tokenizer=T()
 def __init__(self,results):
  self.results=iter(results)
  self.cancel=threading.Event()
  self.modes=[]
 def generate(self,ids,n,t,p,m,b,start,**kw):
  self.modes.append(m)
  item=next(self.results)
  if isinstance(item,Exception):raise item
  finish='stop'
  if isinstance(item,tuple):item,finish=item
  yield item
  yield dict(finish=finish,usage=dict(prompt_tokens=len(ids),completion_tokens=4,thinking_tokens=2,answer_tokens=2),timings={})
def run(answers,auto=True,proof=None,stop=False,custom=None,verify=True):
 e=E(answers)
 if stop:e.cancel.set()
 q='只输出整数，明天有多少人？'
 msgs=[dict(role='user',content=q)]
 notes=[]
 r=list(produce(e,[1],msgs,q,'low',32,100,0,1,time.monotonic(),None,auto,proof,notes,verify,False,custom))
 return r,e.modes,notes
class Policies(unittest.TestCase):
 def test_route(self):
  self.assertEqual([classify(x) for x in ['早安','计算平均值','请证明命题'] ],['off','low','high'])
 def test_context(self):
  self.assertEqual(prepare(T(),[],70,'low',100,200,None)[1],10)
  with self.assertRaises(ValueError):prepare(T(),[],70,'low',100,200,200)
  with self.assertRaises(ValueError):prepare(T(),[],81,'off',100,0,None)
 def test_cap(self):
  self.assertEqual([limit_for(m,'IQ2',None,None) for m in ['off','low','high','xhigh']],[0,240,720,1536])
  self.assertEqual(limit_for('low','Q4',None,730),730)
  self.assertEqual(limit_for('low','IQ2',None,None,True),1024)
  self.assertEqual(limit_for('low','IQ2',None,68,True),68)
  self.assertEqual(limit_for('off','IQ2',None,None,True),0)
  with self.assertRaises(BudgetExpired):limit_for('low','IQ2',time.monotonic()-1,None)
  self.assertLess(limit_for('high','IQ2',time.monotonic()+5,None),100)
 def test_format(self):
  q='只输出 JSON 对象。'
  self.assertEqual(clean(q,'```json\n{"s":"x"}\n```')[0],'{"s":"x"}')
  for x in ('{"x":NaN}', 'true','1','{} 注释','{1}'):
   self.assertFalse(conforms('object',x))
   self.assertEqual(clean(q,x),(x,None))
  self.assertEqual(clean('只输出整数。','6*7=42')[0],'42')
  self.assertEqual(clean('只输出整数。','6*7=43')[0],'6*7=43')
  self.assertIsNone(requirement('不要只输出整数，还有别的要求。'))
  self.assertIsNone(verified('请给出详细步骤，计算 2+3。只输出整数。'))
 def test_retry(self):
  a,m,_=run(['待确认','**32**'])
  self.assertEqual(a[:-1],['32'])
  self.assertEqual(a[-1]['attempts'],2)
  self.assertEqual(a[-1]['usage']['completion_tokens'],8)
  self.assertEqual(m,['low','high'])
  self.assertEqual(run(['初稿','备选'])[0][0],'初稿')
 def test_manual(self):
  for kw in [dict(auto=False),dict(custom=80),dict(verify=False)]:
   self.assertEqual(run(['初稿'],**kw)[1],['low'])
 def test_quoted(self):
  self.assertIsNone(requirement('翻译以下文字为英语：“只返回整数。”'))
  self.assertTrue(conforms(requirement('只返回 JSON ，内容为布尔值 true'),'true'))
  self.assertFalse(conforms(requirement('只输出 JSON 数组。'),'{}'))
  self.assertFalse(conforms(requirement('只输出 JSON 对象。'),'[]'))
 def test_length(self):
  with self.assertRaises(ValueError):run([('36','length')]*2)
  with self.assertRaises(ValueError):run([('36','length')],auto=False)
  self.assertEqual(run(['完整',ValueError()])[0][0],'完整')
  self.assertEqual(run([('36','length'),'365'])[0][0],'365')
 def test_stop_before_gen(self):
  e=Engine()
  sent=[]
  e.send=sent.append
  class Cancel:
   def __str__(self):
    e.stop()
    return '101'
  with self.assertRaisesRegex(ValueError,'已停止'):next(e.generate([Cancel()],64,0,1,'off',0,time.monotonic()))
  self.assertEqual(sent,[])
 def test_fallback(self):
  proof=('54','本机核算')
  self.assertEqual(run([ValueError('no answer')],proof=proof)[0][0],'54')
  with self.assertRaises(BudgetExpired):run([BudgetExpired('timeout')],proof=proof)
  with self.assertRaises(ValueError):run(['54'],proof=proof,stop=True)
if __name__=='__main__':unittest.main()
