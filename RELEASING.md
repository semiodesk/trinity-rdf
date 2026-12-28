# Releasing Semiodesk.Trinity

**Pushing a version tag publishes a release.** `.github/workflows/publish.yml` builds the tagged commit, checks
the packages, waits for an approval and pushes them to nuget.org
([ADR-0062](doc/adr/0062-publish-from-github-actions.md)). No nuget.org key is stored anywhere: the workflow
gets one that is valid for an hour, through trusted publishing.

Six packages ship together at the **same version**:

| Package | Notes |
|---|---|
| `Semiodesk.Trinity` | Core library **+ the source generator** (shipped as an analyzer) |
| `Semiodesk.Trinity.Virtuoso` | Virtuoso store backend |
| `Semiodesk.Trinity.Fuseki` | Fuseki store backend |
| `Semiodesk.Trinity.GraphDB` | GraphDB store backend |
| `Semiodesk.Trinity.Oxigraph` | Oxigraph store backend |
| `Semiodesk.Trinity.Vocabulary.Tool` | **`dotnet tool`**, command `trinity-vocab` (ADR-0014). Installed with `dotnet tool install -g`, not referenced as a package, but published the same way |

## Release

1. **Choose the version.** It is `VersionPrefix` in `Directory.Build.props`, plus a label for a prerelease. The
   label is only in the tag: `v2.1.0-rc.1` needs `VersionPrefix` 2.1.0. A breaking change is a **major** bump.
2. **Write the release notes** in a pull request to `develop`:
   - `CHANGELOG.md`: turn `[Unreleased]` into a section for this version, and add its link at the end of the file.
     Compare it with the pull requests merged since the last tag, and call out the breaking changes.
   - `PackageReleaseNotes` in `Directory.Build.props`: the headline. This is what nuget.org shows.
3. **Merge it, then tag the merge commit:**
   ```bash
   git switch develop && git pull
   git tag v<version>
   git push origin v<version>
   ```
4. **Try the packages** (optional). The run's `build` job keeps them as the artifact `nupkg`.
5. **Approve the run.** GitHub asks for it once the packages are built and checked. **A version on nuget.org can
   never be replaced**, only unlisted.
6. **Confirm** that the packages appear on nuget.org, which takes some minutes, and restore cleanly in a new project.

The workflow refuses the tag if its version does not match `VersionPrefix`, if `CHANGELOG.md` has no section for it,
if the commit is not on `develop` or `master`, or if CI failed for that commit. It waits if CI is still running.

### If something goes wrong

- **Before the approval:** reject the run, and delete the tag with `git push --delete origin v<version>` and
  `git tag -d v<version>`. Fix the problem, merge, and tag again.
- **The push failed halfway:** start the failed job again. Packages that are already there are skipped.
- **A faulty version is published:** unlist it on nuget.org and release the next version.

## Setup

This is done once. It is listed here because the parts have to match each other.

- **nuget.org, Trusted Publishing:** a policy with package owner `Semiodesk`, repository owner `semiodesk`, repository
  `trinity-rdf`, workflow file `publish.yml` and environment `nuget`. Allow new versions of existing packages only.
- **nuget.org, package owners:** `Semiodesk` has to be an owner of all six packages. A policy covers the packages of
  one owner.
- **nuget.org, certificates:** none may be registered for the owner. Packages are pushed unsigned, and nuget.org adds
  its own signature. The old Semiodesk certificate has expired, so do not bring back a signing step without a
  valid one.
- **GitHub, environment `nuget`:** requires an approval, and accepts only tags that match `v*`.
- **`publish.yml`** logs in as the nuget.org account that created the policy.

**A new package** needs two more steps: add its id to `PACKAGES` in `.github/scripts/release.py`, and upload its first
version by hand.

## By hand

Only if the workflow cannot be used. Work in a clean checkout of the tagged commit, with an API key from nuget.org:

```bash
dotnet build Semiodesk.Trinity.sln -c Release -p:VersionSuffix=<label>
dotnet pack  Semiodesk.Trinity.sln -c Release --no-build -p:VersionSuffix=<label> -o ./artifacts/<version>
python3 .github/scripts/release.py packages ./artifacts/<version> --suffix <label>
dotnet nuget push "./artifacts/<version>/*.nupkg" \
  --source https://api.nuget.org/v3/index.json --api-key "$NUGET_API_KEY" --skip-duplicate
```

For a release without a label, leave out `-p:VersionSuffix` and `--suffix`. Do not push if the third command reports a
problem.

`AssemblyVersion` and `FileVersion` stay `2.0.0.0`, because an assembly version cannot carry a label. The full version
and the commit are in `AssemblyInformationalVersion`.
