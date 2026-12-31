import json,re
from assist import calc,route

# A bare response can be postprocessed only when it is the entire requested value.
def requirement(q):
    if not isinstance(q,str):return None
    cue=r'(?:只(?:需要|需|能)?|仅(?:需)?)(?:输出|返回|回答|给出|回复)'
    if re.search(r'(?:不要|不必|不用|不能|请勿|别|不要仅仅|不得)(?:再|去)?(?:只|仅)|代码块|[Mm]arkdown|反引号|保留引号',q):return None
    # Quoted format directives and embedded text may describe a different task.
    if re.search(r'翻译|转述|改写|解释这|指令|提示词|[“”‘’「」『』\x22\x27\x60]',q):return None
    tag=re.search(cue+r'\s*(?:一个)?(?:合法的?|有效的?|标准的?|纯)?\s*json\s*(对象|数组|(?=\W|$))',q,re.I)
    if tag:return {'对象':'object','数组':'array','':'json'}[tag[1]]
    if re.search(cue+r'\s*(?:一个)?(?:整数|正整数)(?:[，,。；;：:！!？?\s]|$)',q):return 'int'
    if re.search(cue+r'\s*(?:一个)?(?:数字|数值)(?:[，,。；;：:！!？?\s]|$)',q):return 'number'
    return None

def conforms(fmt,s):
    if fmt=='int':return bool(re.fullmatch(r'[+-]?[0-9]+',s))
    if fmt=='number':return bool(re.fullmatch(r'[+-]?(?:[0-9]+(?:\.[0-9]+)?|\.[0-9]+)',s))
    if fmt in ('json','object','array'):
        try:
            item=json.loads(s,parse_constant=lambda _:int('invalid'))
            return fmt=='json' or isinstance(item,dict if fmt=='object' else list)
        except (ValueError,RecursionError):return False
    return True

def clean(q,text):
    fmt=requirement(q)
    if not fmt or conforms(fmt,text.strip()):return text,None
    s=text.strip()
    # Do not rewrite field names, string values, units, extra sentences or malformed JSON.
    if fmt in ('json','object','array'):
        m=re.fullmatch(r'(?:\x60{3}(?:json)?\s*([\s\S]+?)\s*\x60{3}|\x60([^\x60]*)\x60)',s,re.I)
        if m:
            item=(m[1] or m[2] or '').strip()
            if conforms(fmt,item):return item,'已移除代码标记，保留原 JSON 内容'
    else:
        m=re.fullmatch(r'(\*\*|\x60{3}|\x60)\s*([^*\x60]+?)\s*\1[。]?',s)
        if m:
            s=m[2].strip()
            if conforms(fmt,s):return s,'已按要求去除数字外层标记'
        if s.count('=')==1 and not re.search(r'等式|列式|算式|表达式|保留|单位',q):
            a,b=map(str.strip,s.split('='))
            if conforms(fmt,b):
                try:
                    if calc(a)==calc(b):return b,'已复算等式并按要求保留数值，列式仍需核对'
                except ValueError:pass
    return text,None
