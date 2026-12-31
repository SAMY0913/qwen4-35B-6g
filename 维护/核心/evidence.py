"""Deterministic answers for narrowly specified, self-contained requests.

The caller must check tool consent and conversation context before using a
direct answer. Unsupported or ambiguous requests return None.
"""
import ast
import operator
import re

from assist import calc


_BOUND = 10**30
_OPS = {ast.Add: operator.add, ast.Sub: operator.sub, ast.Mult: operator.mul,
        ast.FloorDiv: operator.floordiv, ast.Mod: operator.mod,
        ast.Div: operator.truediv, ast.Pow: operator.pow}
_ONLY = (r"请?(?:只[能需]?|仅[需可]?)(?:输出|返回|回复|回答|给出)"
         r"(?P<fmt>(?:一个)?(?:整数|数字)|(?:程序|代码|运行|打印|输出)?结果|输出内容|答案)"
         r"(?:[，,]\s*(?:不加|不要加|不带|不用)引号)?")
_SEP = r"[，,。；;：:？?\s]{0,12}"
_MATH = re.compile(r"(?:请)?(?:计算(?:一下)?|求值|算一下|求)?[：: ]*"
                   r"([0-9+*/(). ×÷−^-]{1,120})\s*(?:=|等于多少|是多少)?[?？。 ]*")
_PY = r"(?i:python\s{0,4}3?)"
_QUERY = (r"(?:请问|请给出|请写出|请计算|求|写出)?\s{0,4}(?:下列|以下|下面这段|下面|这段)?\s{0,4}"
          rf"(?:{_PY})?\s{{0,4}}(?:代码|程序|语句)?(?:的)?(?:最后|最终)?(?:运行输出|打印输出|标准输出|输出|打印)"
          r"(?:结果|内容)?(?:是什么|是多少|什么|多少|为)?")
_PROGRAM = re.compile(r"(?:```(?i:python|py)?[ \t]*\r?\n(?P<block>.+\))[ \t]*\r?\n```|"
                      r"`(?P<inline>[^`\r\n]+\))`|(?P<plain>[^`]+\)))", re.S)
_KEY = r"[a-zA-Z_\u4e00-\u9fff][a-zA-Z_0-9\u4e00-\u9fff-]{0,39}"
_FIELD = re.compile(rf"请?(?:只|仅)(?:输出|返回|回复)字段\s*({_KEY})\s*的值[：:]?")
_ROW = re.compile(rf"({_KEY})[ \t]*[:：=][ \t]*([a-zA-Z0-9_\u4e00-\u9fff.-]{{1,96}})")


def _field(q):
    """Require an explicit header and a block consisting solely of key/value rows."""
    lines = q.splitlines()
    header = _FIELD.fullmatch(lines[0].strip())
    if not header:
        return None
    values = {}
    for line in lines[1:]:
        row = _ROW.fullmatch(line.strip())
        if not row or row[1] in values:
            return None
        values[row[1]] = row[2]
    if header[1] in values:
        return values[header[1]], "已按完整字段名唯一匹配，值逐字取自原文"


def _number(x, integer=False):
    if (type(x) is int or (not integer and type(x) is float)) and abs(x) <= _BOUND:
        return x
    raise ValueError


def _binary(op, a, b):
    _number(a)
    _number(b)
    if type(op) not in _OPS:
        raise ValueError
    if isinstance(op, ast.Pow) and (type(a) is not int or type(b) is not int or not 0 <= b <= 8):
        raise ValueError
    return _number(_OPS[type(op)](a, b))


class _Machine:
    """Request-local data only. All calls and operators are explicitly enumerated."""
    def __init__(self):
        self.data = {}
        self.steps = 16384

    def charge(self, n=1):
        self.steps -= n
        if self.steps < 0:
            raise ValueError

    def read(self, node):
        self.charge()
        if isinstance(node, ast.Name) and node.id in self.data:
            return self.data[node.id]
        if isinstance(node, ast.Constant):
            return node.value if type(node.value) is str else _number(node.value)
        if isinstance(node, ast.UnaryOp) and isinstance(node.op, (ast.UAdd, ast.USub)):
            n = _number(self.read(node.operand))
            return n if isinstance(node.op, ast.UAdd) else -n
        if isinstance(node, ast.BinOp):
            return _binary(node.op, self.read(node.left), self.read(node.right))
        if isinstance(node, ast.List) and len(node.elts) <= 32:
            items = [self.read(x) for x in node.elts]
            if all(type(x) in (int, float, str) for x in items):
                return items
        if isinstance(node, ast.Subscript):
            data = self.read(node.value)
            if type(data) not in (str, list, range):
                raise ValueError
            part = node.slice
            if isinstance(part, ast.Slice):
                key = slice(*(None if x is None else _number(self.read(x), True)
                              for x in (part.lower, part.upper, part.step)))
                if type(data) is not range:
                    self.charge(len(data))
            else:
                key = _number(self.read(part), True)
            return data[key]
        # Bounded scalar reduction with no evaluation of user functions.
        if (isinstance(node,ast.Call) and isinstance(node.func,ast.Name)
            and node.func.id=='sum' and len(node.args)==1 and not node.keywords
            and isinstance(node.args[0],ast.GeneratorExp)):
            g=node.args[0]
            if len(g.generators)!=1:raise ValueError
            it=g.generators[0]
            if (it.ifs or it.is_async or not isinstance(it.target,ast.Tuple)
                or not isinstance(it.iter,ast.Call) or not isinstance(it.iter.func,ast.Name)
                or it.iter.func.id!='zip' or it.iter.keywords or not 2<=len(it.iter.args)<=3
                or len(it.target.elts)!=len(it.iter.args)):raise ValueError
            if any(isinstance(z,(ast.Call,ast.GeneratorExp)) for z in ast.walk(g.elt)):raise ValueError
            arrays=[self.read(v) for v in it.iter.args]
            if not all(type(a) in (list,range) and 0<len(a)<=128 for a in arrays):raise ValueError
            saved=self.data.copy()
            total=0
            try:
                for items in zip(*arrays):
                    for dest,val in zip(it.target.elts,items):
                        if not isinstance(dest,ast.Name):raise ValueError
                        self.store(dest,_number(val,True))
                    total=_number(total+_number(self.read(g.elt),True),True)
                return total
            finally:self.data=saved
        if (isinstance(node, ast.Call) and isinstance(node.func, ast.Name)
                and 1 <= len(node.args) <= 3 and not node.keywords):
            name = node.func.id
            if name == "range":
                args = [_number(self.read(x), True) for x in node.args]
                if all(abs(x) <= 10000 for x in args):
                    seq = range(*args)
                    if len(seq) <= 10000:
                        return seq
                raise ValueError
            if len(node.args) != 1:
                raise ValueError
            arg = self.read(node.args[0])
            if name == "len" and type(arg) in (str, list, range):
                return len(arg)
            if name == "sum" and (type(arg) is range or
                                  (type(arg) is list and all(type(x) is int for x in arg))):
                self.charge(len(arg))
                return _number(sum(arg))
        raise ValueError

    def store(self, target, value):
        if (isinstance(target, ast.Name) and re.fullmatch(r"[A-Za-z][A-Za-z0-9_]{0,15}", target.id)
                and target.id not in ("print", "len", "sum", "range", "zip")):
            self.data[target.id] = value
            if len(self.data) > 16:
                raise ValueError
            return
        if (isinstance(target, ast.Subscript) and isinstance(target.value, ast.Name)
                and type(value) in (int, float, str)):
            items = self.read(target.value)
            if type(items) is list:
                items[_number(self.read(target.slice), True)] = value
                return
        raise ValueError

    def assignment(self, stmt):
        self.charge()
        if isinstance(stmt, ast.Assign) and len(stmt.targets) == 1:
            self.store(stmt.targets[0], self.read(stmt.value))
        elif isinstance(stmt, ast.AugAssign):
            self.store(stmt.target, _binary(stmt.op, self.read(stmt.target), self.read(stmt.value)))
        else:
            raise ValueError

    def statement(self, stmt):
        if not isinstance(stmt, ast.For):
            self.assignment(stmt)
            return
        if stmt.orelse or not isinstance(stmt.target, ast.Name):
            raise ValueError
        seq = self.read(stmt.iter)
        # Nonempty, unnested loops only. Thus every body statement is checked.
        if type(seq) is not range or not 1 <= len(seq) <= 128:
            raise ValueError
        self.charge(len(seq))
        for n in seq:
            self.store(stmt.target, n)
            for part in stmt.body:
                self.assignment(part)


def _printed(code):
    if len(code) > 512 or any(c in code for c in "\\#{}"):
        return None
    tree = ast.parse(code)
    if (sum(1 for _ in ast.walk(tree)) > 112 or not 1 <= len(tree.body) <= 18
            or not isinstance(tree.body[-1], ast.Expr)):
        return None
    call = tree.body[-1].value
    if (not isinstance(call, ast.Call) or not isinstance(call.func, ast.Name)
            or call.func.id != "print" or len(call.args) != 1 or call.keywords):
        return None
    machine = _Machine()
    for stmt in tree.body[:-1]:
        machine.statement(stmt)
    value = machine.read(call.args[0])
    if type(value) not in (int, float, str, list):
        return None
    text = str(value)
    if (0 < len(text) <= 128 and text.strip() == text and text.isprintable()
            and '<' not in text and '>' not in text):
        return text


def _python(q, fmt):
    # A single output question may precede or follow the entire snippet.
    lead = re.match(_QUERY + _SEP, q)
    if lead:
        if not re.search(r"(?i:python)|代码|程序|语句|什么|多少|结果|内容", lead[0]):
            return None
        q = q[lead.end():]
        local_fmt=re.match(_ONLY+_SEP,q)
        if local_fmt and fmt is None:
            fmt=local_fmt["fmt"]
            q=q[local_fmt.end():]
    else:
        q = re.sub(rf"^{_PY}\s*(?:代码)?(?:中|里)?[：:，,\s]*", "", q)
    q = q.strip().rstrip("。？?").rstrip()
    code = _PROGRAM.match(q)
    if not code:
        return None
    tail = q[code.end():].strip()
    if tail:
        if lead or not re.fullmatch(_SEP + _QUERY, tail):
            return None
    elif not lead and not fmt:
        return None
    text = _printed(code[code.lastgroup])
    if not text:
        return None
    if fmt and fmt.endswith("整数") and not re.fullmatch(r"-?[0-9]+", text):
        return None
    if fmt and fmt.endswith("数字") and not re.fullmatch(r"-?[0-9]+(?:\.[0-9]+)?", text):
        return None
    return text, "已按 Python 3 受限语法核算末行输出，未运行用户代码"


def solve(q: str) -> tuple[str, str] | None:
    if not isinstance(q, str) or len(q) > 65536 or not q.strip():
        return None
    q = q.strip()
    if "\n" in q and "字段" in q[:64]:
        field = _field(q)
        if field:
            return field
    if len(q) > 640:
        return None
    fmt = None
    start = re.match(_ONLY + _SEP, q)
    end = re.search(_SEP + _ONLY + r"[。！!\s]*\Z", q)
    if start:
        fmt, q = start["fmt"], q[start.end():].strip()
    elif end:
        fmt, q = end["fmt"], q[:end.start()].strip()
    try:
        if fmt and fmt.endswith(("整数", "数字")):
            match = _MATH.fullmatch(q)
            if match and re.search(r"[0-9)]\s*[-+*/×÷−^]", match[1]) and "//" not in match[1]:
                answer = calc(match[1])
                if re.fullmatch(r"-?[0-9]+", answer):
                    return answer, "计算器已用精确分数求值，结果符合整数格式"
        if "print" in q:
            return _python(q, fmt)
    except (ValueError, TypeError, ArithmeticError, SyntaxError, IndexError, RecursionError):
        pass
    return None
