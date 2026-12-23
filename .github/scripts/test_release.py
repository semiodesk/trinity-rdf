"""Tests for release.py, run by `python3 -m unittest discover -s .github/scripts`.

The packages are built here, small, with the two things the check reads from an assembly: the version stamp
as metadata holds it, and an embedded PDB with a Source Link document. STALE is the defect the check was
written for: the package names the released commit, and the assembly in it was built from an earlier one.
"""
import io
import os
import tempfile
import unittest
import zipfile
import zlib
from contextlib import redirect_stderr, redirect_stdout
from unittest import mock

import release
from release import PACKAGES, ReleaseError, check_packages, ci_state, parse_tag, version_prefix

COMMIT = "da4fb06dc6595250c1f6e8046777016cdd4f21cc"
EARLIER = "75aac5b21b347f4acf16c19f7449d587f8d307a3"
VERSION = "2.0.0-rc.7"
CHANGELOG = "# Changelog\n\n## [Unreleased]\n\n## [2.0.0-rc.7] - 2026-12-23\n\n## [2.0.0] - unreleased\n"


def assembly(version=VERSION, commit=COMMIT, source_link=None):
    stamp = f"{version}+{commit}".encode()
    document = f'{{"documents":{{"/_/*":"https://raw.githubusercontent.com/o/r/{source_link or commit}/*"}}}}'.encode()
    deflate = zlib.compressobj(wbits=-15)
    symbols = deflate.compress(document) + deflate.flush()
    return (b"MZ....\x01\x00" + bytes([len(stamp)]) + stamp + b"\x00\x00.."
            + b"MPDB" + len(document).to_bytes(4, "little") + symbols + b"trailing")


def nuspec(package_id, version=VERSION, commit=COMMIT, dependency=VERSION, notes="Notes"):
    return (f'<package><metadata><id>{package_id}</id><version>{version}</version>'
            f'<license type="expression">MIT</license><readme>README.md</readme><releaseNotes>{notes}</releaseNotes>'
            f'<repository type="git" url="https://github.com/o/r" commit="{commit}" />'
            f'<dependencies><group targetFramework=".NETStandard2.0">'
            f'<dependency id="Semiodesk.Trinity" version="{dependency}" exclude="Build,Analyzers" />'
            f'<dependency id="dotNetRdf.Client" version="3.5.2" /></group></dependencies></metadata></package>')


class PackagesTest(unittest.TestCase):
    def setUp(self):
        directory = tempfile.TemporaryDirectory()
        self.addCleanup(directory.cleanup)
        self.directory = directory.name
        for package_id in PACKAGES:
            self.write(package_id)

    def write(self, package_id, manifest=None, content=None, file=None):
        with zipfile.ZipFile(os.path.join(self.directory, f"{file or package_id}.nupkg"), "w") as package:
            package.writestr(f"{package_id}.nuspec", "\ufeff" + (manifest or nuspec(package_id)))
            for name, data in (content or {f"lib/netstandard2.0/{package_id}.dll": assembly()}).items():
                package.writestr(name, data)

    def check(self, version=VERSION, commit=COMMIT):
        output = io.StringIO()
        with redirect_stdout(output):
            ok = check_packages(self.directory, version, commit)
        return ok, output.getvalue()

    def assertRefused(self, *texts):
        ok, output = self.check()
        self.assertFalse(ok, output)
        for text in texts:
            self.assertIn(text, output)

    def test_the_packages_of_the_release_pass(self):
        ok, output = self.check()
        self.assertTrue(ok, output)

    def test_a_stale_assembly_is_refused(self):
        self.write("Semiodesk.Trinity.Fuseki", content={
            "lib/netstandard2.0/Semiodesk.Trinity.Fuseki.dll": assembly("2.0.0", EARLIER)})
        self.assertRefused("Semiodesk.Trinity.Fuseki: WRONG", f"is stamped 2.0.0+{EARLIER}, not {VERSION}+{COMMIT}",
                           f"has Source Link for {EARLIER}")

    def test_one_stale_assembly_among_several_is_refused(self):
        self.write("Semiodesk.Trinity", content={
            "lib/netstandard2.0/Semiodesk.Trinity.dll": assembly(),
            "lib/net8.0/Semiodesk.Trinity.dll": assembly(),
            "analyzers/dotnet/cs/Semiodesk.Trinity.Generator.dll": assembly(commit=EARLIER)})
        self.assertRefused("analyzers/dotnet/cs/Semiodesk.Trinity.Generator.dll is stamped")

    def test_the_tools_own_assembly_is_checked(self):
        self.write("Semiodesk.Trinity.Vocabulary.Tool", content={
            "tools/net8.0/any/Semiodesk.Trinity.Vocabulary.dll": assembly(),
            "tools/net8.0/any/trinity-vocab.dll": assembly("2.0.0")})
        self.assertRefused("tools/net8.0/any/trinity-vocab.dll is stamped 2.0.0+")

    def test_source_link_to_another_commit_is_refused(self):
        self.write("Semiodesk.Trinity", content={"lib/net8.0/Semiodesk.Trinity.dll": assembly(source_link=EARLIER)})
        self.assertRefused(f"has Source Link for {EARLIER}, not for {COMMIT}")

    def test_an_assembly_without_symbols_or_stamp_is_refused(self):
        self.write("Semiodesk.Trinity", content={"lib/net8.0/Semiodesk.Trinity.dll": b"MZ"})
        self.assertRefused("is stamped with no version", "has Source Link for no commit")

    def test_other_assemblies_are_not_checked(self):
        self.write("Semiodesk.Trinity.Virtuoso", content={
            "lib/netstandard2.0/Semiodesk.Trinity.Virtuoso.dll": assembly(),
            "lib/netstandard2.0/OpenLink.Data.Virtuoso.dll": b"MZ"})
        self.assertTrue(self.check()[0])

    def test_a_package_without_an_assembly_is_refused(self):
        self.write("Semiodesk.Trinity", content={"README.md": b"text"})
        self.assertRefused("The package holds no assembly of this repository.")

    def test_a_missing_package_is_refused(self):
        os.remove(os.path.join(self.directory, "Semiodesk.Trinity.Oxigraph.nupkg"))
        self.assertRefused("Semiodesk.Trinity.Oxigraph: MISSING")

    def test_an_empty_directory_is_refused(self):
        for name in os.listdir(self.directory):
            os.remove(os.path.join(self.directory, name))
        self.assertRefused("Semiodesk.Trinity: MISSING")

    def test_an_unknown_package_is_refused(self):
        self.write("Semiodesk.Trinity.Stardog")
        self.assertRefused("Semiodesk.Trinity.Stardog: WRONG", "not in the PACKAGES list")

    def test_a_second_version_of_a_package_is_refused(self):
        self.write("Semiodesk.Trinity", nuspec("Semiodesk.Trinity", version="2.0.0-rc.6"), file="Semiodesk.Trinity.old")
        self.assertRefused("has version 2.0.0-rc.6, not 2.0.0-rc.7", "more than one package with this id")

    def test_the_package_must_name_the_commit_and_the_same_version_of_the_core(self):
        self.write("Semiodesk.Trinity.GraphDB", nuspec("Semiodesk.Trinity.GraphDB", commit=EARLIER, dependency="2.0.0"))
        self.assertRefused(f"does not name the commit {COMMIT}", "depends on Semiodesk.Trinity 2.0.0, not on 2.0.0-rc.7")

    def test_a_package_without_release_notes_is_refused(self):
        self.write("Semiodesk.Trinity", nuspec("Semiodesk.Trinity", notes=""))
        self.assertRefused("The package has no releaseNotes.")


class TagTest(unittest.TestCase):
    def test_a_prerelease_and_a_release(self):
        self.assertEqual(("2.0.0-rc.7", "rc.7"), parse_tag("v2.0.0-rc.7", "2.0.0", CHANGELOG))
        self.assertEqual(("2.0.0", ""), parse_tag("v2.0.0", "2.0.0", CHANGELOG))

    def test_a_tag_that_is_no_version_is_refused(self):
        for tag in ("2.0.0", "v2.0", "v2.0.0-", "v2.0.0-rc..7", "v2.0.0 -p:X=1", "v2.0.0\n", "vnext", "v2.0.0+build"):
            with self.subTest(tag=tag), self.assertRaisesRegex(ReleaseError, "is not a version"):
                parse_tag(tag, "2.0.0", CHANGELOG)

    def test_another_version_than_the_repository_has_is_refused(self):
        with self.assertRaisesRegex(ReleaseError, "does not match VersionPrefix 2.0.0"):
            parse_tag("v2.1.0", "2.0.0", CHANGELOG)

    def test_a_version_without_release_notes_is_refused(self):
        with self.assertRaisesRegex(ReleaseError, "no section for 2.0.0-rc.8"):
            parse_tag("v2.0.0-rc.8", "2.0.0", CHANGELOG)

    def test_the_repository_has_a_version_prefix(self):
        self.assertRegex(version_prefix(release.read("Directory.Build.props")), r"^\d+\.\d+\.\d+$")

    def test_a_commit_off_the_release_branches_is_refused(self):
        errors = io.StringIO()
        with mock.patch.object(release, "RELEASE_BRANCHES", ("no-such-branch",)), \
                mock.patch.object(release, "read", {"Directory.Build.props": "<VersionPrefix>2.0.0</VersionPrefix>",
                                                    "CHANGELOG.md": CHANGELOG}.get), redirect_stderr(errors):
            self.assertEqual(1, release.main(["tag", "v2.0.0-rc.7"]))
        self.assertIn("on neither develop nor master", errors.getvalue())


class CiTest(unittest.TestCase):
    PASSED = {"status": "completed", "conclusion": "success"}
    FAILED = {"status": "completed", "conclusion": "failure"}
    RUNNING = {"status": "in_progress", "conclusion": None}

    def test_the_state_of_a_commit(self):
        for runs, state in (([], "none"), ([self.RUNNING], "running"), ([self.FAILED], "failed"),
                            ([self.FAILED, self.RUNNING], "running"), ([self.FAILED, self.PASSED], "passed")):
            with self.subTest(runs=runs):
                self.assertEqual(state, ci_state(runs))

    def run_ci(self, *answers):
        clock = iter(range(0, 10 ** 6, 600))
        with mock.patch.object(release, "ci_runs", side_effect=answers), mock.patch("release.time.sleep") as sleep, \
                mock.patch("release.time.monotonic", side_effect=lambda: next(clock)), \
                redirect_stdout(io.StringIO()), redirect_stderr(io.StringIO()) as errors:
            return release.main(["ci", COMMIT]), sleep.call_count, errors.getvalue()

    def test_it_waits_for_a_run_that_is_not_there_yet(self):
        self.assertEqual((0, 2, ""), self.run_ci([], [self.RUNNING], [self.PASSED]))

    def test_it_stops_at_a_failure(self):
        code, waits, error = self.run_ci([self.FAILED])
        self.assertEqual((1, 0), (code, waits))
        self.assertIn("CI has failed", error)

    def test_it_gives_up_when_there_is_no_run(self):
        code, _, error = self.run_ci(*[[]] * 10)
        self.assertEqual(1, code)
        self.assertIn("no run was found", error)


if __name__ == "__main__":
    unittest.main()
