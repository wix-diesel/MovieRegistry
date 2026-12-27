import unittest

from check_osv import evaluate


def report(score):
    group = {"ids": ["test"], "max_severity": score}
    return {"results": [{"packages": [{"groups": [group]}]}]}


class AuditTests(unittest.TestCase):
    def test_clean(self):
        self.assertEqual(evaluate(0, {"results": []}), 0)

    def test_threshold(self):
        self.assertEqual(evaluate(1, report("6.9")), 0)
        self.assertEqual(evaluate(1, report("7.0")), 1)
        self.assertEqual(evaluate(1, report("10.0")), 1)

    def test_incomplete(self):
        for status, data in [(127, {"results": []}), (1, {"results": []}),
                             (0, report("8.0")), (1, report("NaN")), (1, report(""))]:
            with self.subTest(status=status, data=data), self.assertRaises(ValueError):
                evaluate(status, data)
