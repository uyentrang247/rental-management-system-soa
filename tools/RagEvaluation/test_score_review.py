import unittest
from score_review import summarize


class ScoreReviewTests(unittest.TestCase):
    def row(self, **changes):
        return dict(configuration="test", id="Q1", correctness_0_1="", faithfulness_0_1="", relevance_0_1="") | changes

    def test_ungraded_is_not_zero(self):
        result = summarize([self.row()])["test"]
        self.assertEqual(0, result["fully_graded"])
        self.assertIsNone(result["metrics"]["correctness_0_1"]["mean"])

    def test_scores_use_graded_denominator(self):
        result = summarize([self.row(correctness_0_1="1"), self.row(id="Q2", correctness_0_1="0"), self.row(id="Q3")])["test"]
        self.assertEqual(.5, result["metrics"]["correctness_0_1"]["mean"])
        self.assertEqual(2, result["metrics"]["correctness_0_1"]["graded"])

    def test_invalid_or_duplicate_rows_are_rejected(self):
        for rows in ([self.row(), self.row()], [self.row(correctness_0_1="NaN")]):
            with self.subTest(rows=rows), self.assertRaises(ValueError):
                summarize(rows)


if __name__ == "__main__":
    unittest.main()
