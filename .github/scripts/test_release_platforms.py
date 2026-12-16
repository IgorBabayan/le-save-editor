"""The editor is released for Windows and Linux only: project file and release workflow must agree on that."""

from __future__ import annotations

import pathlib
import re
import unittest

ROOT = pathlib.Path(__file__).resolve().parents[2]
PLATFORMS = {"win-x64", "linux-x64"}


class ReleasePlatformsTests(unittest.TestCase):
    def test_project_runtime_identifiers(self):
        project = (ROOT / "LE.SaveEditor" / "LE.SaveEditor.csproj").read_text(encoding="utf-8")
        identifiers = re.search(r"<RuntimeIdentifiers>(.*?)</RuntimeIdentifiers>", project)

        self.assertIsNotNone(identifiers)
        self.assertEqual(PLATFORMS, set(identifiers.group(1).split(";")))

    def test_release_workflow_packages(self):
        workflow = (ROOT / ".github" / "workflows" / "release-installer.yml").read_text(encoding="utf-8")
        packages = re.findall(r"^\s+name: package-(.+?)\s*$", workflow, re.MULTILINE)

        self.assertEqual(sorted(PLATFORMS), sorted(packages))

    def test_release_waits_for_every_package(self):
        workflow = (ROOT / ".github" / "workflows" / "release-installer.yml").read_text(encoding="utf-8")
        release = workflow[workflow.index("\n  release:\n"):]
        needs = re.search(r"^    needs: \[(.*)\]$", release, re.MULTILINE)

        self.assertIsNotNone(needs)
        self.assertEqual({"version", "windows", "linux"}, {name.strip() for name in needs.group(1).split(",")})


if __name__ == "__main__":
    unittest.main()
