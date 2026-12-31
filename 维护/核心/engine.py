import os,sys,pathlib,threading,time,subprocess,ctypes as ct,queue,codecs,logging,json
from qtoken import Tokenizer

from models import MODELS,ROOT
import hashlib
MODEL_ID='IQ2'
# Exact 16 MiB header digests verified to contain identical complete tokenizer metadata.
# Unknown revisions must build their own tables; never reuse model state or text.
SAME_VOCAB=frozenset(('ade2830dc4b78268a951a99de04b8d2270b793b8beb1b094741235c229aef0ec', '73863e18ccb12fa05915ef687d5b6fc8281de34598cd8a4a35a159d16ed7c2de'))
def can_share(previous,new):
    return previous in MODELS and all(MODELS[k][0][2] in SAME_VOCAB for k in (previous,new))

def choose_cpu(key,ctx,requested):
    if '--baseline' in sys.argv or key!='IQ2' or ctx!=4096:return 'baseline'
    if requested=='auto':
        return 'wide' if '--wide' in sys.argv or (ROOT/'配置/wide-default.txt').is_file() else 'baseline'
    return requested
def installed(key):
    try:return all(pathlib.Path(name).stat().st_size==size for name,size,h in MODELS[key])
    except OSError:return False
def validate(key):
    if any(not (ROOT/'engine'/f).is_file() for f in ('cudart64_13.dll','cublas64_13.dll','cublasLt64_13.dll')):
        raise ValueError('请在「模型管理」中安装 NVIDIA 运行库')
    for filename,size,digest in MODELS[key]:
        p=pathlib.Path(filename)
        if not p.is_file() or p.stat().st_size!=size:raise ValueError('分片缺失或大小错误 '+p.name)
        with p.open('rb') as f:
            if hashlib.sha256(f.read(16777216)).hexdigest()!=digest:raise ValueError('模型或词表标识不匹配')
    return pathlib.Path(MODELS[key][0][0])
(ROOT/'engine/cache').mkdir(parents=True,exist_ok=True)
os.chdir(ROOT)
(ROOT/'用户数据/日志').mkdir(exist_ok=True)
logging.basicConfig(filename=ROOT/'用户数据/日志/servicefast.log',encoding='utf8',level=logging.INFO,format='%(asctime)s %(message)s')
os.environ.update(STRATA_POLY_STAGE_LEND_DECODE='1',STRATA_PLE_THREADS='6',STRATA_COLD_POOL='1',STRATA_COLD_LUT_CACHE='off',CUDA_CACHE_PATH=str(ROOT/'engine/cache/cuda'))
os.environ.pop('BFE_PROFILE_PHASE',None)
os.environ.pop('BFE_CHECK_DQ',None)
import shutil
class GPU:
    def __init__(self):
        self.lib=ct.WinDLL('nvml.dll')
        self.ptr=ct.c_void_p()
        if self.lib.nvmlInit_v2() or self.lib.nvmlDeviceGetHandleByIndex_v2(0,ct.byref(self.ptr)):raise RuntimeError('无法读取 NVIDIA 显存')
    def memory(self):
        a=(ct.c_ulonglong*3)()
        if self.lib.nvmlDeviceGetMemoryInfo(self.ptr,ct.byref(a)):raise RuntimeError('显存查询失败')
        return a[0]>>20,a[1]>>20

def use_checkpoint(key,ctx,cpu,requested=None):
    # Fixed allocation: reserve 128 MiB per in-memory checkpoint from the expert pool.
    return key=='IQ2' and ctx==4096 and cpu=='wide' and '--no-checkpoint' not in sys.argv and (
        requested if requested is not None else '--checkpoint' in sys.argv or (ROOT/'配置/checkpoint-default.txt').is_file())

def reserve():
    try:return max(0,min(2048,int((ROOT/'配置/reserve-mib.txt').read_text(encoding='utf-8-sig').strip())))
    except (ValueError,OSError):return 0

class BudgetExpired(ValueError):
    pass

class Engine:
    def __init__(self):
        self.lock=threading.Lock();self.cancel=threading.Event();self.key='none';self.ctx=4096;self.cpu='baseline';self.checkpoint=False
        self.port_lock=threading.RLock()
        self.closing=threading.Event()
        self.proc=self.gpu=self.tokenizer=None
        self.status='loading';self.mode='none';self.reason='正在初始化'
        self.progress='';self.pressure=False;self.last_down=0;self.retry=0
    def health(self):
        total,free=self.gpu.memory() if self.gpu else (0,0)
        current=self.status
        if current=='ready' and self.lock.locked():current='loading'
        return dict(app='Fusion',edition='Current',build='Desk',pid=os.getpid(),checkpoint=self.checkpoint,cpu_schedule=self.cpu,mode=self.mode,status=current,reason=self.reason,free_mib=free,total_mib=total,reserve_mib=reserve(),progress=self.progress,context=self.ctx,model=self.key if self.proc else "none")
    def send(self,s):
        with self.port_lock:
            self.proc.stdin.write((s+'\n').encode());self.proc.stdin.flush()
    def stop(self):
        with self.port_lock:
            self.cancel.set()
            if self.status=='generating':
                try:self.send('STOP')
                except Exception:pass
    def unload(self):
        p=self.proc
        if p:
            if p.poll() is None:
                try:self.send('QUIT');p.wait(timeout=5)
                except Exception:
                    if p.poll() is None:p.kill();p.wait(timeout=6)
            self.proc=None
            time.sleep(.5)
        self.mode='none'
    def read(self,timeout):
        try:l=self.lines.get(timeout=timeout)
        except queue.Empty:raise RuntimeError('引擎响应超时')
        if not l or l.startswith('ERR'):
            raise RuntimeError('引擎意外退出或显存不足')
        return l
    def start(self,mode,reason):
        self.status='loading';self.reason=reason;self.progress=""
        self.unload()
        if self.closing.is_set():raise RuntimeError('服务已关闭')
        high=mode=='high'
        if high and self.gpu.memory()[1]-reserve()<4032:
            high=False;mode='balanced';self.reason='剩余显存低于 4032 MiB，切换到均衡版'
        self.mode=mode
        if not high:self.last_down=time.monotonic()
        exe='engine/wide.exe' if self.cpu=='wide' else 'engine/strata-poly.exe'
        env=dict(os.environ,BFF_WIDE='1' if self.cpu=='wide' else '0',STRATA_LAB_IQ2_SM75_THREADS='0')
        self.checkpoint=use_checkpoint(self.key,self.ctx,self.cpu,self.checkpoint)
        for name in tuple(env):
            if name.startswith(('STRATA_POLY_CONV_DISK','STRATA_SHARED_PREFIX','STRATA_POLY_SHARED_PREFIX')):env.pop(name)
        if self.checkpoint:env['STRATA_NO_SPILL']='1'
        cmd=[str(ROOT/exe),'--model',MODELS[self.key][0][0],'--serve','--max-context',str(self.ctx),'--threads','6','--prompt-cache','2' if self.checkpoint=='branch' else '1' if self.checkpoint else '0','--prompt-batch','64' if self.ctx==4096 else ('512' if self.ctx<=8192 else '1024'),'--stage-mib','128','--vram-reserve-mib','512','--max-vram-mib','3904' if high else '3584','--ple-direct','--kv','q8_0','--eos-ids','248046,248044','--no-draft','--ram-experts-mib','1792' if self.checkpoint=='branch' else '1920' if self.checkpoint else '2048']
        if self.checkpoint:
            cmd+=['--checkpoint-dtype','f32','--conversation-cache-mib','0','--shared-prefix-mib','0','--radix-prefix' if self.checkpoint=='branch' else '--no-radix-prefix']
        if self.ctx>65536:cmd+=['--kv-resident','65536']
        working=ROOT/'engine/cache/fast.prof'
        shutil.copyfile(ROOT/'配置/zh-holdout.prof',working)
        cmd+=['--expert-profile',str(working)]
        if high:cmd+=['--expert-swaps','128']
        logging.info('loading %s free=%s reason=%s',mode,self.gpu.memory()[1],self.reason)
        with open(ROOT/'用户数据/日志/enginefast.log','ab') as f:
            p=self.proc=subprocess.Popen(cmd,env=env,stdin=-1,stdout=-1,stderr=f,creationflags=0x8000000)
        q=self.lines=queue.Queue()
        def reader():
            try:
                while line:=p.stdout.readline():q.put(line.decode('utf8','replace').strip())
            finally:q.put('')
        threading.Thread(target=reader,daemon=True).start()
        while not self.read(240).startswith('READY'):pass
        logging.info('ready %s free=%s',mode,self.gpu.memory()[1])
        self.pressure=False;self.status='ready'
    def switch(self,key,ctx,balanced=False,schedule='auto',prefix=None):
        cpu=choose_cpu(key,ctx,schedule)
        cp=use_checkpoint(key,ctx,cpu,prefix)
        if self.proc and self.proc.poll() is None and (key,ctx,cpu,cp)==(self.key,self.ctx,self.cpu,self.checkpoint) and not balanced:return
        t=time.monotonic()
        path=validate(key)
        checked=time.monotonic()
        shared=self.tokenizer is not None and (self.key==key or can_share(self.key,key))
        # First load only: initialize the verified tokenizer during model startup.
        pending=None
        if self.tokenizer is None and self.key=='none' and '--serial-load' not in sys.argv:
            from concurrent.futures import ThreadPoolExecutor
            with_pool=ThreadPoolExecutor(max_workers=1)
            pending=with_pool.submit(Tokenizer,path)
            token=None
        else:token=self.tokenizer if shared else Tokenizer(path)
        if self.tokenizer is not None and self.key!=key:Tokenizer.word.cache_clear()
        logging.info('model=%s check_ms=%.2f sync_tokenizer_ms=%.2f shared=%s overlap=%s',key,(checked-t)*1000,(time.monotonic()-checked)*1000,shared,pending is not None)
        old=(self.key,self.ctx,self.tokenizer,self.cpu,self.checkpoint) if self.proc and self.proc.poll() is None else None
        self.status='loading'
        self.unload()
        self.key,self.ctx,self.tokenizer,self.cpu,self.checkpoint=key,ctx,token,cpu,cp
        def launch(mode,reason):
            self.start(mode,reason)
            if pending is not None:
                at=time.monotonic()
                self.tokenizer=pending.result(timeout=30)
                logging.info('tokenizer_join_ms=%.3f',1000*(time.monotonic()-at))
        try:
            free=self.gpu.memory()[1]-reserve()
            if free<3500:raise RuntimeError('可用显存不足 3500 MiB')
            if not balanced and free>=4032:
                try:return launch('high','高速模式')
                except Exception:self.unload()
            try:launch('balanced','均衡模式 · 显存回退')
            except Exception:
                if self.cpu!='wide':raise
                self.unload();self.cpu='baseline'
                launch('balanced','分块引擎未能加载，已恢复原引擎')
        except Exception as e:
            self.unload()
            if old and not self.closing.is_set():
                self.key,self.ctx,self.tokenizer,self.cpu,self.checkpoint=old
                try:self.start('balanced','切换失败，已恢复原模型')
                except Exception:self.unload()
            if not self.proc:self.status='error';self.reason=str(e)
            raise RuntimeError(f'{key} 加载失败，{self.reason}') from e
        finally:
            if pending is not None:with_pool.shutdown(wait=True)
    def watch(self):
        low=0
        while not self.closing.is_set():
            if self.lock.acquire(False):
                try:
                    if not self.gpu:self.gpu=GPU()
                    if self.proc and self.proc.poll()!=None:self.unload()
                    if not self.proc and time.monotonic()>=self.retry:
                        initial=self.key if self.key!='none' else ('Q4' if not installed('IQ2') and installed('Q4') else 'IQ2')
                        self.switch(initial,self.ctx,schedule=self.cpu if self.key!='none' else 'auto',prefix=self.checkpoint if self.key!='none' else None)
                    elif self.proc:
                        low=low+1 if self.gpu.memory()[1]-reserve()<320 else 0
                        if low>=3 and self.mode=='high':self.switch(self.key,self.ctx,True,self.cpu,self.checkpoint);low=0
                except Exception as e:
                    if not self.proc:self.status='error';self.reason=str(e)
                    self.retry=time.monotonic()+30
                finally:self.lock.release()
            self.closing.wait(1)
    def generate(self,ids,n,temp,top_p,effort,budget,start,*,controlled=False,deadline=None,seed=None):
        if deadline is not None and time.monotonic()>=deadline:raise BudgetExpired('本轮时间已用完，未产生完整答案')
        if self.cancel.is_set():raise ValueError('已停止')
        hidden=effort!='off'
        # Only mark a verified prompt boundary; never pass a history splice or a saved answer.
        boundary=(len(ids)-1)//64*64
        mark=f'prefix_at={boundary} ' if self.checkpoint=='branch' and boundary>=192 else ''
        # An open thinking frame must be closed by the engine before decoding visible text.
        # The end marker is charged to the reasoning budget. Legacy calls remain unchanged.
        if controlled and hidden:
            mark+=f'think_initially_open=1 think_end_ids=248069 think_budget={max(0,budget-1)} think_soft_ratio=1 think_soft_bias=0 '
        if seed is not None:mark+=f'seed={int(seed)} '
        command=f'GEN {n+budget} temperature={temp} top_p={top_p} '+mark+','.join(map(str,ids))
        with self.port_lock:
            if self.cancel.is_set():raise ValueError('已停止')
            if deadline is not None and time.monotonic()>=deadline:raise BudgetExpired('本轮时间已用完')
            self.status='generating';self.progress='正在读取上下文'
            self.send(command)
        decoder=codecs.getincrementaldecoder('utf-8')('replace')
        thought=answer=0
        first=None;cut=None
        while True:
            left=3600-(time.monotonic()-start)
            if left<=0:raise RuntimeError('请求超过一小时')
            if deadline is None:
                l=self.read(min(left,180))
            else:
                remaining=deadline-time.monotonic()
                if remaining<=0:
                    if not cut:self.send('STOP')
                    cut='timeout'
                    if remaining<-2:
                        # Only our child can hold the unfinished protocol, never pass it to the next request.
                        if self.proc and self.proc.poll() is None:self.proc.kill()
                        self.unload();self.status='loading';self.progress=''
                        raise BudgetExpired('本轮超时，已中止并释放当前任务')
                    remaining=2+remaining
                try:l=self.read(max(.005,min(left,remaining,180)))
                except RuntimeError:
                    if time.monotonic()>=deadline and (self.proc is None or self.proc.poll() is None):continue
                    raise
                if cut!='timeout' and time.monotonic()>=deadline and not l.startswith('DONE '):continue
            if l.startswith('PP '):
                z=l.split();self.progress=f'已读取 {z[1]} / {z[2]} token'
            elif l.startswith('T ') and not cut and not self.cancel.is_set():
                i=int(l[2:])
                if i in (248044,248046):continue
                if hidden:
                    thought+=1
                    self.progress=f'思考中 · {thought} / {budget}'
                    if i==248069:hidden=False
                    elif thought>=budget:cut='thinking';self.send('STOP')
                    continue
                if i in (248068,248069):
                    cut='invalid';self.send('STOP');continue
                answer+=1
                text=decoder.decode(self.tokenizer.raw[i])
                if text:
                    if first is None:first=round(time.monotonic()-start,3)
                    self.progress=f'回答中 · {answer} / {n}'
                    yield text
                if answer>=n and budget>thought:cut='length';self.send('STOP')
            elif l.startswith('DONE '):
                self.status='ready';self.progress=''
                if self.cancel.is_set():raise ValueError('已停止')
                if cut=='timeout' or deadline is not None and time.monotonic()>=deadline:
                    raise BudgetExpired('本轮超时，未产生完整答案')
                if ' nonfinite ' in l:raise ValueError('模型返回无效数值，请重试')
                if hidden or cut=='thinking':raise ValueError('思考预算内未生成最终答案，请增加预算或关闭思考')
                if cut=='invalid' or not answer:raise ValueError('没有有效答案，请重试')
                z=l.split();k=int(z[1]);ms=float(z[4])
                yield dict(budget_reached=bool(controlled and thought and thought>=budget),finish='length' if cut or z[5]=='length' else 'stop',usage=dict(prompt_tokens=len(ids),reused_tokens=int(z[8]) if len(z)>8 else 0,completion_tokens=k,total_tokens=k+len(ids),thinking_tokens=thought,answer_tokens=answer),timings=dict(predicted_n=k,predicted_per_second=round(max(k-1,0)*1000/max(ms,.01),3),prompt_ms=float(z[3]),predicted_ms=ms,first_s=first,elapsed_s=round(time.monotonic()-start,3)))
                return
