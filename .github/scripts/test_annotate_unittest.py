"""Tests for annotate_unittest.py."""

from __future__ import annotations

import contextlib
import io
import os
import subprocess
import sys
import tempfile
import textwrap
import unittest

import annotate_unittest as au

FAILING_TESTS = textwrap.dedent('''
    import unittest

    class Sample(unittest.TestCase):
        def test_ok(self):
            pass

        def test_fails(self):
            self.assertEqual(1, 2, "100% different")

        def test_errors(self):
            raise ValueError("boom")
    ''')


class AnnotateUnittestTests(unittest.TestCase):
    def unittest_log(self, source: str) -> str:
        with tempfile.TemporaryDirectory() as folder:
            with open(os.path.join(folder, "test_sample.py"), "w") as file:
                file.write(source)
            result = subprocess.run([sys.executable, "-m", "unittest", "discover", "-s", folder, "-v"],
                                    capture_output=True, text=True)
        return result.stderr

    def test_one_annotation_per_failed_test(self) -> None:
        found = au.annotations(self.unittest_log(FAILING_TESTS))

        self.assertEqual(2, len(found))
        joined = "\n".join(found)
        self.assertIn("signing script test fail: test_fails", joined)
        self.assertIn("signing script test error: test_errors", joined)
        self.assertIn("ValueError: boom", joined)
        self.assertIn("100%25 different", joined)
        self.assertTrue(all("\n" not in line for line in found))

    def test_passing_log_has_no_annotations(self) -> None:
        self.assertEqual([], au.annotations(self.unittest_log("import unittest\n\nclass A(unittest.TestCase):\n"
                                                              "    def test_ok(self):\n        pass\n")))

    def test_main_falls_back_to_the_end_of_the_log(self) -> None:
        with tempfile.NamedTemporaryFile("w", suffix=".log", delete=False) as file:
            file.write("ImportError: no module named x\n50% done\n")
        self.addCleanup(os.remove, file.name)
        out = io.StringIO()
        with contextlib.redirect_stdout(out):
            self.assertEqual(0, au.main([file.name]))

        self.assertIn("::error title=signing script tests::ImportError: no module named x%0A50%25 done", out.getvalue())


if __name__ == "__main__":
    unittest.main()
