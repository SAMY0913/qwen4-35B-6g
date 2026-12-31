from assist import calc,check,expression,route
from models import MODELS
import ctypes as ct,http.server,json,logging,threading,sys,time,uuid,os,pathlib,socket,math
from engine import Engine,ROOT,MODEL_ID,BudgetExpired
from strength import verified,classify,limit_for,prepare,produce
PORT=18087
BASE=f'http://127.0.0.1:{PORT}'
eng=Engine()
def encode(data):return json.dumps(data,ensure_ascii=False,separators=(',',':')).encode()
class Server(http.server.ThreadingHTTPServer):
    allow_reuse_address=False
    daemon_threads=True
    def server_bind(self):
        self.socket.setsockopt(socket.SOL_SOCKET,socket.SO_EXCLUSIVEADDRUSE,1)
        super().server_bind()
class API(http.server.BaseHTTPRequestHandler):
    def log_message(self,*args):pass
    def setup(self):
        super().setup();self.connection.settimeout(30)
    def allowed(self):
        allowed={f'localhost:{PORT}',f'127.0.0.1:{PORT}'}
        return self.headers.get('Host') in allowed and self.headers.get('Origin') in {None,*['http://'+a for a in allowed]}
    def headers_for(self,code,mime,n=None):
        self.send_response(code);self.send_header('Content-Type',mime)
        self.send_header('Cache-Control','no-store');self.send_header('X-Frame-Options','DENY')
        self.send_header('X-Content-Type-Options','nosniff')
        self.send_header('Content-Security-Policy',"default-src 'self'; style-src 'self' 'unsafe-inline'; script-src 'self' 'unsafe-inline'; img-src 'self' data:; frame-ancestors 'none'; object-src 'none'; base-uri 'none'")
        if n is not None:self.send_header('Content-Length',str(n))
        self.end_headers()
    def reply(self,data,code=200):
        b=encode(data);self.headers_for(code,'application/json; charset=utf-8',len(b));self.wfile.write(b)
    def fail(self,code,msg):self.reply({'error':{'message':msg,'type':'invalid_request_error' if code<500 else 'server_error','code':code}},code)
    def do_GET(self):
        if not self.allowed():return self.fail(403,'仅允许本机访问')
        path=self.path.split('?')[0]
        if path=='/health':self.reply(eng.health())
        elif path=='/v1/models':self.reply(dict(object='list',data=[dict(id=key,object='model',created=0,owned_by='local') for key in MODELS]))
        else:self.fail(404,'不存在的接口')
    def do_POST(self):
        if not self.allowed():return self.fail(403,'仅允许本机访问')
        if self.headers.get_content_type()!='application/json':return self.fail(415,'需要 application/json')
        try:
            size=int(self.headers.get('Content-Length',0))
            if not 0<=size<=4194304:return self.fail(413,'请求过大')
            body=json.loads(self.rfile.read(size) or b'{}')
            if not isinstance(body,dict):raise ValueError
        except (ValueError,RecursionError):return self.fail(400,'JSON 格式不正确')
        if self.path=='/shutdown':
            self.reply(dict(ok=True));eng.closing.set();eng.stop();threading.Thread(target=self.server.shutdown,daemon=True).start();return
        if self.path=='/stop':eng.stop();return self.reply(dict(ok=True))
        if self.path!='/v1/chat/completions':return self.fail(404,'不存在的接口')
        key=body.get('model',MODEL_ID)
        if key=='qwen4-local':key='IQ2'
        if key not in tuple(MODELS):return self.fail(404,'请使用 IQ2 或 Q4')
        if body.get('tools') or body.get('stop') or body.get('n',1)!=1 or body.get('response_format',{} ) and body['response_format']!={'type':'text'}:
            return self.fail(400,'仅支持单条文本生成，不支持工具、结构化输出或自定义停止词')
        arrival=time.monotonic()
        if not eng.lock.acquire(timeout=.15 if eng.status=="ready" else 0):return self.fail(429,'引擎正忙，请稍后再试')
        streaming=body.get('stream',False) is True
        sent=False;begun=False;ended=False
        try:
            if not eng.gpu or eng.closing.is_set():return self.fail(503,eng.reason or '服务未就绪')
            try:
                limit=body.get('max_completion_tokens',body.get('max_tokens',1024))
                if limit is None:limit=1024
                if type(limit)!=int or not 1<=limit<=4096:raise ValueError('max_tokens 超出范围')
                temp=float(body.get('temperature') or 0);top=float(body.get('top_p',1))
                if not 0<=temp<=2 or not 0<top<=1:raise ValueError('采样参数无效')
                eng.cancel.clear()
                start=time.monotonic()
                ctx=body.get('context',4096)
                if type(ctx)!=int or ctx not in (4096,8192,32768,65536,131072,262144) or key!='IQ2' and ctx>8192:raise ValueError('该模型不支持此上下文设置')
                messages=body.get('messages')
                if not isinstance(messages,list) or not messages or not isinstance(messages[-1],dict) or not isinstance(messages[-1].get('content'),str):raise ValueError('缺少用户消息')
                q=messages[-1]['content']
                if messages[-1].get('role')!='user':raise ValueError('最后一条须为用户消息')
                if not q.strip():raise ValueError('消息不能为空')
                effort=body.get('reasoning_effort','auto')
                if effort not in ('auto','off','low','high','xhigh'):raise ValueError('思考档位无效')
                verify=body.get('verify',True);assist=body.get('calculator',True)
                if type(verify)!=bool or type(assist)!=bool:raise ValueError('计算器与核验需为布尔值')
                requested=effort
                enhanced=body.get('enhance',False)
                if type(enhanced)!=bool:raise ValueError('enhance 需为布尔值')
                seconds=body.get('time_budget_s')
                if seconds is not None:
                    if type(seconds) not in (int,float) or not .05<=seconds<=900:raise ValueError('time_budget_s 范围为 0.05 至 900 秒')
                    enhanced=True
                deadline=arrival+seconds if seconds is not None else None
                notes=[]
                formula=assist and q.lstrip().startswith(('列式计算：','列式计算:'))
                proof=verified(q) if enhanced and assist and verify and not formula and len(messages)==1 else None
                expr=expression(q)
                direct=bool((expr or proof) and assist and effort in ('auto','off') and len(messages)==1)
                want=calc(expr) if expr and (assist or verify) else None
                exact=proof[0] if proof else want
                if effort=='auto':effort='off' if direct else classify(q) if enhanced else route(q)
                custom=body.get('thinking_budget')
                if 'thinking_budget' in body and (type(custom)!=int or not 1<=custom<=8192):raise ValueError('思考预算应在 1 至 8192 之间')
                budget=0 if effort=='off' else custom or 1024
                if formula:
                    messages=messages[:-1]+[dict(role='user',content=q+'\n只输出一行纯算式，用数字、括号及 + - * / 表达，不含单位、等号、结果或解释。')]
                if want and assist and not direct:
                    messages=[dict(role='system',content='末条算式的精确计算结果为 '+want+'。请按用户要求作答。')]+messages
                schedule=body.get('cpu_schedule','auto')
                if schedule not in ('auto','baseline','wide'):raise ValueError('CPU 调度参数无效')
                prefix=body.get('prefix_cache')
                if prefix is not None and type(prefix)!=bool and prefix!='branch':raise ValueError('prefix_cache 需为布尔值或 branch')
                load_begin=time.monotonic()
                eng.switch(key,ctx,schedule=schedule,prefix=prefix)
                loaded=time.monotonic()
                if enhanced:
                    cap=limit_for(effort,key,deadline,custom,requested=='auto')
                    ids,budget=prepare(eng.tokenizer,messages,limit,effort,ctx,cap,custom)
                    dropped=0
                    if budget<cap:notes.append('已为完整输入和最终答案缩短思考预算')
                    if deadline is not None and time.monotonic()>=deadline:raise BudgetExpired('加载或分词已用完本轮时间')
                else:ids,_,dropped=eng.tokenizer.chat(messages,limit+budget,effort,ctx)
                encoded=time.monotonic()
                if eng.cancel.is_set():raise ValueError('已停止')
                if direct:
                    count=len(eng.tokenizer.encode(exact))
                    if count>limit:raise ValueError('答案预算过小，无法完整显示计算结果')
                    sec=round(time.monotonic()-start,4)
                    output=[exact,dict(finish='stop',usage=dict(prompt_tokens=len(ids),thinking_tokens=0,answer_tokens=count,completion_tokens=count,total_tokens=count+len(ids)),timings=dict(predicted_per_second=0,elapsed_s=sec,first_s=sec,prompt_ms=0,predicted_ms=0))]
                elif enhanced:
                    output=produce(eng,ids,messages,q,effort,limit,budget,temp,top,start,deadline,requested=='auto',proof,notes,verify,formula,custom)
                else:output=eng.generate(ids,limit,temp,top,effort,budget,start)
            except BudgetExpired as e:return self.fail(408,str(e))
            except (ValueError,TypeError,OverflowError) as e:return self.fail(400,str(e))
            rec=dict(id='chatcmpl-'+uuid.uuid4().hex,created=int(time.time()),model=key,object='chat.completion.chunk' if streaming else 'chat.completion')
            texts=[];broken=False;flush_seconds=0.0;first_flush=None
            def event(d):
                nonlocal broken,flush_seconds,first_flush
                if broken:return
                before=time.monotonic()
                try:self.wfile.write(b'data: '+encode(d)+b'\n\n');self.wfile.flush()
                except OSError:broken=True;eng.stop()
                flush_seconds+=time.monotonic()-before
                if first_flush is None and d.get('choices') and d['choices'][0].get('delta',{}).get('content'):
                    first_flush=round((time.monotonic()-arrival)*1000,2)
            if streaming:
                self.headers_for(200,'text/event-stream; charset=utf-8');sent=True
                event(dict(**rec,choices=[dict(index=0,delta=dict(role='assistant'),finish_reason=None)]))
            begun=True
            for x in output:
                if isinstance(x,str):
                    if streaming and not formula:event(dict(**rec,choices=[dict(index=0,delta=dict(content=x),finish_reason=None)]))
                    texts.append(x)
                else:
                    if formula:
                        equation=''.join(texts).strip()
                        try:
                            if x['finish']!='stop':raise ValueError
                            want=calc(equation)
                        except ValueError:raise ValueError('未获得完整可算的式子，请改写题目或直接输入算式')
                        result_text=equation+' = '+want
                        if len(eng.tokenizer.encode(result_text))>limit:raise ValueError('回答预算不足以显示完整等式')
                        texts=[result_text]
                        x['timings']['first_s']=round(time.monotonic()-start,3)
                        if streaming:event(dict(**rec,choices=[dict(index=0,delta=dict(content=result_text),finish_reason=None)]))
                        x['usage']['rendered_tokens']=len(eng.tokenizer.encode(result_text))
                    if eng.cancel.is_set():raise ValueError('已停止')
                    if deadline is not None and time.monotonic()>=deadline:raise BudgetExpired('本轮用时超限，未保存答案')
                    effort=x.pop('effective_effort',effort)
                    budget=x.pop('effective_budget',budget)
                    if enhanced:
                        x.update(strength=requested,time_budget_s=seconds)
                        x.setdefault('attempts',0 if direct else 1)
                    choice=dict(index=0,finish_reason=x.pop('finish'))
                    if streaming:choice['delta']={}
                    else:choice['message']=dict(role='assistant',content=''.join(texts))
                    checks=check(messages,''.join(texts),want) if verify else []
                    if formula:checks=['计算器已求值，模型列式需核对题意']
                    if direct:checks=[proof[1] if proof else '本机计算器 · 精确有理数']
                    if enhanced:
                        if proof and not direct:checks=[c for c in checks if c!='事实和题意未核验']
                        checks=list(dict.fromkeys(notes+checks))
                    ended=True
                    x['timings'].update(queue_ms=round(1000*(start-arrival),3),
                        switch_ms=round(1000*(loaded-load_begin),3),template_ms=round(1000*(encoded-loaded),3),
                        sse_ms=round(flush_seconds*1000,3),first_flush_ms=first_flush)
                    x['timings']['elapsed_s']=round(time.monotonic()-start,4)
                    result=dict(**rec,checkpoint=eng.checkpoint,cpu_schedule=eng.cpu,choices=[choice],**x,dropped_turns=dropped,reasoning_effort=effort,context=ctx,checks=checks,thinking_budget=budget,max_tokens=limit,calculator_used=bool(want and assist),verified_tool=bool(proof))
                    if streaming:
                        event(result)
                        if not broken:self.wfile.write(b'data: [DONE]\n\n')
                    else:self.reply(result)
        except Exception as exc:
            if not ended:
                if begun and eng.status=='generating':
                    eng.status='loading';eng.unload()
                msg=str(exc) if isinstance(exc,(ValueError,RuntimeError)) else '请求失败，请检查本机引擎'
                if sent:event(dict(error=dict(message=msg,code=408 if isinstance(exc,BudgetExpired) else 422)))
                else:self.fail(408 if isinstance(exc,BudgetExpired) else 422 if isinstance(exc,ValueError) else 503,msg)
        finally:
            if ended:eng.status='ready'
            eng.lock.release()
def main():
    try:server=Server(('127.0.0.1',PORT),API)
    except OSError:
        logging.error('Port 18087 in use')
        return
    t=threading.Thread(target=eng.watch,daemon=True);t.start()
    try:server.serve_forever(poll_interval=.2)
    finally:
        eng.closing.set();eng.stop();server.server_close()
        if eng.lock.acquire(timeout=3):
            try:eng.unload()
            finally:eng.lock.release()
        elif eng.proc and eng.proc.poll() is None:eng.proc.kill()
if __name__=='__main__':main()

