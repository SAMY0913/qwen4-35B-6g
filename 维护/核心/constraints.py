"""Bounded solvers for fully specified, single-turn Chinese integer questions."""
import itertools
import math
import re

_LIMIT = 100_000
_UINT = r"(?:0|[1-9][0-9]{0,8})"
_POS = r"[1-9][0-9]{0,8}"
_INT = rf"(?:0|-?{_POS})"
_NAME = r"[A-Z甲乙丙丁戊己庚辛壬癸]"
_LEN = "零一二三四五六七"
_ONLY = r"(?:请)?(?:只|仅)(?:输出|回答|返回|给出|回复)(?:一个)?整数"
_PUNCT = str.maketrans("，？。；：（）［］", ",?.;:()[]")
_SEP = r"[,;](?:并且|且)?|并且|且"


def _count(q):
    bounds = re.fullmatch(
        rf"(?:求|计算)?(?:在)?(?:\[({_INT}),({_INT})\]|(?:从)?({_INT})(?:到|至)({_INT})"
        rf"(?:\((?:含|包含)(?:两端|首尾|端点)?\))?)(?:的?整数)?(?:中|内)?[,:]?"
        r"(?:(?:一共有|共有|有)?(?:多少个?|几个)(?:整数|数)?(.+)|"
        r"(.+?)的(?:整数|数)(?:(?:共有|一共有|有)(?:多少个|几个)|的?个数(?:是多少)?))", q)
    if not bounds:
        return None
    a, b, c, d, pred1, pred2 = bounds.groups()
    lo, hi = int(a or c), int(b or d)
    if not 1 <= hi - lo + 1 <= _LIMIT:
        return None

    pred = pred1 or pred2
    exclude = None
    negative = re.fullmatch(
        rf"(.+?),?(?:但|且|而|并且)(?:不能|不可以|不)被({_POS})整除", pred)
    if negative:
        pred, divisor = negative.groups()
        exclude = int(divisor)
    multiples_form = re.fullmatch(rf"是({_POS}(?:(?:或|和|与){_POS})?)的倍数", pred)
    if multiples_form:
        pred = f"能被{multiples_form[1]}整除"
    rule = re.fullmatch(rf"(?:能|可以)?被({_POS})(?:或(?:者)?({_POS}))?整除", pred)
    if rule:
        ds = tuple(int(n) for n in rule.groups() if n)
        combine = any
    else:
        rule = re.fullmatch(
            rf"(?:同时能|能同时|同时可以|可以同时|同时|能|可以)?被({_POS})(?:和|与)({_POS})整除", pred)
        if not rule:
            return None
        ds = tuple(map(int, rule.groups()))
        combine = all

    def multiples(k):
        return hi // k - (lo - 1) // k

    def allowed(k):
        return multiples(k) - (multiples(math.lcm(k, exclude)) if exclude else 0)

    total = sum(combine(x % k == 0 for k in ds) and (not exclude or x % exclude != 0)
                for x in range(lo, hi + 1))
    exact = allowed(math.lcm(*ds))
    if combine is any and len(ds) == 2:
        exact = sum(map(allowed, ds)) - exact
    if total == exact:
        return str(total), f"闭区间 [{lo}, {hi}] 逐数检查，倍数计数复核为 {total} 个。"


def _minimum(q):
    match = re.fullmatch(
        r"(?:求|找出)?(?:满足)?(除以.+?[0-9])的最小(?:的)?正整数(?:是多少)?|"
        r"(?:一个正整数|一个整数|一个数)?(.+?)[,.;](?:求|找出)?(?:满足(?:上述|这些)?条件的)?"
        r"最小(?:的)?正整数(?:是(?:多少|几))?|"
        r"(?:有)?一个正整数(.+?)[,.;](?:这个数|这个正整数|它)最小是(?:多少|几)|"
        r"(?:求|找出)?最小的?正整数([a-zA-Z]?)(?:[,:]?(?:使得?|满足(?:以下条件)?|要求)[:,]?|[,:])"
        r"(.+?)(?:[,.](?:(?:这个数|它)是多少|求([a-zA-Z])|([a-zA-Z])是多少))?", q)
    if not match:
        return None
    if (match[6] or match[7]) and (match[6] or match[7]) != match[4]:
        return None
    parts = re.split(_SEP, match[1] or match[2] or match[3] or match[5])
    if not 2 <= len(parts) <= 8:
        return None
    rules = []
    period = 1
    for part in parts:
        if not match[4] and part.startswith("它"):
            part=part[1:]
        if match[4] and part.startswith(match[4]):
            part = part[1:]
        m = re.fullmatch(rf"除以({_POS})(?:余数为|余数是|余)({_UINT})", part)
        if not m:
            return None
        k, r = map(int, m.groups())
        period = math.lcm(period, k)
        if r >= k or period > _LIMIT:
            return None
        rules.append((k, r))
    # All simultaneous solutions share one residue modulo the least common multiple.
    for n in range(1, period + 1):
        if all(n % k == r for k, r in rules):
            checks = "，".join(f"除以{k}余{r}" for k, r in rules)
            return str(n), f"从 1 递增检查，首个符合的是 {n}（{checks}）。"
    return None


def _orders(q):
    group = rf"({_NAME}(?:[、,]{_NAME}){{1,6}}|{_NAME}{{2,7}})([二三四五六七两2-7]?)(?:个)?人"
    line = r"(?:站成一排|排成一排|排成一行|排成一列|排成一队)"
    match = re.match(
        rf"(?:将|把|有)?{group},?{line}[,;.]|"
        rf"(?:一排(?:有|站着|站了)|{line}[,;](?:分别为|分别是|人员为)?){group}[,;.]", q)
    # Parse the head independently so that separators in the list are not conditions.
    if not match:
        return None
    names, count = match[1] or match[3], match[2] or match[4] or ""
    if "、" not in names and "," not in names and not count:
        return None
    names = names.replace("、", "").replace(",", "")
    size = len(names)
    if len(set(names)) != size:
        return None
    if count and count.replace("两", "二") not in (str(size), _LEN[size]):
        return None
    tail = re.fullmatch(
        r"(?:要求|如果|若)?(.+?)[,.;](?:则|问)?(?:(?:一共|共)?有(?:多少|几)种"
        r"(?:不同的|不同)?(?:排法|排列方式|排列|站法)|(?:求|计算)(?:排法|排列方式|排列|站法)(?:总数|数|的个数))",
        q[match.end():])
    if not tail:
        return None
    parts = re.split(_SEP, tail[1])
    if not 1 <= len(parts) <= 8:
        return None
    rules = []
    for part in parts:
        order = re.fullmatch(rf"({_NAME})(?:必须)?(?:排)?在({_NAME})(?:的)?([前后])(?:面)?", part)
        if not order:
            order = re.fullmatch(rf"({_NAME})(?:必须)?(?:排)?在({_NAME})之([前后])", part)
        follow=re.fullmatch(rf"({_NAME})(?:必须)?(?:紧跟|紧接在)({_NAME})(?:后面|之后|后)?",part)
        if follow:
            a,b=follow.groups()
            if a not in names or b not in names or a==b:return None
            rules.append((a,b,"紧后"))
            continue
        part=re.sub(rf"^({_NAME})(?:不|不能)(和|与)({_NAME})相邻$",lambda m: m[1]+m[2]+m[3]+"不相邻",part)
        near = re.fullmatch(rf"({_NAME})(?:和|与)({_NAME})(必须|不能|不)?相邻", part)
        first = re.fullmatch(
            rf"({_NAME})(?:不能|不)(?:排在|在|排|站在|是)(?:首位|第一位|第一个|第一|最前面|最前)|"
            rf"(?:首位|第一位|第一个)(?:不能是|不是)({_NAME})", part)
        if first:
            a = first[1] or first[2]
            if a not in names:
                return None
            rules.append((a, None, "非首"))
            continue
        if order:
            a, b, op = order.groups()
        elif near:
            a, b, qualifier = near.groups()
            op = "分" if qualifier in ("不能", "不") else "邻"
        else:
            return None
        if a not in names or b not in names or a == b:
            return None
        rules.append((a, b, op))

    def passes(row):
        pos = {person: i for i, person in enumerate(row)}
        for a, b, op in rules:
            if op == "非首":
                if pos[a] == 0:
                    return False
                continue
            gap = pos[b] - pos[a]
            if not {"紧后": gap == -1, "前": gap > 0, "后": gap < 0, "邻": abs(gap) == 1, "分": abs(gap) != 1}[op]:
                return False
        return True

    total = sum(map(passes, itertools.permutations(names)))
    return str(total), f"检查 {size} 人的 {math.factorial(size)} 种直线排列，满足全部 {len(rules)} 条限制的有 {total} 种。"


def solve(q):
    """Return (integer string, short evidence) or None for anything unrecognised."""
    if not isinstance(q, str) or not 1 <= len(q) <= 320:
        return None
    q = q.strip().translate(_PUNCT)
    # Never join number fragments separated by whitespace.
    if re.search(r"(?<=[0-9-])\s+(?=[0-9])", q):
        return None
    q = re.sub(r"[ \t\u3000]+", "", q)
    m = re.fullmatch(rf"(.+?)[?.,;]\s*{_ONLY}\.?|{_ONLY}[:,.]\s*(.+?)[?.]?", q)
    if not m:
        return None
    body = m[1] or m[2]
    body = re.sub(r"^(?:请问|请)(?:,)?", "", body)
    return _count(body) or _minimum(body) or _orders(body)

