#!/usr/bin/env python3
"""The checks between a version tag and nuget.org, where a published version can never be replaced (ADR-0062).

Usage: release.py tag <tag>                      may this tag be released? Prints version= and suffix=
       release.py ci <commit>                    waits until CI has passed for the commit
       release.py packages <directory> [--suffix <label>]
                                                 are these the packages of this commit and version?

.github/workflows/publish.yml runs all three. The `build` job in ci.yml and a local .github/scripts/check.sh
run the last one, so a packaging mistake shows on the pull request that makes it and not at a release.

The last check exists because of rc.6 and the first attempt at rc.7. `dotnet pack` does not build a project
that sets GeneratePackageOnBuild, so their packages held assemblies stamped `2.0.0` from an earlier commit,
inside a package that named the right one. Nothing reported it. So the stamp and the Source Link commit are
read from every assembly, not from the package's own description of itself.
"""
import argparse
import glob
import json
import os
import re
import subprocess
import sys
import time
import zipfile
import zlib

from changed_lines import git, repo_root

# Every package a release consists of. An unlisted one fails the check, as a missing one does, so a new
# package is never published by accident. Its first version is uploaded by hand (RELEASING.md).
PACKAGES = (
    "Semiodesk.Trinity",
    "Semiodesk.Trinity.Fuseki",
    "Semiodesk.Trinity.GraphDB",
    "Semiodesk.Trinity.Oxigraph",
    "Semiodesk.Trinity.Virtuoso",
    "Semiodesk.Trinity.Vocabulary.Tool",
)

RELEASE_BRANCHES = ("origin/develop", "origin/master")

# Assemblies built from this repository. The others in a package, such as the OpenLink provider and the
# tool's dependencies, carry versions of their own.
OWN_ASSEMBLY = re.compile(r"(?:^|/)(?:Semiodesk\.Trinity[^/]*|trinity-vocab)\.dll$")

LABEL = r"[0-9A-Za-z-]+(?:\.[0-9A-Za-z-]+)*"
TAG = re.compile(rf"v(\d+\.\d+\.\d+)(?:-({LABEL}))?")
# AssemblyInformationalVersion as the metadata holds it: the attribute's prolog, the text's length, the text.
STAMP = re.compile(rb"\x01\x00[\x00-\x7f](" + rf"\d+\.\d+\.\d+(?:-{LABEL})?\+[0-9a-f]{{40}}".encode() + rb")")
SOURCE_LINK = re.compile(rb"raw\.githubusercontent\.com/[^/]+/[^/]+/([0-9a-f]{40})/")

CI_TIMEOUT = 30 * 60
CI_INTERVAL = 30


class ReleaseError(Exception):
    pass


def version_prefix(props):
    match = re.search(r"<VersionPrefix>\s*([^<\s]+)\s*</VersionPrefix>", props)
    if not match:
        raise ReleaseError("Directory.Build.props has no VersionPrefix.")
    return match.group(1)


def full_version(prefix, suffix):
    return f"{prefix}-{suffix}" if suffix else prefix


def parse_tag(tag, prefix, changelog):
    """(version, suffix) of a tag, or ReleaseError if it does not name the version this commit describes."""
    match = TAG.fullmatch(tag)
    if not match:
        raise ReleaseError(f"The tag '{tag}' is not a version such as v2.0.0 or v2.0.0-rc.8.")
    if match.group(1) != prefix:
        raise ReleaseError(f"The tag '{tag}' does not match VersionPrefix {prefix} in Directory.Build.props.")
    version = tag[1:]
    if not re.search(rf"^## \[{re.escape(version)}\]", changelog, re.MULTILINE):
        raise ReleaseError(f"CHANGELOG.md has no section for {version}.")
    return version, match.group(2) or ""


def ci_state(runs):
    """'passed', 'running', 'failed' or 'none', from the CI runs of one commit.

    One success is enough: the commit is the same, and a pull request's run cancelled by a later push, or
    failed and started again, says nothing against it.
    """
    if any(run.get("conclusion") == "success" for run in runs):
        return "passed"
    if any(run.get("status") != "completed" for run in runs):
        return "running"
    return "failed" if runs else "none"


def debug_symbols(assembly):
    """The portable PDB embedded in an assembly, or b"" if it has none."""
    start = assembly.find(b"MPDB")
    if start < 0:
        return b""
    try:
        # The signature and the uncompressed size, four bytes each, then the deflated PDB.
        return zlib.decompressobj(-15).decompress(assembly[start + 8:])
    except zlib.error:
        return b""


def assembly_problems(name, assembly, version, commit):
    expected = f"{version}+{commit}"
    stamps = {stamp.decode() for stamp in STAMP.findall(assembly)}
    if stamps != {expected}:
        yield f"{name} is stamped {', '.join(sorted(stamps)) or 'with no version'}, not {expected}."
    commits = {found.decode() for found in SOURCE_LINK.findall(debug_symbols(assembly))}
    if commits != {commit}:
        yield f"{name} has Source Link for {', '.join(sorted(commits)) or 'no commit'}, not for {commit}."


def package_problems(path, version, commit):
    """(package id, problems) for one .nupkg file."""
    with zipfile.ZipFile(path) as package:
        names = package.namelist()
        manifest = next((name for name in names if name.endswith(".nuspec") and "/" not in name), None)
        if manifest is None:
            return None, [f"{os.path.basename(path)} has no .nuspec."]
        nuspec = package.read(manifest).decode("utf-8-sig")

        def element(name):
            match = re.search(rf"<{name}(?:\s[^>]*)?>(.*?)</{name}>", nuspec, re.DOTALL)
            return match.group(1).strip() if match else ""

        package_id = element("id")
        problems = []
        if element("version") != version:
            problems.append(f"The package has version {element('version')}, not {version}.")
        if f'commit="{commit}"' not in nuspec:
            problems.append(f"The package does not name the commit {commit}.")
        for required in ("license", "readme", "releaseNotes"):
            if not element(required):
                problems.append(f"The package has no {required}.")
        for dependency, wanted in re.findall(r'<dependency id="(Semiodesk\.[^"]+)" version="([^"]+)"', nuspec):
            if wanted != version:
                problems.append(f"It depends on {dependency} {wanted}, not on {version}.")

        assemblies = [name for name in names if OWN_ASSEMBLY.search(name)]
        if not assemblies:
            problems.append("The package holds no assembly of this repository.")
        for name in assemblies:
            problems.extend(assembly_problems(name, package.read(name), version, commit))

        return package_id, problems


def check_packages(directory, version, commit):
    """Prints one line per package and returns whether every one is right."""
    seen = set()
    ok = True
    for path in sorted(glob.glob(os.path.join(directory, "*.nupkg"))):
        package_id, problems = package_problems(path, version, commit)
        if package_id not in PACKAGES:
            problems.append("It is not in the PACKAGES list of release.py.")
        elif package_id in seen:
            problems.append("There is more than one package with this id.")
        seen.add(package_id)
        print(f"{package_id or os.path.basename(path)}: {'ok' if not problems else 'WRONG'}")
        for problem in problems:
            print(f"  - {problem}")
        ok = ok and not problems
    for missing in sorted(set(PACKAGES) - seen):
        print(f"{missing}: MISSING")
        ok = False
    print()
    print(f"{'All' if ok else 'Not all'} packages are those of {version} at {commit[:10]}.")
    return ok


def read(name):
    with open(os.path.join(repo_root(), name), encoding="utf-8-sig") as file:
        return file.read()


def tag_command(tag):
    version, suffix = parse_tag(tag, version_prefix(read("Directory.Build.props")), read("CHANGELOG.md"))
    released = any(
        subprocess.run(["git", "merge-base", "--is-ancestor", "HEAD", branch], stderr=subprocess.DEVNULL).returncode == 0
        for branch in RELEASE_BRANCHES)
    if not released:
        raise ReleaseError(f"The commit of '{tag}' is on neither develop nor master.")
    print(f"version={version}")
    print(f"suffix={suffix}")


def ci_runs(commit):
    repository = os.environ["GITHUB_REPOSITORY"]
    answer = subprocess.run(
        ["gh", "api", f"repos/{repository}/actions/workflows/ci.yml/runs?head_sha={commit}"],
        stdout=subprocess.PIPE, check=True).stdout
    return json.loads(answer)["workflow_runs"]


def ci_command(commit):
    deadline = time.monotonic() + CI_TIMEOUT
    while True:
        state = ci_state(ci_runs(commit))
        if state == "passed":
            print(f"CI has passed for {commit}.")
            return
        if state == "failed":
            raise ReleaseError(f"CI has failed for {commit}.")
        # A run shows up some seconds after the push, so none at first is not yet an answer.
        if time.monotonic() >= deadline:
            raise ReleaseError(f"CI has not passed for {commit} after {CI_TIMEOUT // 60} minutes "
                               f"({'no run was found' if state == 'none' else 'it is still running'}).")
        print(f"Waiting for CI on {commit} ({state}).", flush=True)
        time.sleep(CI_INTERVAL)


def main(arguments=None):
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    commands = parser.add_subparsers(dest="command", required=True)
    commands.add_parser("tag").add_argument("tag")
    commands.add_parser("ci").add_argument("commit")
    packages = commands.add_parser("packages")
    packages.add_argument("directory")
    packages.add_argument("--suffix", default="")
    options = parser.parse_args(arguments)

    try:
        if options.command == "tag":
            tag_command(options.tag)
        elif options.command == "ci":
            ci_command(options.commit)
        else:
            version = full_version(version_prefix(read("Directory.Build.props")), options.suffix)
            return 0 if check_packages(options.directory, version, git("rev-parse", "HEAD", text=True).strip()) else 1
    except ReleaseError as error:
        print(error, file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main())
