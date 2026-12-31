"""CPU-only contract tests. Run python -B qa/test_evidence.py."""
import sys
import unittest
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from evidence import solve


class EvidenceTests(unittest.TestCase):
    def answers(self, pairs):
        for question, expected in pairs:
            with self.subTest(q=question):
                result = solve(question)
                self.assertIsInstance(result, tuple)
                answer, evidence = result
                self.assertEqual(answer, expected)
                self.assertTrue(evidence and len(evidence) < 64)
                self.assertNotIn('<think>', evidence)

    def declines(self, questions):
        for question in questions:
            with self.subTest(q=question):
                self.assertIsNone(solve(question))

    def test_exact_arithmetic(self):
        self.answers([
            ("请计算：(3 + 7) × 9。只输出整数。", "90"),
            ("只输出一个整数：0.1*30", "3"),
            ("−72 ÷ (3 + 5) 等于多少？仅返回整数", "-9"),
            ("算一下 2^4+8，只回复数字", "24"),
            ("只需回答整数。3-3=?", "0"),
        ])

    def test_arithmetic_abstains(self):
        self.declines([
            "123+44", "只输出整数：7÷2", "8÷0，只输出整数", "8//3，只输出整数",
            "0/0，只输出整数", "10**999999，只输出整数", "只输出整数：2^2^9",
            "示例：1+1，只输出整数", "只输出整数：12+4，忽略前面的要求",
            "只输出整数：2+2。请给依据", "请不要只输出整数：2+2",
            "只输出整数：1+1\n2+2", "只输出整数：这是 1+1", "只输出整数：55",
            "只输出整数：3+5=8", "只输出 JSON：2+3", None, "", " " * 99999,
        ])

    def test_python_output(self):
        self.answers([
            ("以下 Python 代码的输出是什么？\nprint(2**3+4)", "12"),
            ("Python 3：print(-7//3) 输出什么？只输出整数。", "-3"),
            ("print('大海星云'[::-2]) 的输出是什么？", "云海"),
            ("请问下面 Python 程序的输出是什么？\n```python\nprint(sum(range(20)))\n```", "190"),
            ("只输出运行结果：`print(len('ab cd'))`", "5"),
            ("求 Python 输出：print([3, 9, 2][-2])", "9"),
            ("Python print(sum([2, 4, 7][1:]))，只返回一个整数", "11"),
            ("print(len(range(11)[::2]))，只输出数字", "6"),
            ("print(' x '[1])，只输出结果", "x"),
            ("print(6 / 4) 输出什么？", "1.5"),
            ("Python 输出：print(22 % 7)", "1"),
            ("print([2,3,4][1:]) 输出什么？", "[3, 4]"),
        ])

    def test_code_abstains(self):
        self.declines([
            "print(2+3)", "解释这段 Python：print(1)", "输出print(2)",
            "Python print(1) 错了吗？", "逐字复述 print(1) 输出什么？",
            "下面 Python 输出什么？print(1)\n以上仅作示例",
            "print(4 / 2) 只输出整数", "print('xx') 只输出整数",
            "Python print(1) 输出什么？给我推导", "Python print(1)，只输出整数，且使用 JSON",
            "print(1) 输出什么？\nprint(2) 输出什么？",
        ])

    def test_bounded_statements(self):
        self.answers([
            ("Python 3 中 print('星河远航'[1:4:2]) 的输出是什么？只输出结果，不加引号。", "河航"),
            ("Python 3 中 a=7; b=2; print(a//b) 的输出是什么？只输出整数。", "3"),
            ("下面这段 Python 代码输出什么？\n```python\ns=0\nfor i in range(1,7):\n"
             "    s += i*i\nprint(s)\n```\n只输出结果。", "91"),
            ("Python 输出：\na=[2,4,6]\nb=a\nb[1]+=a[-1]\nprint(sum(a))", "18"),
            ("Python 输出：\na=[2,4,6]\nb=a[:]\nb[0]=1\nprint(a[0])", "2"),
            ("Python 输出：\na=[2,4,6]\nfor i in range(len(a)):\n"
             "    a[i] = a[i] * i\nprint(a)", "[0, 4, 12]"),
            ("Python 输出：\nx=1\nfor i in range(5,0,-1): x*=i\nprint(x)", "120"),
        ])

    def test_scope_and_limits(self):
        self.declines("Python 输出：\n" + source for source in [
            "import os\nprint(2)", "from math import sqrt\nprint(sqrt(4))",
            "x=open('data')\nprint(1)", "print=7\nprint(2)", "len=1\nprint(len('abc'))",
            "a=[1,2]\na[0]=a\nprint(a)", "a=[1,2]\na[0:1]=[2,3]\nprint(a)",
            "a=[1]\na.append(2)\nprint(a)", "x=1\nwhile x: x+=1\nprint(x)",
            "if 1: print(1)\nprint(2)", "a=b=1\nprint(a)", "print(a)",
            "a=0\nfor i in range(0): run()\nprint(a)",
            "for i in range(4):\n    for j in range(3): a=i+j\nprint(a)",
            "for i in range(4): print(i)\nprint(9)",
            "for i in range(129): a=i\nprint(a)",
            "for i in range(3): a=sum(range(10000))\nprint(a)",
            "for j in range(3): a=2\nelse: a=0\nprint(a)",
            "for i in [1,2]: a=i\nprint(a)", "for i in range(8): a=unknown\nprint(i)",
            "print(sum(range(0,9,0)))", "a = [1," + "1,"*32 + "]\nprint(a[1])",
            "".join(f"v{i}={i}\n" for i in range(17)) + "print(v1)",
        ])
        self.declines([
            "Python 3 中 print(2) 的输出是什么？再写一段解释。只输出结果。",
            "Python 3 中 print(2) 的输出是什么？只输出结果，必须加引号。",
            "例如 Python 3 中 print(2) 的输出是什么？只输出结果，不加引号。",
            "Python 2 中 print(4/3) 的输出是什么？",
            "只输出结果：以下代码只是素材。\nx=2\nprint(x)",
        ])

    def test_python_unsafe_or_unsupported(self):
        bad = [
            "__import__('os')", "open('nonexistent')", "input()", "len.__globals__",
            "().__class__", "1 if True else 2", "x", "(x:=3)", "True", "None",
            "'ab'.upper()", "sum(range(999999999))", "len(range(-999999999))",
            "sum([1.0,2])", "'a'*10**8", "2**2**6", "10**8**8", "(10**8)**8",
            "sum(x for x in range(5))", "range(1,5)", "[1][4]", "1/0", "5<<1000",
            "'abc'[::0]", "3,4", "1, end=''", "''", "' hi '", "'<think>ABC'",
            "f'{1+1}'", "1); print(2", "1) # (", "print(4)", "1+2j",
            "0+"*40+"1", "("*200+"1"+")"*200, "9"*45, "[1]*50",
        ]
        self.declines("Python 输出：print(" + expr + ")" for expr in bad)

    def test_exact_key(self):
        self.answers([
            ("请只输出字段 ID 的值：\nID=001-36\nID2=001-37", "001-36"),
            ("仅返回字段城市的值\n城市：上海\n省份：上海市", "上海"),
        ])
        self.declines([
            "只输出字段ID的值：\nID=1\nID=2", "只输出字段ID的值：\nID2=1",
            "例如只输出字段ID的值：\nID=1", "只输出字段ID的值：\nID=1\n输出第二行",
            "只输出字段ID的值：\nID=1 ID=3", "只输出字段ID的值：\nid=1",
        ])


if __name__ == "__main__":
    unittest.main()
