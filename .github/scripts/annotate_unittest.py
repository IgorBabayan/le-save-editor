#!/usr/bin/env python3
"""Turns the failures in a `python3 -m unittest -v` log into GitHub annotations (one ::error per failed test)."""

from __future__ import annotations

import re
import sys

BLOCK = re.compile(r"^={20,}\n(FAIL|ERROR): (.+?)\n-{20,}\n(.*?)(?=^={20,}\n|^-{20,}\nRan \d+ test)", re.S | re.M)


def annotations(log: str) -> list[str]:
    result = []
    for kind, test, traceback in BLOCK.findall(log):
        lines = [line for line in traceback.strip().splitlines() if line.strip()]
        # The assertion / exception lines and the test line that raised it say the most; keep the message short.
        summary = "\n".join(lines[-6:])
        text = summary.replace("%", "%25").replace("\r", "").replace("\n", "%0A")
        result.append(f"::error title=signing script test {kind.lower()}: {test.split(' ')[0]}::{text}")
    return result


def main(argv: list[str]) -> int:
    with open(argv[0], encoding="utf-8", errors="replace") as file:
        log = file.read()
    found = annotations(log)
    for line in found:
        print(line)
    if not found:
        tail = "%0A".join(line.replace("%", "%25") for line in log.strip().splitlines()[-6:]) or "no output"
        print(f"::error title=signing script tests::{tail}")
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
