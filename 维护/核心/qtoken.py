import struct,heapq,regex,functools

def metadata(model):
    with open(model,'rb') as f:
        def read(c):return struct.unpack('<'+c,f.read(struct.calcsize('<'+c)))[0]
        def string():return f.read(read('Q')).decode()
        def val(t):
            if t==8:return string()
            if t==9:
                st=read('I');n=read('Q');return [val(st) for _ in range(n)]
            return read('B b H h I i f ? s s Q q d'.split()[t])
        if f.read(4)!=b'GGUF':raise ValueError('模型文件格式错误')
        f.seek(16)
        meta={}
        for _ in range(read('Q')):
            k=string();v=val(read('I'))
            if k.startswith('tokenizer.ggml.'):meta[k[15:]]=v
            if 'merges' in meta and 'tokens' in meta:break
        return meta

split=regex.compile(r"(?i:'s|'t|'re|'ve|'m|'ll|'d)|[^\r\n\p{L}\p{N}]?[\p{L}\p{M}]+|\p{N}| ?[^\s\p{L}\p{M}\p{N}]+[\r\n]*|\s*[\r\n]+|\s+(?!\S)|\s+")
class Tokenizer:
    def __init__(self,model):
        meta=metadata(model)
        bs=list(range(33,127))+list(range(161,173))+list(range(174,256))
        rev={chr(b):b for b in bs};rev.update({chr(256+i):b for i,b in enumerate(x for x in range(256) if x not in bs)})
        tokens=meta['tokens']
        self.raw=[bytes(rev[ch] for ch in t) if i<248044 else t.encode() for i,t in enumerate(tokens)]
        self.index={t:i for i,t in enumerate(self.raw[:248044])}
        ids={t:i for i,t in enumerate(tokens)}
        self.rank={}
        for n,pair in enumerate(meta['merges']):
            a,b=pair.split(' ',1)
            self.rank[(ids[a]<<20)+ids[b]]=(n,ids[a+b])
        self.one=[self.index[bytes([b])] for b in range(256)]
        assert ids['<|im_start|>']==248045 and ids['<think>']==248068
    @functools.lru_cache(maxsize=2048)
    def word(self,s):
        b=s.encode()
        if b in self.index:return (self.index[b],)
        ids=[self.one[c] for c in b];n=len(ids)
        nxt=list(range(1,n+1));prev=list(range(-1,n-1));q=[]
        def add(i):
            if i<0 or nxt[i]>=n:return
            p=self.rank.get((ids[i]<<20)+ids[nxt[i]])
            if p:heapq.heappush(q,(p[0],i,nxt[i],p[1],ids[i],ids[nxt[i]]))
        for i in range(n-1):add(i)
        while q:
            _,i,j,z,x,y=heapq.heappop(q)
            if ids[i]!=x or ids[j]!=y or nxt[i]!=j:continue
            ids[i]=z;ids[j]=-1;nxt[i]=nxt[j]
            if nxt[i]<n:prev[nxt[i]]=i
            add(prev[i]);add(i)
        return tuple(i for i in ids if i>=0)
    def encode(self,s):
        return [i for m in split.finditer(s) for i in self.word(m.group())]
    def frame(self,role,body):
        return [248045]+self.encode(role+'\n')+([248068,248069] if role=='assistant' else [])+self.encode(body)+[248046]+self.encode('\n')
    def chat(self,messages,limit,effort="off",context=4096):
        if not isinstance(messages,list) or not messages or len(messages)>512:raise ValueError('需要 1 至 512 条文本消息')
        prefix=self.frame('system',f'Reasoning effort is set to {effort}.')
        turns=[]
        for m in messages:
            if not isinstance(m,dict):raise ValueError('消息格式无效')
            role=m.get('role');body=m.get('content')
            if not isinstance(body,str) or role not in ('system','assistant','user','developer'):raise ValueError('仅支持 system、developer、user 和 assistant 文本消息')
            if role in ('system','developer'):
                if turns:raise ValueError('系统消息必须放在对话开头')
                prefix.extend(self.frame('system',body))
            else:
                if role=='user':turns.append([])
                if not turns:raise ValueError('需要先提供用户消息')
                turns[-1].extend(self.frame(role,body))
        if not turns or messages[-1]['role']!='user':raise ValueError('最后一条须为用户消息')
        suffix=[248045]+self.encode('assistant\n')+[248068]+([248069] if effort=="off" else [])
        ids=prefix+[i for turn in turns for i in turn]+suffix
        if len(ids)+limit>context:
            raise ValueError(f'上下文上限 {context}，当前输入 {len(ids)}，思考及回复预留 {limit}。请缩短内容或开始新会话。')
        return ids,limit,0
