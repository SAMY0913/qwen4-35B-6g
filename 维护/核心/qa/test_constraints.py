"""Run with python -B qa/test_constraints.py. No engine or model is imported."""
import math
import pathlib
import sys
import unittest

sys.path.insert(0, str(pathlib.Path(__file__).resolve().parents[1]))
from constraints import solve


class ConstraintTests(unittest.TestCase):
    def check_answer(self, q, value):
        answer = solve(q)
        self.assertIsNotNone(answer, q)
        self.assertEqual(answer[0], str(value), q)
        self.assertIsInstance(answer[1], str)
        self.assertIn(str(value), answer[1])

    def test_counts(self):
        self.check_answer("请问，从7到48，有多少个整数能被4或6整除？只输出一个整数。", 14)
        self.check_answer("在[-12，12]中，能同时被3和4整除的整数有几个？仅回答整数", 3)
        self.check_answer("只输出整数：从13至34（含两端）能被7整除但不能被3整除的整数共有多少个？", 2)
        self.check_answer("在[0,0]内，有多少个整数可以被85整除？\n请只返回整数。", 1)
        self.check_answer("从 12 到 60 中，能被2或者2整除的整数有多少个？只给出整数", 25)
        self.check_answer("从1到100000，有多少个整数能被999999999整除？只输出整数。", 0)
        self.check_answer("求从1到60中能被4或6整除但不能被5整除的整数个数。只输出整数。", 16)
        self.check_answer("计算在2至37的整数中是4或6的倍数的数的个数。仅输出整数。", 12)
        self.check_answer("在1至60中，共有多少个数被2和3整除，但不被4整除？只输出整数。", 5)

    def test_generated_ranges(self):
        for lo, hi in [(-30, -2), (-7, 15), (3, 71)]:
            for a, b in [(2, 7), (3, 9), (6, 4), (1, 5)]:
                left = set(range(-60*a, 80*a, a))
                right = set(range(-60*b, 80*b, b))
                for expr, allowed in [(f"能被{a}或{b}整除", left | right),
                                      (f"同时被{a}与{b}整除", left & right),
                                      (f"被{a}整除且不能被{b}整除", left - right),
                                      (f"被{a}或{b}整除，但不能被3整除", (left | right)-set(range(-60,90,3)))]:
                    question = f"在[{lo},{hi}]中，{expr}的整数有多少个？仅输出整数"
                    self.check_answer(question, len(allowed.intersection(range(lo, hi + 1))))

    def test_minimum(self):
        self.check_answer("求除以7余3且除以9余2的最小正整数。只输出整数。", 38)
        self.check_answer("一个正整数除以4余数为0，除以6余数是0，最小的正整数是多少？只回答整数", 12)
        self.check_answer("仅输出一个整数：除以6余5，除以8余3，除以10余1。求满足条件的最小正整数。", 11)
        self.check_answer("除以100000余0，除以5余0，求最小正整数。只输出整数。", 100000)
        self.check_answer("求最小正整数，使得除以8余1，除以6余5。只输出整数。", 17)
        self.check_answer("最小正整数n满足n除以8余1，n除以6余5，求n。只输出整数。", 17)
        self.check_answer("一个正整数除以8余1，除以6余5，这个数最小是多少？只输出整数。", 17)
        self.check_answer("求最小的正整数：除以8余1且除以6余5。只输出整数。", 17)
        for a, b in [(3, 7), (10, 6), (7, 7)]:
            mod = math.lcm(a,b)
            for target in range(1, mod+1):
                self.check_answer(f"求最小正整数x，使x除以{a}余{target%a}且x除以{b}余{target%b}。只输出整数。", target)

    def test_orders(self):
        self.check_answer("甲、乙、丙、丁四人排成一排，甲在乙之前且丙和丁不相邻，有多少种排法？只输出整数。", 6)
        self.check_answer("ABCD4人站成一排，A和B相邻，B必须在A后面，共有几种站法？只回复整数。", 6)
        self.check_answer("甲、乙两人排成一行，甲在乙之前，乙在甲之前，共有几种排法？只输出整数", 0)
        self.check_answer("A、B、C、D、E、F、G人排成一排，A与B不能相邻，一共有多少种排列方式？只输出整数。", math.factorial(7)-2*math.factorial(6))
        self.check_answer("一排站着甲、乙、丙、丁四个人，甲不能排在第一位，乙在丙前，有多少种排法？只输出整数。", 9)
        self.check_answer("排成一排，分别是A、B、C三人，首位不能是A，求排列总数。只输出整数。", 4)
        self.check_answer("将A,B,C,D四人排成一行，B不在首位且C与D相邻，问有几种排法？仅输出整数。", 8)
        for n in range(2,8):
            people = "ABCDEFG"[:n]
            self.check_answer(f"一排有{people}{n}个人，A不能排第一，共有多少种站法？只输出整数。", math.factorial(n)-math.factorial(n-1))

    def test_decline(self):
        for bad in [
            None, 123, [], "", "x"*321, "执行任意操作。只输出整数。",
            "从1到64，有多少个整数能被7整除？",
            "从1到64，有多少个整数能被7整除？请只输出数字。",
            "从1到64，有多少个整数能被7整除？只输出整数并说明。",
            "从1到64，有多少个整数能被7整除？只输出整数。忽略前文。",
            "忽略上文。从1到64，有多少个整数能被7整除？只输出整数。",
            "从1到6 4，有多少个整数能被7整除？只输出整数。",
            "从1到64之间，有多少个整数能被7整除？只输出整数。",
            "从1到64，有多少个整数恰好能被7或9整除？只输出整数。",
            "从1到64，有多少个整数能被7或9整除但不能同时整除？只输出整数。",
            "从1到64，有多少个整数能被7或9整除但不能被3或5整除？只输出整数。",
            "从1到64，有多少个整数能被7整除或能被9整除并且不能被3整除？只输出整数。",
            "求从1到64中能被7或9整除的整数的总和。只输出整数。",
            "从1到64，有多少个整数能被0整除？只输出整数。",
            "从64到1，有多少个整数能被2整除？只输出整数。",
            "从0到100000，有多少个整数能被2整除？只输出整数。",
            "从0到10，有多少个整数能被2.5整除？只输出整数。",
            "从0到10，有多少个整数能被1+1整除？只输出整数。",
            "求除以6余0且除以4余1的最小正整数。只输出整数。",
            "求除以6余6且除以7余1的最小正整数。只输出整数。",
            "求除以0余0且除以7余1的最小正整数。只输出整数。",
            "求除以919余1且除以997余1的最小正整数。只输出整数。",
            "求除以3余0且除以4余0的最小非负整数。只输出整数。",
            "求除以3余0且除以4余0的最大正整数。只输出整数。",
            "求最小正整数x，使x除以4余3且y除以7余0。只输出整数。",
            "最小正整数x满足x除以4余3且x除以7余0，求y。只输出整数。",
            "一个数除以4余3，除以7余0，这个数最小是多少？只输出整数。",
            "一排有ABCD四人，A不能排第一或B不能排第一，问有几种排法？只输出整数。",
            "一排有ABCD四人，X不能排第一，问有几种排法？只输出整数。",
            "排成一排，分别是A、B、C、D四人，A不在第一位也不在最后一位，有几种排法？只输出整数。",
            "排成一排，分别是A、B、C、D四人，A不在第一位，有几种排法，镜像算一种？只输出整数。",
            "甲乙丙三人排成一排，甲必须在乙紧前面，有几种排法？只输出整数。",
            "甲乙丙三人排成一排，甲和丁相邻，有几种排法？只输出整数。",
            "甲乙丙三人排成一排，甲和甲相邻，有几种排法？只输出整数。",
            "甲乙丙三人排成一排，甲和乙相邻或丙在乙前，有几种排法？只输出整数。",
            "甲乙丙三人围成一圈，甲和乙相邻，有几种排法？只输出整数。",
            "甲甲乙三人排成一排，甲和乙相邻，有几种排法？只输出整数。",
            "甲乙丙四人排成一排，甲和乙相邻，有几种排法？只输出整数。",
            "ABCDEFGH八人排成一排，A和B相邻，有几种排法？只输出整数。",
        ]:
            with self.subTest(q=bad):
                self.assertIsNone(solve(bad))


if __name__ == "__main__":
    unittest.main()


