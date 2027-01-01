"""Desktop smoke tests. No inference unless --real is explicitly supplied."""
import os,sys,time,subprocess,pathlib,ctypes,threading,base64,json,http.server,urllib.request,socket,argparse
import websocket
ROOT=pathlib.Path(__file__).resolve().parents[2]
exe=ROOT/'Qwen4-2060.exe'
def available():
    with socket.socket() as sock:
        sock.bind(('127.0.0.1',0))
        return sock.getsockname()[1]
args=argparse.ArgumentParser()
args.add_argument('--real',action='store_true',help='start the actual desktop with local core; serial test only')
args.add_argument('--cdp',type=int,default=0)
config=args.parse_args()
debug=config.cdp or available()
port=18087 if config.real else 19087
site=f'http://127.0.0.1:{port}'
data=ROOT/'work'/'desktop'/f'qa-{debug}'
if not (1024<=debug<=65535) or debug in (18087,19087):raise ValueError('unusable CDP port')
data.mkdir(exist_ok=False,parents=True)
print('QA',data,flush=True)
class Mock(http.server.BaseHTTPRequestHandler):
    def log_message(self,*a):pass
    def reply(self,obj,status=200):
        d=json.dumps(obj).encode()
        self.send_response(status);self.send_header('Content-Type','application/json');self.send_header('Content-Length',str(len(d)));self.end_headers();self.wfile.write(d)
    def do_GET(self):
        if self.path=='/health':self.reply(dict(status='idle',build='Desk',pid=os.getpid()))
        else:self.reply({},404)
    def do_POST(self):
        query=json.loads(self.rfile.read(int(self.headers['Content-Length'])))
        if self.path!='/v1/chat/completions':self.reply(dict(ok=True));return
        content=query['messages'][-1]['content']
        if content=='error':self.reply(dict(error=dict(message="失败样本")),400);return
        self.send_response(200);self.send_header('Content-Type','text/event-stream');self.end_headers()
        if content.startswith('请写一篇'):time.sleep(2);return
        for frame in [dict(choices=[dict(delta=dict(content='4'))]),dict(choices=[dict(delta=dict(content='2'),finish_reason='length' if content=='short' else 'stop')]),dict(usage=dict(total_tokens=19),model=query['model']),'[DONE]']:
            line='data: '+(frame if isinstance(frame,str) else json.dumps(frame))+'\n\n'
            self.wfile.write(line.encode());self.wfile.flush();time.sleep(.02)
env=dict(os.environ,QWEN4_QA_CDP=str(debug),QWEN4_QA_FILES='1')
env.pop('QWEN4_QA_API',None)
if not config.real:
    env['QWEN4_QA_API']=str(port)
    mock=http.server.ThreadingHTTPServer(('127.0.0.1',port),Mock)
    threading.Thread(target=mock.serve_forever,daemon=True).start()
opener=urllib.request.build_opener(urllib.request.ProxyHandler({}))
def start():
    global p,ws,seq
    p=subprocess.Popen([str(exe)],cwd=ROOT,env=env)
    t=time.monotonic();tab=None
    while time.monotonic()-t<85 and p.poll() is None:
        try:
            with opener.open(f'http://127.0.0.1:{debug}/json/list',timeout=1) as f:
                tab=next((v for v in json.load(f) if v['url']==site+'/desktop' and v['type']=='page'),None)
            if tab:break
        except Exception:pass
        time.sleep(.2)
    if not tab:
        err=data/'error.txt'
        raise RuntimeError(err.read_text('utf8') if err.exists() else f'Desktop process {p.pid} exit {p.poll()}')
    if env.get('QWEN4_QA_BACKGROUND')=='1':
        # Only move the temporary test window, never a user's existing instance.
        user=ctypes.windll.user32
        @ctypes.WINFUNCTYPE(ctypes.c_bool,ctypes.c_void_p,ctypes.c_void_p)
        def position(h,param):
            pid=ctypes.c_ulong();user.GetWindowThreadProcessId(h,ctypes.byref(pid))
            if pid.value==p.pid and user.IsWindowVisible(h):
                user.SetWindowPos(ctypes.c_void_p(h),1,-8000,-8000,0,0,0x11)
            return True
        user.EnumWindows(position,0)
    ws=websocket.create_connection(tab['webSocketDebuggerUrl'],timeout=10,suppress_origin=True)
    seq=0;send('Runtime.enable');send('Page.enable')
    wait("typeof job!=='undefined' && $('status').textContent!=='正在连接' && canSend()",230)
def send(method,**params):
    global seq
    seq+=1
    ws.send(json.dumps(dict(id=seq,method=method,params=params)))
    while True:
        msg=json.loads(ws.recv())
        if msg.get('method')=='Runtime.exceptionThrown':
            print('JS error',str(msg['params'])[:1200])
        if msg.get('id')==seq:
            if msg.get('error'):raise RuntimeError(msg['error'])
            return msg['result']
def js(expr):
    obj=send('Runtime.evaluate',expression=expr,awaitPromise=True,returnByValue=True)
    if 'exceptionDetails' in obj:raise RuntimeError(obj['exceptionDetails'])
    return obj['result'].get('value')
def wait(expr,timeout=8):
    t=time.monotonic()
    while time.monotonic()-t<timeout:
        if js(expr):return
        time.sleep(.15)
    raise TimeoutError((expr,js("[document.title, $('status').textContent, $('alert').textContent, $('fileError').textContent, $('toast').textContent]")))
def shot(name):
    response=send('Page.captureScreenshot',format='png')
    (data/(name+'.png')).write_bytes(base64.b64decode(response['data']))
def close():
    global p
    if not p or p.poll()!=None:return
    user32=ctypes.windll.user32
    @ctypes.WINFUNCTYPE(ctypes.c_bool,ctypes.c_void_p,ctypes.c_void_p)
    def callback(h,param):
        proc=ctypes.c_ulong()
        user32.GetWindowThreadProcessId(h,ctypes.byref(proc))
        if proc.value==p.pid and user32.IsWindowVisible(h):user32.PostMessageW(h,16,0,0)
        return True
    if 'ws' in globals():ws.close()
    user32.EnumWindows(callback,0)
    p.wait(35)
    assert p.returncode==0,p.returncode
def ask(s,check='!job',timeout=120):
    js("input.value="+json.dumps(s)+";input.oninput();$('submit').click();void 0")
    wait(check,timeout)
def setval(id,value):
    js("$('"+id+"').value="+json.dumps(value)+";$('"+id+"').dispatchEvent(new Event('change'))")
legacy={'chats':[dict(id='legacy',title='旧记录',messages=[dict(role='user',content='旧问题'),dict(role='assistant',content='<img src=x onerror=alert(1)>',reasoning_content='ignore')],draft='草稿')],'selected':'legacy','settings':dict(model='Q4',context=8192,reasoning_effort='high',calculator=False,verify=False,cpu_schedule='baseline',prefix_cache=False,max_tokens=382),'theme':'light'}
def run():
    start()
    if config.real:wait("health.status==='ready'",180)
    result=subprocess.run([str(exe)],env=env,timeout=10);assert result.returncode==0
    assert js("chats.length===1 && !autoSave && !outputPath && $('effort').value==='auto'")
    wait("document.getElementById('card3d').dataset.frames && installed?.IQ2 && !needsSetup",20)
    assert js("document.documentElement.dataset.theme==='light'")
    assert js("strengths.map(x=>x.label).join(',')==='自动,低,中,高,深度'")
    js("$('cardReset').click()")
    wait("$('card3d').dataset.pose==='30.0,24.0'")
    time.sleep(.45)
    shot('home')
    js("$('strengthButton').click()");time.sleep(.3);shot('levels')
    js("$('strengthButton').click();$('theme').click()");time.sleep(.4);shot('dark')
    js("$('theme').click()")
    pt=js("(()=>{let b=$('card3d').getBoundingClientRect();return [b.left+b.width/2,b.top+b.height/2]})()")
    js("$('cardReset').click()")
    wait("$('card3d').dataset.pose==='30.0,24.0'")
    print('initial',js("$('card3d').dataset.pose"),pt,flush=True)
    initial=js("$('card3d').dataset.pose")
    def drag(dx,dy):
        send('Input.dispatchMouseEvent',type='mousePressed',x=pt[0],y=pt[1],button='left',buttons=1,clickCount=1)
        for j in range(1,13):
            send('Input.dispatchMouseEvent',type='mouseMoved',button='left',x=pt[0]+j*dx/12,y=pt[1]+j*dy/12,buttons=1)
            time.sleep(.025)
        send('Input.dispatchMouseEvent',type='mouseReleased',x=pt[0]+dx,y=pt[1]+dy,button='left',clickCount=1)
        time.sleep(.4)
    width,height=js("(()=>{let r=$('card3d').getBoundingClientRect();return [r.width,r.height]})()")
    def currentPose():
        a,b=map(float,js("$('card3d').dataset.pose").split(','))
        x,y,zoom=map(float,js("$('card3d').dataset.pivot").split(','))
        loc=js("(()=>{let r=$('card3d').getBoundingClientRect();return [r.left+r.width/2,r.top+r.height/2]})()")
        assert x==y==.5 and abs(zoom-1/274)<.000001 and max(abs(u-v) for u,v in zip(pt,loc))<.15
        return a,b
    def checkPose(a,b):
        pose=currentPose()
        assert all(abs((u-v+180)%360-180)<1.4 for u,v in zip((a,b),pose)),(a,b,pose)
    def resetPose():
        js("$('cardReset').click()")
        wait("$('card3d').dataset.pose==="+json.dumps(initial))
    for name,a,b in [('front',0,0),('rotate',-146,15),('ports',77,-12),('rear',180,0),('top',0,90),('bottom',0,-90),('right',-90,0),('left',90,0)]:
        drag((a-30)*width/320,(b-24)*height/240);checkPose(a,b)
        shot(name);resetPose()
    for i in range(3):
        drag(120*width/320,0);checkPose(30+(i+1)*120,24)
    resetPose()
    for i in range(3):
        drag(0,120*height/240);checkPose(30,24+(i+1)*120)
    resetPose()
    drag(56,35)
    send('Input.dispatchMouseEvent',type='mousePressed',x=pt[0],y=pt[1],button='left',buttons=1,clickCount=2)
    send('Input.dispatchMouseEvent',type='mouseReleased',x=pt[0],y=pt[1],button='left',clickCount=2)
    wait("$('card3d').dataset.pose==="+json.dumps(initial))
    frames=js("$('card3d').dataset.frames");time.sleep(.35)
    assert frames==js("$('card3d').dataset.frames")
    print('PASS 3D mesh, light theme, effort names, six views, full yaw + pitch, fixed pivot and zoom, double click reset, idle',js("$('card3d').dataset.triangles"),frames,flush=True)
    js("$('modelManager').click()");wait("$('modelDialog').open")
    shot('models');js("$('setupClose').click()")
    send('Emulation.setDeviceMetricsOverride',width=390,height=820,deviceScaleFactor=1,mobile=False)
    time.sleep(.5);shot('mobile')
    assert js("document.documentElement.scrollWidth<=390")
    send('Emulation.clearDeviceMetricsOverride');time.sleep(.35)
    js("$('filesButton').click()");shot('files')
    js("$('fileDone').click()")
    for mode in ('off','low','high','xhigh','auto'):
        js("$('strengthButton').click();document.querySelector('[data-effort="+mode+"]').click()")
        assert js("$('effort').value")==mode
    assert js("Array.from($('model').options,x=>x.value).join(',')==='IQ2,Q4'")
    js("preferences({model:'Q4'});preferences({model:'IQ3'},true)")
    assert js("settings().model==='IQ2'")
    js("$('api').click()")
    assert js("$('endpoint').textContent.includes('IQ2 / Q4')&&!$('endpoint').textContent.includes('IQ3')")
    js("$('cancel').click()")
    for model in ('Q4','IQ2'):
        setval('model',model);assert js('settings().model')==model
    js("$('budget').click();$('prefix').value='branch';$('cpu').value='wide';$('apply').click()")
    assert js("settings().prefix_cache==='branch' && settings().cpu_schedule==='wide'")
    js("$('budget').click();$('prefix').value='auto';$('cpu').value='auto';$('apply').click()")
    print('PASS startup, duplicate window, model, efforts, cache, schedule',flush=True)
    out=data/'输出';out.mkdir()
    text=data/'输入.txt';text.write_bytes(b'\xff\x80')
    # Use a known draft in the temporary QA profile. An invalid attachment must preserve it.
    js("input.value='QA draft';input.oninput();$('inputFile').click()")
    wait("problem.includes('UTF-8') && input.value==='QA draft'")
    js("input.value='';input.oninput()")
    text.write_text('6*7',encoding='utf-8-sig')
    js("$('inputFile').click()");wait("input.value==='6*7'")
    js("$('filesButton').click();$('chooseFolder').click()");wait('!!outputPath')
    js("$('autoSave').click();$('fileDone').click();$('submit').click()")
    wait("!job && chat.messages.length===2 && $('toast').textContent.includes('自动保存完成')",140)
    answer=js("chat.messages.at(-1).content")
    files=list(out.glob('*.md'));assert len(files)==1 and '42' in answer and files[0].read_text('utf8')==answer,answer
    js("document.querySelector('.exportAnswer').click()");wait("$('toast').textContent.startsWith('已保存')")
    assert len(list(out.glob('*.md')))==2
    shot('answer')
    print('PASS invalid/valid UTF-8, stream, unique automatic and manual files',flush=True)
    if not config.real:
        out.rename(data/'暂移')
        ask('error');assert js("problem.includes('失败样本')&&chat.messages.length===2")
        ask('short');assert js("chat.messages.at(-1).note.includes('长度上限')")
        ask('folder-missing');wait("problem.includes('未能保存')&&chat.messages.at(-1).content==='42'")
        (data/'暂移').rename(out)
        assert len(list(out.glob('*.md')))==2
        print('PASS error, truncation, missing directory',flush=True)
    js("$('new').click()")
    ask('请写一篇详细的三千字天文科普文章。','!!job')
    time.sleep(.45);js("$('submit').click()");wait("!job&&problem.includes('停止')",25)
    assert js("chat.messages.length===0&&input.value.startsWith('请写一篇')")
    assert len(list(out.glob('*.md')))==2
    print('PASS cancellation, draft retained',flush=True)
    backup=data/'导入.json';backup.write_text('{"chats":[{"messages":[{"role":"system","content":"invalid"}]}]}','utf8')
    js("$('filesButton').click();$('importBackup').click()")
    wait("$('fileError').textContent.includes('纯文本') && chats.length===2")
    backup.write_text(json.dumps({'bigfatfish.fusion.v1':json.dumps(legacy)}),'utf8')
    js("$('importBackup').click()");wait("$('dialog').open")
    js("$('importWithPrefs').click()")
    assert js("chats.length===3&&chat.title==='旧记录'&&input.value==='草稿'&&!document.querySelector('#log img')&&settings().model==='Q4'&&settings().calculator===false")
    send('Emulation.setDeviceMetricsOverride',width=390,height=744,deviceScaleFactor=1,mobile=False)
    time.sleep(.28);js("$('toast').hidden=true");shot('narrow');assert js("document.documentElement.scrollWidth<=innerWidth")
    js("$('filesButton').click();$('importBackup').click()");wait("$('dialog').open")
    js("$('confirm').click()");assert js("chats.length===3")
    js("$('filesButton').click();$('exportBackup').click()");wait("!$('filePanel').open")
    exported=next(data.glob('Qwen4-备份-*.json'))
    export=json.loads(exported.read_text('utf8'))
    assert len(export['chats'])==3 and 'reasoning_content' not in str(export) and 'autoSave' not in export
    js("input.value='闭窗草稿';input.oninput()")
    close()
    print('PASS migration, merge and deduplication, export, narrow window, close',flush=True)
    time.sleep(1)
    start()
    assert js("chats.length===3&&chat.title==='旧记录'&&input.value==='闭窗草稿'&&settings().model==='Q4'&&settings().reasoning_effort==='high'&&settings().max_tokens===382&&document.documentElement.dataset.theme==='light'&&autoSave&&!!outputPath")
    js("$('filesButton').click();$('autoSave').click();$('fileDone').click()");assert js("!autoSave")
    if config.real:
        js("$('new').click();$('strengthButton').click();document.querySelector('[data-effort=off]').click()")
        for key,ident in [('Q4','FN742'),('IQ2','VC193')]:
            setval('model',key)
            wait("canSend() && !job",100)
            ask('材料代码为 '+ident+'。仅输出材料代码。',timeout=260)
            assert js("chat.messages.at(-1)?.model")==key,js('problem')
            assert ident in js('chat.messages.at(-1).content')
            with opener.open(site+'/health',timeout=3) as f: assert json.load(f)['model']==key
            print('PASS model loaded, generation',key,flush=True)
        with opener.open(site+'/v1/models',timeout=3) as f:
            assert [v['id'] for v in json.load(f)['data']]==['IQ2','Q4']
        import urllib.error
        request=urllib.request.Request(site+'/v1/chat/completions',data=json.dumps(dict(model='IQ3',messages=[dict(role='user',content='Test')])).encode(),headers={'Content-Type':'application/json'})
        try:opener.open(request,timeout=5)
        except urllib.error.HTTPError as exc:
            assert exc.code==404 and json.load(exc)['error']['message']=='请使用 IQ2 或 Q4'
        else:raise AssertionError('retired model accepted')
        print('PASS only IQ2 and Q4 available, IQ3 rejected',flush=True)
    close()
    print('PASS restart, saved theme, full history, settings, auto-save toggle',flush=True)
p=None
if __name__=='__main__':
    try:run()
    finally:
        if p and p.poll() is None:close()
        if not config.real:mock.shutdown()
