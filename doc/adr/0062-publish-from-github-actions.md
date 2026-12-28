# 0062. A version tag publishes to nuget.org from GitHub Actions, after an approval and without a stored key

Date: 2026-12-23

## Status
Accepted. Amends [0012](0012-packaging-and-distribution.md) and
[0015](0015-modernize-target-frameworks-and-ci.md), which left publishing to a maintainer's machine.

## Context
Releases were packed and pushed by hand (`RELEASING.md`), so that no nuget.org key had to live in the
repository or in CI. Two things changed.

- **nuget.org accepts GitHub's word for who is calling.** With trusted publishing, a workflow proves its
  repository, file and environment with a signed token, and gets a key that is valid for one hour. The reason
  for publishing by hand is gone.
- **Packing by hand went wrong without a sign.** Five projects set `GeneratePackageOnBuild`. `dotnet pack` does
  not build such a project, it packs what was built last. In rc.6, every assembly of the core and the four
  adapters is stamped `2.0.0` from a commit before the release, inside a package that names the released
  commit and `2.0.0-rc.6`. The code was the same, because only the release notes had changed in between.
  Nothing would have reported it if it had not been. The first attempt at rc.7 had the same fault, and was
  found because a test program printed the assembly's version.

A version on nuget.org can be unlisted but never replaced. So the check has to come before the push.

## Decision
- **Pushing a tag `v<version>` publishes that version** (`.github/workflows/publish.yml`). The tag is refused
  unless its version is `VersionPrefix` with an optional label, `CHANGELOG.md` has a section for it, and its
  commit is on `develop` or `master`.
- **CI must have passed for the tagged commit.** The workflow waits for a run in progress. It does not run
  the tests again: CI ran them on the same commit, with the store suites.
- **The packages are checked from the inside** by `.github/scripts/release.py`: the six expected ids and no other,
  and in every assembly built here the version stamp and the Source Link commit. The published rc.6 packages fail
  this check. CI and `check.sh` run it as well, on every change, so it is not first used at a release.
- **`GeneratePackageOnBuild` is removed.** `dotnet pack` then builds what it packs. CI used the setting to test
  packaging on pull requests, and packs explicitly instead.
- **A person approves each release**, through the GitHub environment `nuget`. The packages are an artifact of the
  run by then, so they can be tried out first. The environment accepts `v*` tags only.
- **The job that can log in runs no code from this repository.** It downloads the artifact, logs in and pushes.
  `NuGet/login` is pinned to a commit, because a moved tag there could publish anything.
- **A new package's first version is uploaded by hand.** `release.py` refuses an id it does not list, and the
  policy on nuget.org needs to allow only new versions of existing packages.

## Consequences
- A release needs no local build and no key. `RELEASING.md` keeps the manual way for when GitHub or the policy
  does not work.
- **The names `publish.yml` and `nuget` are part of the policy on nuget.org.** Renaming either breaks the login.
- **All packages need the same owner on nuget.org**, since a policy covers the packages of one owner.
- By default GitHub lets a repository administrator bypass an environment's approval. That is a setting of the
  environment, not of this repository's files.
- A mistake in `publish.yml` itself shows only at the next tag. The parts that decide something are in
  `release.py`, which has unit tests.

## Alternatives rejected
- **An API key as a repository secret.** It works from any workflow and any branch, it has to be renewed every
  year, and whoever reads it can publish.
- **Publishing every merge to `develop`.** A release is a decision with release notes, and a version cannot be
  taken back.
- **Publishing when a GitHub Release is created.** The repository has never used them, and a tag is what the
  release procedure already ended with.
- **Publishing the packages CI builds on `develop`.** They have no prerelease label, so an rc would need another
  build anyway.

## Related
- [0049](0049-quality-gates-and-pre-commit-check.md): the local check that runs the package check.
- [0054](0054-vulnerable-dependency-gate.md): the gate on what the packages depend on.
