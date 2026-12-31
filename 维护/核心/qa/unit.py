import sys,unittest
sys.path.insert(0,str(__import__('pathlib').Path(__file__).resolve().parents[1]))
from assist import *
from engine import *
from unittest.mock import Mock
class Tests(unittest.TestCase):
 def test_calc(self):
  for e,v in [('0.1+0.2','3/10'),('2^(-3)','1/8'),('5÷(2+3)','1'),('−3×4','-12')]:self.assertEqual(calc(e),v)
  for e in ('1/0','1<<3','2**9','1+1\n+1','9'*40,'10**8**8','(2+3).__class__','abs(-1)','1+'*60+'1'):
   with self.assertRaises(ValueError):calc(e)
 def test_check(self):
  m=[dict(role='user',content='引用“薄荷”。只输出JSON')]
  self.assertIn('引文均见于输入',check(m,'{"a":"“薄荷”"}',None))
  self.assertIn('部分引文未在输入中找到',check(m,'“错误”',None))
  self.assertTrue(any('不一致' in s for s in check(m,'8','7')))
  self.assertTrue(any('不成立' in s for s in check(m,'12+2=15',None)))
 def test_switch(self):
  e=Engine();e.gpu=Mock();e.gpu.memory.return_value=(6144,5000)
  e.key='IQ2';e.proc=Mock();e.proc.poll.return_value=None;e.tokenizer=Mock()
  e.unload=Mock();e.start=Mock(side_effect=[RuntimeError(),RuntimeError(),None])
  e.ctx=8192
  with self.assertRaises(RuntimeError):e.switch('IQ2',4096,schedule='baseline')
  self.assertEqual((e.key,e.ctx),('IQ2',8192));self.assertEqual(e.start.call_count,3)
 def test_wide_fallback(self):
  e=Engine();e.gpu=Mock();e.gpu.memory.return_value=(6144,5000)
  e.key='IQ2';e.ctx=8192;e.proc=Mock();e.proc.poll.return_value=None;e.tokenizer=Mock()
  e.unload=Mock();e.start=Mock(side_effect=[RuntimeError(),RuntimeError(),None])
  e.switch('IQ2',4096,schedule='wide')
  self.assertEqual((e.cpu,e.ctx,e.start.call_count),('baseline',4096,3))
 def test_share(self):
  self.assertFalse(can_share('none','Q4'))
  for key in MODELS:
   self.assertTrue(can_share('IQ2',key))
   self.assertFalse(use_checkpoint(key,8192,'wide'))
  from unittest.mock import patch
  with patch.dict(MODELS,{'other':[['unknown',0,'not validated']]}):
   self.assertFalse(can_share('IQ2','other'))
 def test_checkpoint(self):
  self.assertEqual(use_checkpoint('IQ2',4096,'wide','branch'),'branch')
  self.assertTrue(use_checkpoint('IQ2',4096,'wide',True))
  for ctx in [8192,32768,65536,131072,262144]:
   self.assertFalse(use_checkpoint('IQ2',ctx,'wide',True))
  self.assertFalse(use_checkpoint('Q4',4096,'wide',True))
  self.assertEqual(list(MODELS),['IQ2','Q4'])
  self.assertFalse(use_checkpoint('IQ2',4096,'baseline',True))
 def test_budget(self):
  e=Engine();e.send=Mock();e.tokenizer=Mock();e.tokenizer.raw={1:b'secret',2:b'ok'}
  e.read=Mock(side_effect=['T 1','T 248069','T 2','DONE 3 2 3 4 stop'])
  x=list(e.generate([1],10,0,1,'low',5,time.monotonic()))
  self.assertEqual(x[0],'ok');self.assertEqual(x[-1]['usage']['thinking_tokens'],2)
  e.read=Mock(side_effect=['T 1','T 2','DONE 2 2 3 4 length'])
  with self.assertRaises(ValueError):list(e.generate([1],10,0,1,'high',1,time.monotonic()))
if __name__=='__main__':unittest.main()
