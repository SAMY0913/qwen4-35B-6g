import re,ast,json,operator
from fractions import Fraction

def calc(raw):
    s=raw.strip().replace('×','*').replace('÷','/').replace('−','-').replace('^','**')
    if not re.fullmatch(r'[0-9+*/(). -]{1,120}',s):raise ValueError('仅允许数字、括号和四则运算、乘方')
    try:
        tree=ast.parse(s,mode='eval')
        if len(list(ast.walk(tree)))>72:raise ValueError
        def run(node):
            if isinstance(node,ast.Constant) and type(node.value) in (int,float):
                x=Fraction(ast.get_source_segment(s,node))
            elif isinstance(node,ast.UnaryOp) and isinstance(node.op,(ast.UAdd,ast.USub)):
                x=run(node.operand)*(-1 if isinstance(node.op,ast.USub) else 1)
            elif isinstance(node,ast.BinOp):
                a,b=run(node.left),run(node.right)
                if isinstance(node.op,ast.Pow) and (b.denominator!=1 or abs(b)>8):raise ValueError
                x={ast.Add:operator.add,ast.Sub:operator.sub,ast.Mult:operator.mul,ast.Div:operator.truediv,ast.FloorDiv:operator.floordiv,ast.Pow:operator.pow}[type(node.op)](a,b)
            else:raise ValueError
            if max(abs(x.numerator),x.denominator)>10**30:raise ValueError
            return x
        return str(run(tree.body))
    except (ArithmeticError,ValueError,KeyError,SyntaxError,RecursionError):raise ValueError('算式无效、除零或超出安全范围') from None

def route(q):
    return 'low' if re.search(r'数学|推理|计算|代码|算法|证明|逻辑|分析|比较|判断|概率|几种|多少|合计|总[价和数]|方程|求解|逐步|编程|debug|python|solve|calculate|reason|\d\s*[-+*/×÷^]',q,re.I) else 'off'

def expression(q):
    m=re.fullmatch(r'\s*(?:请)?(?:计算器|计算|算一下|求值)?[：: ]*([0-9+*/(). ×÷−^-]{1,120})\s*(?:=|等于多少|是多少)?[?？。 ]*',q)
    if m and re.search(r'\d.*[+*/×÷−^-]',m[1]):return m[1]

def check(messages,text,want):
    q=messages[-1]['content'];out=[]
    if want:
        try:out.append('算术复核一致' if calc(text)==want else '算术不一致，复算为 '+want)
        except ValueError:out.append('无法直接比较，算式结果为 '+want)
    if 'json' in q.lower():
        try:json.loads(text,parse_constant=lambda _:int('invalid'));out.append('JSON 语法通过，字段未核验')
        except (ValueError,RecursionError):out.append('JSON 语法未通过')
    if re.search('只[能需]?(?:输出|回复|返回)(?:一个)?(?:整数|数字)',q):
        out.append('数字格式通过' if re.fullmatch(r'[+-]?\d+'+('' if '整数' in q else r'(?:\.\d+)?'),text.strip()) else '数字格式未通过')
    quotes=re.findall('“([^”]{2,300})”',text)[:10]
    if quotes:
        out.append('引文均见于输入' if all(any(t in m['content'] for m in messages if m['role']=='user') for t in quotes) else '部分引文未在输入中找到')
    for line in text.splitlines()[:40]:
        if line.count('=')==1:
            a,b=line.split('=')
            try:out.append('等式成立，列式需复核' if calc(a)==calc(b) else '等式不成立，左侧为 '+calc(a))
            except ValueError:pass
    if not want:out.append('事实和题意未核验')
    return out
