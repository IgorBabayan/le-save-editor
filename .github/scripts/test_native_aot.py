"""The editor is released as a Native AOT executable: project file, release workflow, installer and XAML must agree.

Native AOT has no JIT and no reflection-based fallbacks, so code that works in a normal build (and in the unit tests,
which run on the .NET runtime) can fail only in the released editor. These checks keep such code out.
"""

from __future__ import annotations

import pathlib
import re
import unittest

ROOT = pathlib.Path(__file__).resolve().parents[2]
EDITOR = ROOT / "LE.SaveEditor"
PROJECT = EDITOR / "LE.SaveEditor.csproj"
WORKFLOW = ROOT / ".github" / "workflows" / "release-installer.yml"
INSTALLER = ROOT / "installer" / "LE.SaveEditor.iss"

# Roslyn warnings for code that needs reflection (IL2026), a JIT (IL3050) or assembly files (IL3000).
AOT_WARNINGS = {"IL2026", "IL3000", "IL3050"}


def job(workflow: str, name: str) -> str:
    """Text of one job of the workflow (up to the next job)."""
    start = workflow.index(f"\n  {name}:\n")
    following = re.search(r"\n  [a-z]+:\n", workflow[start + 1:])
    return workflow[start:start + 1 + following.start()] if following else workflow[start:]


def step(job_text: str, name: str) -> str:
    """Text of one step of a job (up to the next step)."""
    start = job_text.index(f"- name: {name}\n")
    following = job_text.find("\n      - name: ", start)
    return job_text[start:] if following < 0 else job_text[start:following]


class ProjectTests(unittest.TestCase):
    def setUp(self):
        self.project = PROJECT.read_text(encoding="utf-8")

    def test_publish_is_native_aot(self):
        self.assertRegex(self.project, r"<PublishAot>true</PublishAot>")

    def test_compiled_bindings_are_the_default(self):
        self.assertRegex(
            self.project, r"<AvaloniaUseCompiledBindingsByDefault>true</AvaloniaUseCompiledBindingsByDefault>")

    def test_aot_unsafe_code_does_not_compile(self):
        errors = re.search(r"<WarningsAsErrors>(.*?)</WarningsAsErrors>", self.project)

        self.assertIsNotNone(errors)
        self.assertLessEqual(AOT_WARNINGS, set(errors.group(1).split(";")))

    def test_native_symbols_are_not_published(self):
        self.assertRegex(
            self.project, r"<CopyOutputSymbolsToPublishDirectory>false</CopyOutputSymbolsToPublishDirectory>")


class XamlTests(unittest.TestCase):
    """Reflection bindings find their properties by name at run time; trimming may have removed them."""

    def test_views_have_no_reflection_bindings(self):
        offenders = []
        for path in sorted(EDITOR.rglob("*.axaml")):
            if {"bin", "obj"} & set(path.relative_to(EDITOR).parts):
                continue
            for number, line in enumerate(path.read_text(encoding="utf-8").splitlines(), start=1):
                if re.search(r"\{ReflectionBinding\b|x:CompileBindings\s*=\s*\"False\"", line, re.IGNORECASE):
                    offenders.append(f"{path.relative_to(ROOT)}:{number}")

        self.assertEqual([], offenders)

    def test_views_exist(self):
        self.assertTrue(any(EDITOR.rglob("*.axaml")))

    def test_palettes_are_classes(self):
        """ThemeService creates palettes with "new": loading XAML by its avares:// address is not trim-safe."""
        palettes = sorted((EDITOR / "Themes" / "Colors").glob("*.axaml"))

        self.assertTrue(palettes)
        for palette in palettes:
            with self.subTest(palette=palette.name):
                self.assertIn(
                    f'x:Class="LE.SaveEditor.Themes.Colors.{palette.stem}Palette"',
                    palette.read_text(encoding="utf-8"))

    def test_sources_do_not_load_xaml_by_address(self):
        offenders = [
            str(path.relative_to(ROOT))
            for path in sorted(EDITOR.rglob("*.cs"))
            if not {"bin", "obj"} & set(path.relative_to(EDITOR).parts)
            and re.search(r"AvaloniaXamlLoader\.Load\(\s*new Uri", path.read_text(encoding="utf-8-sig"))
        ]

        self.assertEqual([], offenders)


class WorkflowTests(unittest.TestCase):
    def setUp(self):
        self.workflow = WORKFLOW.read_text(encoding="utf-8")

    def test_editor_is_published_native_on_every_platform(self):
        for name in ("windows", "linux"):
            with self.subTest(job=name):
                publish = step(job(self.workflow, name), "Publish editor (Native AOT)")

                self.assertIn("dotnet publish ${{ env.PROJECT }}", publish)
                self.assertIn("-r ${{ env.RUNTIME }}", publish)
                # Native AOT is self-contained by definition; the switches of the runtime-based publish must be gone.
                self.assertNotIn("--self-contained", publish)
                self.assertNotIn("PublishAot=false", publish)
                self.assertNotIn("PublishSingleFile", publish)

    def test_every_platform_checks_the_editor_is_native(self):
        for name in ("windows", "linux"):
            with self.subTest(job=name):
                text = job(self.workflow, name)
                check = step(text, "Check the editor is native")

                self.assertIn("LE.SaveEditor.dll", check)
                self.assertLess(
                    text.index("- name: Publish editor (Native AOT)"), text.index("- name: Check the editor is native"))

    def test_packages_are_built_on_their_own_system(self):
        """Native AOT cannot cross-compile."""
        self.assertRegex(job(self.workflow, "windows"), r"runs-on: windows-")
        self.assertRegex(job(self.workflow, "linux"), r"runs-on: ubuntu-")

    def test_linux_image_is_pinned_and_its_glibc_checked(self):
        linux = job(self.workflow, "linux")
        image = re.search(r"runs-on: (\S+)", linux).group(1)

        self.assertNotEqual("ubuntu-latest", image)
        self.assertRegex(linux, r'MAX_GLIBC: "\d+\.\d+"')
        self.assertIn("GLIBC_", step(linux, "Check the editor is native"))

    def test_linux_has_the_native_toolchain(self):
        linux = job(self.workflow, "linux")
        install = step(linux, "Install Native AOT prerequisites")

        self.assertIn("clang", install)
        self.assertIn("zlib1g-dev", install)
        self.assertLess(
            linux.index("- name: Install Native AOT prerequisites"), linux.index("- name: Publish editor (Native AOT)"))

    def test_database_generator_keeps_its_runtime(self):
        """Entity Framework Core is not Native AOT compatible."""
        for name in ("windows", "linux"):
            with self.subTest(job=name):
                publish = step(job(self.workflow, name), "Publish database generator (self-contained)")

                self.assertIn("${{ env.DB_PROJECT }}", publish)
                self.assertIn("--self-contained true", publish)

    def test_database_generator_is_not_native(self):
        project = (ROOT / "LE.SaveEditor.DB" / "LE.SaveEditor.DB.csproj").read_text(encoding="utf-8-sig")

        self.assertNotIn("PublishAot", project)


class InstallerTests(unittest.TestCase):
    """An update over a runtime-based install must not leave its 200 runtime files behind."""

    def setUp(self):
        installer = INSTALLER.read_text(encoding="utf-8")
        # Section headers stand alone on a line (comments mention them too).
        self.section = installer[installer.index("\n[InstallDelete]\n"):installer.index("\n[Files]\n")]

    def test_update_removes_the_old_runtime(self):
        for name in (r"{app}\*.dll", r"{app}\LE.SaveEditor.deps.json", r"{app}\LE.SaveEditor.runtimeconfig.json"):
            with self.subTest(name=name):
                self.assertIn(f'Type: files; Name: "{name}"', self.section)

    def test_update_keeps_the_database_generator(self):
        entries = [line for line in self.section.splitlines() if line.startswith("Type:")]

        self.assertTrue(entries)
        for entry in entries:
            self.assertNotIn("Tools", entry)
            self.assertNotIn("filesandordirs", entry)


if __name__ == "__main__":
    unittest.main()
