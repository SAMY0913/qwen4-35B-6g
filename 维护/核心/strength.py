"""Bounded local verification and generation policy. No question bank or answer key."""
import re,time,json
from assist import route,calc
from evidence import solve as python_or_math
from constraints import solve as bounded_search
from engine import BudgetExpired
from formatcheck import requirement,clean,conforms

CAPS={'off':0,'low':240,'high':720,'xhigh':1536}
SPEED={'IQ2':20,'Q4':7}
def classify(q):
    if re.search(r'证明|推导|组合|排列|同余|穷举|递归|最小正整数|概率|优化算法|复杂度|反例|恰好|至少.{0,30}至多',q):return 'high'
    if route(q)=='low' or re.search(r'整数|数列|分钟后|小时后|天后|单价|每[人件份]|折扣|原价|售价|先后|有几|星期几|几[个只项]|print\(|推断|平均|方程|solve|calculate',q,re.I):return 'low'
    return 'off'

def verified(q):
    result=python_or_math(q) or bounded_search(q)
    if result:return result
    # An explicitly requested arithmetic evaluation. Do not infer a word problem from arbitrary digits.
    m=re.fullmatch(r'\s*(?:请)?(?:只|仅)(?:返回|输出|给出)(?:一个)?整数[：:，,。\s]+(?:请)?(?:计算|求值)[：: ]*([0-9+*/(). ×÷−^-]{1,120})[。?？\s]*',q)
    if m:
        try:
            v=calc(m[1])
            if v.lstrip('-').isdigit():return v,'已用精确有理数核算完整算式，// 按向下取整处理' if '//' in m[1] else '已用精确有理数核算完整算式'
        except ValueError:pass
    return None

def limit_for(mode,key,deadline,custom,auto=False):
    if mode=='off':return 0
    # Keep the original auto ceiling even when the prompt selects a lower effort.
    # A short natural answer can still finish immediately.
    cap=custom or (max(1024,CAPS[mode]) if auto else CAPS[mode])
    if deadline is None:return cap
    remaining=deadline-time.monotonic()
    if remaining<=0:raise BudgetExpired('本轮时间已用完，请延长时限')
    # Reserve a fraction for prefill/answer. The hard deadline still covers all stages.
    return min(cap,max(1,int(max(0,remaining-1.5)*SPEED[key]*.82)))

def prepare(tok,messages,limit,mode,ctx,cap,custom):
    if custom or mode=='off':return tok.chat(messages,limit+cap,mode,ctx)[0],cap
    ids=tok.chat(messages,limit+1,mode,ctx)[0]
    return ids,min(cap,ctx-limit-len(ids))

def produce(eng,ids,messages,q,mode,limit,budget,temp,top,start,deadline,auto,proof,notes,verify,formula,custom):
    fmt=requirement(q) if verify and not formula else None
    # Keep streaming free-form answers. Never expose a provisional answer before a format check.
    buffered=bool(fmt or proof)
    attempts=0;actual=mode;spent=0;history=[]
    while True:
        attempts+=1
        parts=[]
        begin=time.monotonic()
        try:
            for x in eng.generate(ids,limit,temp,top,actual,budget,start,controlled=True,deadline=deadline):
                if isinstance(x,str):
                    if buffered:parts.append(x)
                    else:yield x
                else:meta=x
        except BudgetExpired:
            raise
        except ValueError as exc:
            if eng.cancel.is_set() or not buffered:raise
            if not proof and not (attempts==2 and saved[1]['finish']=='stop'):raise
            parts.clear()
            # A deterministic proof remains usable even if the model supplied no answer.
            meta=dict(finish='stop',usage=dict(prompt_tokens=len(ids),completion_tokens=0,thinking_tokens=0,answer_tokens=0,total_tokens=len(ids)),timings=dict(predicted_per_second=0,first_s=None))
            notes.append('模型未完成，采用已核验结果' if proof else '复核未完成，保留首次完整输出')
        if eng.cancel.is_set():raise ValueError('已停止')
        u=meta['usage']
        history.append(dict(effort=actual,elapsed_s=round(time.monotonic()-begin,3),prompt_tokens=len(ids),completion_tokens=u['completion_tokens'],thinking_tokens=u['thinking_tokens']))
        spent+=u['thinking_tokens']
        if meta.get('budget_reached'):notes.append('已达到思考上限，转入作答')
        if not buffered:break
        result=''.join(parts)
        if proof:
            result=proof[0]
            notes.append(proof[1]);meta['finish']='stop'
        elif fmt:
            result,note=clean(q,result)
            if note:notes.append(note)
            if not conforms(fmt,result.strip()) or meta['finish']=='length':
                # Only retry when a machine-checkable condition failed. Never vote on facts.
                remaining=(deadline if deadline is not None else start+35)-time.monotonic()
                if auto and attempts==1 and remaining>=5 and custom is None:
                    retry='low' if actual=='off' else 'high'
                    remind={'int':'一个整数','number':'一个数字','json':'合法 JSON','object':'一个合法 JSON 对象','array':'一个合法 JSON 数组'}[fmt]
                    revision=messages[:-1]+[dict(role='user',content=q+'\n请重新核对原题。只返回'+remind+'，不要标记或附加文字。')]
                    room=min(CAPS[retry],max(1,int((remaining-2)*SPEED[eng.key])),max(0,CAPS['xhigh']-spent))
                    if room>0:
                        try:newids,newcap=prepare(eng.tokenizer,revision,limit,retry,eng.ctx,room,None)
                        except ValueError:pass
                        else:
                            saved=(result,meta,actual,budget)
                            actual,budget,ids=retry,newcap,newids
                            notes.append('首次输出未符合要求，已复核一次')
                            eng.progress='正在复核格式'
                            continue
                if attempts==2 and saved[0] and saved[1]['finish']=='stop':
                    result,meta,actual,budget=saved
                if meta['finish']!='stop':raise ValueError('指定格式的回答被截断，请增加回答上限')
                if not conforms(fmt,result.strip()):notes.append('未能确认指定格式，请复核')
        rendered=len(eng.tokenizer.encode(result))
        if not result.strip() or rendered>limit:raise ValueError('没有可交付的完整答案，请增加回答预算')
        u=meta['usage']
        u['rendered_tokens']=rendered
        if deadline is not None and time.monotonic()>=deadline:raise BudgetExpired('已超时，结果没有写入会话')
        meta['timings']['first_s']=round(time.monotonic()-start,3)
        yield result
        break
    meta['attempts']=attempts;meta['attempt_usage']=history
    meta['effective_effort']=actual;meta['effective_budget']=budget
    if len(history)>1:
        meta['usage']['thinking_tokens']=spent
        meta['usage']['completion_tokens']=sum(v['completion_tokens'] for v in history)
        meta['usage']['total_tokens']=sum(v['prompt_tokens']+v['completion_tokens'] for v in history)
    yield meta
