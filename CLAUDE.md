# CLAUDE.md

Guidance for Claude Code (and humans) working in this repository.

## What this is

**Semiodesk.Trinity** — an enterprise object mapper for building RDF knowledge-graph
applications in .NET. It maps RDFS/OWL terms to POCOs (`Resource` + `[RdfClass]`/
`[RdfProperty]`), sits on top of **dotNetRDF**, and offers LINQ-to-SPARQL and pluggable
store backends. Original author: Moritz Eberl (Semiodesk). After several unmaintained years
it is being **revived on modern .NET as a breaking 2.0**: the mapping is now produced by a
Roslyn **source generator** (not the old IL weaver), so builds are cross-platform with no
post-build tooling. Read `doc/adr/README.md` for the decisions and history.

## Working agreement

- **Stability before features.** Prefer small, reviewable, well-scoped changes. Confirm
  before broad refactors. Keep decisions in `doc/adr/` (add an ADR for significant choices).
- **2.0 is a deliberate breaking release.** The public runtime surface (`Resource`,
  `[RdfClass]`/`[RdfProperty]`, `IStore`/`IModel`, the stores, Turtle/JSON-LD I/O) is
  preserved, but the **authoring model changed**: mapped classes and their `[RdfProperty]`
  properties must now be `partial` (C# 13 / .NET 9+). The two consumers — ElectrixOS
  (`C:\Projects\elxgen`) and DevHub/Relay (`C:\Projects\DevHub`) — pin the old published
  **1.0.3.77** and will migrate to 2.0 on their own schedule; don't contort 2.0 to keep them
  building on the old style.
- **Verify, don't assume.** Run/build/observe before claiming something works — the whole
  suite is `dotnet test`-able now, so use it.

## Repo map

| Project | TFM | Role |
|---|---|---|
| `Trinity` | netstandard2.0;net8.0 | Core (multi-targets for `DateOnly`, ADR-0053): `Resource`, `PropertyMapping<T>`, `IStore`/`IModel`, `StoreFactory`, LINQ, in-memory + SPARQL-endpoint stores |
| `Trinity.Generator` | netstandard2.0 | **Roslyn source generator** (ships as an analyzer in the package): emits `PropertyMapping<T>` fields + `GetValue`/`SetValue` + `GetTypes()` for `partial` `[RdfClass]`/`[RdfProperty]` classes |
| `Trinity.Virtuoso` | netstandard2.0 | Virtuoso backend — OpenLink provider vendored as a self-recompiled netstandard2.0 DLL (cross-platform) |
| `Trinity.GraphDB` | netstandard2.0 | GraphDB backend |
| `Trinity.Fuseki` | netstandard2.0 | Fuseki backend |
| `Trinity.Oxigraph` | netstandard2.0 | Oxigraph backend — own `OxigraphConnector` over `SparqlHttpProtocolConnector` (`/store`, `/query`, `/update`) |
| `Trinity.Vocabulary` | netstandard2.0 | Vocabulary **parse+emit engine** — reads RDF, emits the `Ontology` classes `OntologyDiscovery` reflects on (ADR-0014) |
| `Trinity.Vocabulary.Cli` | net8.0 | `dotnet tool` front end, command `trinity-vocab`, package `Semiodesk.Trinity.Vocabulary.Tool` |
| `Trinity.Tests` | net8.0 | NUnit in-memory suite (fully generator-driven, no weaver) |
| `tests/Trinity.Generator.Tests` | net8.0 | Source-generator validation, incl. the TRIN diagnostics |
| `tests/Trinity.Vocabulary.Tests` | net8.0 | Vocabulary generator + `trinity-vocab`: term classification, all four RDF formats, determinism, sanitization/collisions, manifest reading, the check-mode exit codes, a member-compatibility check against the committed vocabularies, and a round-trip that compiles generated source and asserts `OntologyDiscovery` finds it |
| `tests/Trinity.Tests.{Virtuoso,Fuseki,Fuseki5,GraphDB,Oxigraph}` | net8.0 | Store integration tests — self-provision the server via Testcontainers/Docker (ADR-0036); run in the `stores` CI matrix job, not the fast `build` job. `Fuseki` runs on Fuseki 6; `Fuseki5` compiles the same sources with its own `FusekiContainer.Image.cs` and without the RDF 1.2 tests, until Fuseki 5 is dropped (ADR-0055) |
| `benchmarks/Trinity.Benchmarks` | net8.0 | BenchmarkDotNet cross-store harness (ADR-0050) — reuses the store suites' container fixtures; each workload pairs the mapped path with its raw-SPARQL baseline and verifies the work landed. Not a test suite; only a smoke run is in CI |
| `doc/adr/` | — | Architecture Decision Records |

Retired in 2.0: `Trinity.CilGenerator` (the cilg weaver, ADR-0013), `Trinity.OntologyGenerator`
(the net4x vocab tool — replaced by `Trinity.Vocabulary` + `trinity-vocab`, ADR-0014), the
`build/Semiodesk.Trinity.targets`, `build.cake`/`appveyor.yml`, and the `Documentation` docfx
project (removed from the solution; docs build separately).

## Build & test

Prereq: **.NET 10 SDK only** — no .NET Framework targeting packs, no Visual Studio. Everything
is netstandard2.0 / net8.0 and builds cross-platform.

The **quality gates** and the pre-commit hook need more (ADR-0049):
- **python3** and **GNU `timeout`** — the hook's own prerequisites; without either a commit is
  blocked, naming the missing one. Stock macOS has no `timeout`: `brew install coreutils` (as `gtimeout`).
- **Node/`npx`**, with network access on first use to fetch the pinned jscpd — optional locally
  (duplication is reported *not run* without it), enforced in CI.
- **Network access to nuget.org** for its vulnerability data — optional locally (the vulnerable-package
  check is reported *not run* offline), enforced in CI.
- **Docker** with the store suites' pinned images — optional locally (those suites are reported
  *not run*), enforced in CI.

```bash
dotnet build Semiodesk.Trinity.sln -c Release          # whole solution, SDK-only
dotnet test Trinity.Tests/Trinity.Tests.csproj         # 2340 passed, 3 skipped (quarantined), 0 failed
dotnet test tests/Trinity.Generator.Tests/Trinity.Generator.Tests.csproj   # 42 passed
dotnet test tests/Trinity.Vocabulary.Tests/Trinity.Vocabulary.Tests.csproj # 29 passed
dotnet pack Trinity/Trinity.csproj -c Release          # -> Semiodesk.Trinity.2.0.0.nupkg
TRINITY_BENCH_BACKENDS=InMemory dotnet run -c Release --project benchmarks/Trinity.Benchmarks -- --filter "*"   # see benchmarks/README.md
```

- The 3 skipped tests are `[Ignore]`d and tracked in `doc/known-test-failures.md`: one open semantics
  decision counted twice (polymorphic base-type queries, ADR-0037), and **removing** a blank-node-valued
  link (ADR-0039) — the only quarantined case that is an outright defect. Its *read* half was fixed by
  ADR-0046 and is covered by `CanReadBlankNodeValuedLink`; what remains is that a blank node is not legal
  in a SPARQL `DELETE` template. No missing LINQ translation or datatype bug remains, and none are
  generator regressions.
- Store integration tests (`tests/Trinity.Tests.*`) **self-provision** their server in Docker via
  Testcontainers on a random host port (ADR-0036): run `dotnet test tests/Trinity.Tests.{Virtuoso,GraphDB,Fuseki,Oxigraph}`
  with a Docker daemon running. **They run in CI** as the `stores` matrix job (ADR-0044); the ADR-0036
  exclusion no longer applies, because GitHub-hosted runners ship Docker and this repo is public, so
  standard runners are free. The fast `build` job still runs only the in-memory suites, so a Docker
  hiccup cannot redden it. Current: **all green** — Oxigraph 851/852, Fuseki 846/847 on
  6.4.0 and 828/829 on 5.1.0, GraphDB 838/839, Virtuoso 859/860 (0 failed each; the 1 skipped is the shared blank-node-removal
  quarantine; the `Assert.Inconclusive` overrides are not counted). CI runs them, and the `build` job,
  with `TZ=Europe/Berlin`: on a UTC runner Virtuoso's `xsd:date` shift read correctly (ADR-0053).

  The eight inferencing failures that stood here until ADR-0044 were **provisioning gaps, not store
  limitations**: Virtuoso's rule set was declared only in the `ontologies.config` that ADR-0011 retired,
  and GraphDB's reasoner had no `nco` class hierarchy to reason over because the shared `TestOntologies`
  never seeded it. Fuseki's four remain inconclusive — it has no per-query inference switch (ADR-0022).

  Fuseki's long-standing "4/86, blocked on an upstream `FusekiConnector` bug" was a **misdiagnosis**
  (ADR-0043): the test container never created a dataset (`FUSEKI_DATASET_1` belongs to a different image
  and is ignored), so every path under `/ds/*` 404d. It now runs the same shared fixtures as GraphDB and
  needs **Fuseki 5.1 or 6** (Jena 4.x answers HTTP 500 to any query naming a `urn:uuid:` IRI, which is what
  `CreateResource()` mints by default).
  Virtuoso's `Int16Test`/`Uint16Test`/`UintTest` are now `Assert.Inconclusive` in `VirtuosoResourceTest`,
  alongside the pre-existing `Int64Test`/`Uint64Test` overrides for the same phenomenon: Virtuoso turns every
  integer datatype into `xsd:integer` in the `INSERT` template a commit uses (`INSERT DATA` keeps them,
  ADR-0056), and the `Test<TValue>` helper reads
  the *unmapped* bag and casts with `(TValue)`. Not a mapping defect — a mapped property declares a target
  type so Trinity converts into it (ADR-0040), whereas the unmapped bag declares nothing. If `ListValues`
  is ever given a CLR-type-fidelity guarantee, they must come back.
- **CI:** `.github/workflows/ci.yml` (ubuntu, .NET 10) — a fast `build` job (restore → build → test →
  coverage → pack), a `duplication` job, a `vulnerabilities` job, a `stores` matrix job running the
  Dockerized store suites (ADR-0044; Fuseki twice, on 6 and on 5), and a `coverage` job merging both kinds of report. It runs on **pull requests** and on pushes to
  `develop`/`master` only — also triggering on `feature/**` pushes ran everything twice per PR push —
  and a newer commit on a PR cancels the superseded run. The `build` job also runs the benchmarks with
  `--smoke` (every case once, smallest sizes, in memory) so a workload that throws cannot rot unnoticed;
  no timing gates anything (ADR-0050). The `build` job packs on every branch and checks the packages.
- **Publishing** (ADR-0062): pushing a tag `v<version>` runs `.github/workflows/publish.yml`, which waits for CI on
  that commit, builds with the label, checks the packages and pushes to nuget.org after an approval. **The file name
  and the environment name `nuget` are part of the policy on nuget.org; never rename them.** Never set
  `GeneratePackageOnBuild`: `dotnet pack` does not build such a project, so rc.6 shipped assemblies of an earlier
  commit. `.github/scripts/release.py packages` reads the version stamp and Source Link commit from every assembly.
- **Coverage** is collected by the collector bundled with `Microsoft.NET.Test.Sdk` (no package or tool
  to add), merged by `.github/scripts/coverage.py`, printed to the job summary as a per-assembly table,
  and **gated at a 78% floor**. Two things about that number are easy to get wrong. The three
  **in-memory** suites the `build` job runs overlap — core is exercised by all of them — so reports are
  merged by taking the highest hit count per `(file, line)`; summing totals would count shared lines
  repeatedly. And **test assemblies are excluded**: they are ~96% covered by construction, and counting
  them reported 88.9% where the product was at 80.9%. The floor sits deliberately *below* the current
  figure rather than at it — a ratchet pinned to the exact value turns any honest refactor that deletes
  well-covered code red. The floor lives in the script (as the ceiling and the jscpd pin live in
  `duplication.py`), so CI and the local check below cannot disagree about it.
  Only **product source files of this repo** count, decided by path, not assembly: the store suites
  also instrument **Testcontainers** (its package ships symbols — 2930 lines, a merged 69.8%), and
  rewriting its `/_/src/…` build paths to repo-relative makes them *look* like product files, so a
  file must also be one git knows (tracked or untracked-not-ignored).
  The **store suites' coverage** (`--stores`; merged in CI by the `coverage` job) is **reported, not
  gated**, one row per adapter and no merged grand total — adapters entering the denominator would pull
  it below the gated figure for no reason. A floor there now would mostly measure
  `Trinity.Virtuoso/VirtuosoManager.cs`, a vendored connector whose unused API is ~400 of Virtuoso's
  ~550 uncovered lines; trim it before adding one. An adapter counts only from **its own** suite, and a
  **failed** suite's report is dropped — partial data makes covered code look uncovered.
- **Duplication** is measured by jscpd (pinned `4.3.0`, run via `npx` — no install) over **product code
  only**, comments ignored; scope lives in `.jscpd.json` (its `maxLines` is load-bearing: jscpd skips files
  over 1000 lines by default, silently, which hid the six largest). `.github/scripts/duplication.py` counts the
  lines in a clone on **either side** — 9.6% when added, where jscpd's own headline says 5.4% because it
  counts roughly one side — and **gates at a 10.5% ceiling**, above the current figure for the coverage
  floor's reason inverted (deleting unduplicated code raises the share). Both sides count because that is
  this codebase's recurring defect: a fix landing in one copy. The store adapters are the bulk of it —
  Fuseki is 67% cloned, mostly with Oxigraph, and the `AbsoluteUri` quarantine is exactly a fix present
  in Oxigraph's copy only.
- **Changed-line reports** (`--diff <rev>` on both scripts; CI passes `HEAD^1` on pull requests and
  annotates the diff): which changed product lines no test covers, which edits landed on **one side of
  a clone only**, and which new code repeats existing code. Reported, **never gated**. Two things are
  load-bearing. One-sided edits are judged against clones **scanned at the base revision**: editing one
  copy is exactly what stops the copies matching, so a scan of the result no longer contains the clone —
  the first version scanned the result and missed every real edit, finding only comment-only ones. And
  a changed file nothing measured is listed **with the reason** (its store suite did not run, failed,
  or nothing loads the file) rather than counted uncovered or dropped. On PRs the `coverage` job makes
  this report, so annotations wait for the slowest store leg; it runs even when a leg failed.
- **Vulnerable packages** (ADR-0054): `.github/scripts/vulnerabilities.py` runs `dotnet list package
  --vulnerable --include-transitive` over the **whole solution** and **fails on High or Critical**;
  Moderate and Low are reported only. The test projects are in scope on purpose: rc.5's adapters handed
  every net5+ consumer System.Drawing.Common 5.0.0 (critical) through System.Security.Permissions 5.0.0's
  net5.0 dependency group, which their own netstandard2.0 restore never resolves — only the net8.0 store
  test projects, which consume the adapters as a user does, showed it. So **every adapter needs a net8+
  project referencing it**, or the gate cannot see its consumer graph. A report that cannot be produced
  (`dotnet list` exits 0 whatever it finds, and prints plain text when offline) fails in CI and is *not
  run* locally — never read as clean. An advisory with no upstream fix goes in the script's `ACCEPTED`
  map with a reason, rather than the gate being switched off. Its own CI job, so an advisory published
  overnight reddens only that check. Virtuoso keeps System.Security.Permissions (10.0.x) because the
  vendored `OpenLink.Data.Virtuoso.dll` binds that assembly; no adapter needs System.Data.Common.
- **Local check:** `.github/scripts/check.sh [<rev>]` (default `HEAD`, i.e. everything uncommitted,
  untracked files included) runs the `build`, `duplication` and `vulnerabilities` jobs' gates plus both changed-line
  reports, and the **store suites the change affects** (`.github/scripts/stores.py`, the one store
  list): an adapter or its test project runs that suite; core, the generator, `Trinity.Tests/` (the
  shared fixtures) or a root build file runs **all of them** — about 82% of commits. They start in the
  background after the build, 300 s limit each. Without Docker or a pinned image a suite is reported
  *not run*, never failed; once it runs, its failures fail the check. Its in-memory suite list must stay
  in step with CI's Test step.
  **Claude Code runs it before every commit** (`.claude/settings.json` → `.claude/hooks/pre-commit.sh`):
  a failing gate blocks the commit and hands Claude the report; a passing one hands it the report as
  context; Markdown-only changes skip it. What it holds to (ADR-0049):
  - **"Is this a commit" is decided once, by parsing** (`.github/scripts/commit_command.py`, with unit
    tests): tokens, not a text search; heredoc bodies dropped; `$(…)`, backticks and `bash -c`
    followed; `git` by basename with its global options skipped. It counts `git commit` and the
    `--continue` forms of merge/cherry-pick/revert/rebase/am — the plain forms produce their tree only
    when they run, after the hook. The hook runs for **every** Bash command with no `if` filter: that
    filter's prefix matching never matched `git -C <dir> commit`, which bypassed the hook entirely.
    Backticks inside **double** quotes are executed by bash, so `--body "… \`git commit\`"` really
    commits and counts as one; single quotes do not.
  - **It checks the tree being committed** — the hook input's `cwd`, moved by `cd` and `git -C`/
    `--work-tree` — with that tree's own `check.sh`, not `$CLAUDE_PROJECT_DIR`. Another repository is
    let through with a "not checked" note.
  - **A commit is never let through silently.** Missing `python3` or GNU `timeout` (the hook's own
    prerequisites), or a command it cannot parse, **blocks** with a message naming the cause; a
    command that is not a commit is never blocked. Missing *optional* tools (Docker, `npx`) are
    reported by `check.sh` as *not run* and CI still enforces them.
  - **A hook that outlives its timeout is killed and the command proceeds, silently**, so the check is
    bounded at 840 s under the 900 s hook limit and blocks when exceeded. `check.sh` takes a lock
    (`.check-lock/`) and stops store suites a killed run left behind before reusing their directories.
  - **It sees the tree *before* the command runs.** Edits made by the same command that commits
    (`sed -i … && git commit`) are not checked — edit, then commit, in separate commands.
  To bypass it deliberately, disable the hook via `/hooks` — there is intentionally no in-command
  escape hatch Claude could use.
- Central Package Management: versions live in `Directory.Packages.props`; shared metadata +
  the single `Version` (2.0.0) in `Directory.Build.props`. Projects use versionless `PackageReference`.

## Mapping (how 2.0 works)

Author a `partial` class deriving from `Resource`, decorate it with `[RdfClass(uri)]` and give
each mapped property `[RdfProperty(uri)]` **and** the `partial` keyword (no body):

```csharp
public partial class Person : Resource
{
    public Person(Uri uri) : base(uri) { }
    [RdfProperty("http://xmlns.com/foaf/0.1/name")]
    public partial string Name { get; set; }
}
```

`Trinity.Generator` supplies the implementing half at compile time: a `protected
PropertyMapping<T>` field, the getter/setter calling `GetValue`/`SetValue`, and a `GetTypes()`
override from `[RdfClass]`.

**Authoring mistakes are diagnostics, not silence.** Each of these compiles fine and produces no
mapping at all, so they used to surface only as a query returning nothing at runtime — all are
warnings, declared in `Trinity.Generator/AnalyzerReleases.Unshipped.md`. The class-level checks are
**independent** — a class that is neither `partial` nor has a `(Uri)` constructor reports both, because
someone migrating a large model wants the whole list from one build:

| Id | Fires when |
|---|---|
| `TRIN001` | `[RdfProperty]` on a property that is not `partial` |
| `TRIN002` | a mapped class is not `partial` — fires for `[RdfClass]` **and** for a class that merely has `[RdfProperty]` members, once per class, independently of the property-level `TRIN001` |
| `TRIN003` | the mapped type is nested rather than top-level |
| `TRIN004` | a mapped class does not derive from `Resource` |
| `TRIN005` | a mapped class has no accessible `(Uri)` constructor, so `Activator.CreateInstance(type, uri)` cannot materialize it when reading |
| `TRIN006` | a URI belongs to a **generated** vocabulary but is not one of its terms — a typo. Only vocabularies marked `[GeneratedCode("trinity-vocab", …)]` are trusted, since only those list every term; an unknown namespace is never reported |
| `TRIN009` | a localized-text container property declares a setter. The container is a mutable view owned by the mapping; assigning one either nulls it or aliases another resource's instance |
| `TRIN010` | a mapped property is typed with an `ILocalizedText` that is not `LocalizedString` or `LocalizedStringCollection`. The interface is their shared surface, **not an extension point** — the engine dispatches on the two concrete types — so anything else is refused at registration. The check asks the type *and* its interfaces, because `AllInterfaces` alone never includes the type itself, which made `ILocalizedText` (the one shape that cannot work at all, since `Activator` cannot instantiate an interface) the one shape no diagnostic saw |
| `TRIN008` | `[RdfProperty]` passes the obsolete `languageInvariant` flag. It no longer has any effect — the declared type decides (ADR-0048) — and a flag that silently does nothing is indistinguishable from one that works, so it is reported rather than ignored |
| `TRIN007` | a mapped property is typed `System.Uri` (or is a collection of them) instead of `UriRef` — `Uri` equality ignores the fragment. **The one diagnostic that does not mean "nothing was generated"**: the mapping is emitted, the declared type is wrong. Matched on exact type identity, so `UriRef` — which derives from `Uri` — is not flagged. `PropertyMapping<T>` **throws** for `System.Uri` at runtime (Release too), which is what catches hand-written mappings the generator never sees |

The generator handles scalars, collections (seeded with a default instance), localized-text
containers (seeded likewise, by `PropertyMapping<T>`), resource references, multiple `[RdfClass]`, and inheritance (including `GetTypes`-only
subclasses). The implementing half copies the declaring declaration's **modifiers and accessors verbatim** — it
declares exactly the accessors the declaration did, each with its own modifiers, or it is CS9253 — so
accessibility and `new`/`virtual`/`override`/`sealed` match — C# requires both halves to agree, and
hiding a `Resource` member (`Model`, say — a car has one) needs `new` on both or it is an unfixable CS8800. Only `partial` members are processed. The runtime engine (`Resource`,
`PropertyMapping<T>`, reflective `InitializePropertyMappings`) is unchanged from 1.x.

## Vocabularies (ADR-0014)

Vocabulary classes are generated by an author-time tool, not at build time, and the output is
committed:

```bash
dotnet tool install -g Semiodesk.Trinity.Vocabulary.Tool
trinity-vocab vocabularies.json            # write the generated file(s)
trinity-vocab vocabularies.json --check    # exit 3 if committed output is stale (for CI)
```

The manifest lists local RDF files with their prefix and namespace URI; `WebSource` and
`MetadataSource` from the 1.x `ontologies.config` are gone, so resolve remote vocabularies to local
files yourself. Emitted names are public API and reproduce 1.x exactly — notably keywords are
prefixed with `_` (`rdf:object` → `_object`), and terms that are neither class nor property are
emitted as `Resource` (`rdf:nil`, the datatypes).

The generator is **optional and stays that way**: `Trinity.Tests` has **28 hand-written** vocabulary
classes and **2 generated** ones (`dces`, `owl` — see `Trinity.Tests/Ontologies/vocabularies.json`).
Each vocabulary is emitted to its own `<prefix>.g.cs`, so regenerating one never rewrites another and
`--check` names the file that drifted. Both of a vocabulary's classes go in that one file: a file per
*class* would give `dces.g.cs` and `DCES.g.cs`, which collide on Windows. The two classes are both
required — attribute arguments must be constants, so `[RdfProperty(FOAF.age)]` needs the `const string`
companion, while the typed class is what `OntologyDiscovery` and runtime code use.
`OntologyDiscovery` cannot tell them apart, and `OntologyTest.DiscoversHandWrittenAndGeneratedVocabulariesAlike`
asserts both routes stay first-class. The hand-written `dc` and generated `dces` deliberately cover the
same namespace with the same terms, which is the plainest demonstration that they are equivalent. CI runs
`trinity-vocab --check` so the two committed generated files cannot drift.

`OntologyDiscovery` finds vocabularies **by reflection, not by an interface**: the class must derive
*directly* from `Ontology`, have a parameterless constructor, and expose static fields named exactly
`Prefix` and `Namespace` (`Trinity/OntologyDiscovery.cs:93,124-133`). Nothing enforces this at compile
time, so the round-trip test in `tests/Trinity.Vocabulary.Tests` — which compiles generated source and
asserts discovery registers it — is the guard.

## Injection prevention (ADR-0052)

Trinity builds SPARQL — and, on Virtuoso, SQL — as **text**, so every value placed in that text goes
through **one serializer for its kind**, and nothing is interpolated by hand. A value or identifier that
cannot be written is **refused, naming itself, never rewritten** (rewriting changes what the caller asked
for; a loud refusal at the call beats a silent wrong answer) — and **never re-wrapped** on the way out:
`SerializeValue` used to report a refused IRI as a type with no serializer, so `Commit()` threw an
`ArgumentException` where the direct paths throw `NotSupportedException`.

- **Literals: only `SparqlSerializer.SerializeString` / `SerializeValue`.** Always the short
  double-quoted form, escaping `\ " LF CR TAB`. Never `\uXXXX` — SPARQL 1.1 §19.2 decodes it *before*
  parsing, so `\u0022` would arrive as a bare quote — and never `\'`, which dotNetRDF refuses inside
  `"…"`. No hand-written `'{0}'`, `"\"" + x + "\""` or `'''…'''`. The LINQ writer and
  `LangString.ToNTriples` call it; a typed literal is `SerializeTypedLiteral` (lexical form through
  `SerializeString`, datatype through `SerializeIriRef`). The old `'''…'''` long form escaped no quotes,
  so a value holding a newline and `'''` ended its literal and the rest was read as part of the update.
- **Language tags are syntax, validated not escaped** — the grammar has no quoted tag — by
  `LangString.NormalizeLanguage`. Never append a tag as given.
- **IRIs: `SerializeIriRef` wherever the grammar needs an `IRIREF`** (`GRAPH`, `WITH`, `FROM`, `INTO`,
  datatypes, dataset clauses, LINQ terms); `SerializeUri` only where a bare blank label is legal (it now
  holds a `_:` label to `BLANK_NODE_LABEL` **by code point** — a label has no delimiter, so it is the one
  identifier that could otherwise carry text through; `char.IsLetter` approximated it and refused
  combining marks, other scripts' digits and every non-BMP character, so a Devanagari label loaded from
  Turtle made `Commit()` throw). `SerializeIriRef` and `RequireWritableBlankNodeLabel` are **public**
  because the adapters are separate assemblies — Virtuoso's formatter calls the check itself rather than
  calling `SerializeUri` for its side effect. **Call the shared function, never re-implement it**: the
  LINQ writer's `WriteIri` checked and then bracketed `OriginalString` itself, a copy that would drift. Never interpolate `OriginalString`, `AbsoluteUri` or `ToString()`.
  **`OriginalString` is the only correct source**: `Uri.ToString()` returns the *display* form and
  unescapes percent-encoding (`%20`, `%3E` become characters `IRIREF` forbids), and `AbsoluteUri` is
  *not* a safe alternative — it normalizes host casing, default ports, dot-segments and percent-encoding
  case, while `Resource.Equals`/`GetHashCode` compare the **ordinal** `OriginalString` and the LINQ
  provider joins result sets on it, so normalizing breaks mapped-collection dedup, drops LINQ rows, and
  hands Virtuoso the lower-cased host `XsdTypeMapper` warns about. This is serialization, **not** the
  .NET 10 `Uri` equality problem (0025), and identical on .NET 8/9/10.
- **SQL is parameterized, always** (`RDF_MAKE_IID_OF_QNAME(@graph)`, like the TTLP calls). An apostrophe
  is legal in an IRI, so the IRI guard does not make SQL safe: a graph named `http://a/x')OR('1'='1`,
  quoted into SQL, deleted every quad in the store.
- **The preprocessor re-writes every query and update**, tokenizing and writing each literal and IRI
  token back. So the literal serializer must be a **fixed point** (serializing a decoded literal
  reproduces it), and IRI and datatype tokens are **re-checked** before they are written back, because
  dotNetRDF decodes their `\u` escapes — `<a\u003Eb>` arrives as a raw `>`. The fixed point is also the
  evidence that the tokenizer hands back *decoded* values, which the whole second pass relies on.
- **Bound parameters are typed.** A `LIMIT`/`OFFSET` parameter takes a non-negative integer (a numeric
  *string* is refused); a `FROM` or `FROM NAMED` parameter takes a graph identifier (`Uri`, model or
  resource) and is recorded under **its own** clause. The tokenizer splits `FROM NAMED` into two tokens,
  so a check for `FROMNAMED` alone never fires — a `FROM NAMED @g` was bound as a plain value and recorded
  nowhere, until review.
- **Data enters a query through `Bind` or the mapping, never string concatenation** — tests and
  benchmarks included (#69). Caller-written SPARQL is the caller's code; *data* inside it must be bound.

**The guards, and why they are shaped this way:**
- `SparqlLiteralOracle` decides from the grammar alone whether text is exactly one literal and decodes
  it — **not dotNetRDF**, which is the tokenizer under test and the in-memory engine, so asking it only
  shows the two agree. `HostileLiterals` is the corpus (plus a seeded fuzz over token-level pieces such as
  `'''`, `\u0022`, `\\"`), with payloads naming a sentinel and a victim graph the store test clears.
- `ThePreprocessorReproducesTheLiteral` pins the fixed point across the templates a literal lands in.
- Two **reflection sweeps** find their own call sites, so a new one is covered without anyone remembering
  it: `EveryPublicSerializerOfAValueWritesOneLiteral` (every public `SparqlSerializer` method turning a
  value into text; one added later fails until given a check) and
  `EveryQuerySubjectAccessorRefusesAnUnwritableModelGraph` (every `IModel` accessor taking a `Uri`). A
  hand-maintained list cannot notice the site it omits — which is how three copies of the escaping came
  to exist with only the broken one reaching a store.
- The store round-trips in the shared fixtures (`ResourceMappingTest`, `ResourceWriteSemanticsTest`,
  `SparqlUpdateTest`, `SparqlQueryTest`, `LayeredModelStagingTest`) run on **all five** backends and are
  what break the circularity: Jena, rdf4j, Oxigraph and Virtuoso each parse the text themselves, and the
  value returns through JSON, XML or ADO, not the SPARQL tokenizer. **Run the store suites** — in-memory
  alone is circular. `Trinity.Tests/ObjectModel/EncodedUriContact.cs` (`%20` in its class and property
  IRIs) exists purely to keep query builders honest.

## Mental model (grounding decisions — ADR-0016…0035)

Invariants that surprise newcomers:
- **Resource-centric, not triple-centric** (0016): you load/mutate/persist whole `Resource`
  objects. There is no API to add or remove a single triple.
- **Resources are open** (0017): a mapped resource can still be annotated with arbitrary
  predicates at runtime; `ListValues` returns mapped *and* unmapped properties.
- **Attributes are only sugar** (0018): the real mapping is the `PropertyMapping<T>` field +
  `GetValue`/`SetValue` + `GetTypes()`, now emitted by the source generator (ADR-0013). A
  `[RdfProperty]` on a non-`partial` member is not generated (and no longer woven) — it does nothing.
- **Models are named graphs; a `ModelGroup` is itself an `IModel`** spanning several (0019). **A group's reads
  ask for `SELECT DISTINCT`**: Oxigraph, GraphDB and Virtuoso return a triple once for every `FROM` graph that
  holds it, and a mapped list adds every row, so a resource in two models read each value twice, or four times by
  type. `SparqlSerializer.SelectStatements` decides; a single model keeps the plain form, so its cost is unchanged.
- **A `ModelGroup` can only union; subtraction is a separate abstraction** (0041): `ILayeredModel`
  (`store.CreateLayeredModel(baseline, additions, removals)`) reads `(baseline − removals) ∪ additions`
  with git-working-tree semantics — additions win on overlap, the baseline stays untouched. It is read-only,
  and it is deliberately **not** an `IModelGroup`. The mapped reads and LINQ honour the overlay natively; caller-supplied
  SPARQL is rewritten by `OverlayQueryRewriter` (whitelist over the dotNetRDF parse tree — property paths, `GRAPH`
  blocks, `SERVICE`, `CONSTRUCT`/`DESCRIBE`, `FILTER EXISTS` and a caller `FROM` are **refused**), and
  `inferenceEnabled: true` throws. Nothing silently returns unsubtracted triples. **dotNetRDF cannot serialize a
  negated comparison faithfully** (`!(?r < 3)` → `!?r < 3`, which still parses), so `SparqlExpressionWriter` writes
  `FILTER`/`BIND` expressions instead; `HAVING`, projections, `GROUP BY` and `ORDER BY` come from dotNetRDF and are
  only checked, so a negation there is refused. Every rewrite is re-parsed and compared structurally against the
  original. The overlay's two branches are **disjoint by construction** — `UNION` is a bag union, so overlapping
  branches would duplicate a re-added triple. Blank nodes (incl. `[ … ]`) are refused: the overlay repeats each
  pattern across three BGPs and SPARQL forbids a label spanning them.
  Caller queries are parsed on **every** execution — see ADR-0041 for the placeholder-IRI caching optimisation
  if that ever shows up in a profile. The SPARQL is
  built only by `LayeredModelSparql`, whose emission rules (MINUS vs FILTER NOT EXISTS, a `VALUES` block
  repeated at the start of each overlay branch and inside its `MINUS`, selective patterns before the wildcard)
  are correctness/perf requirements — see the ADR before touching them. A block written once, ahead of the
  overlay, made Oxigraph and Fuseki read the whole baseline for every resource read through a view (#65, #105):
  Oxigraph never passes a join's bindings into a side holding a `MINUS`. **The triples of a page** (a sub-select
  with a limit) are therefore guarded with `FILTER NOT EXISTS` on a store that asks for it, up to
  `StoreBase.MaxPageForRemovalLookup` resources: 1,000 on Oxigraph, 0 (always `MINUS`) elsewhere, because Fuseki
  gets almost three times slower. The sub-select itself always keeps `MINUS` (`PageRemovalLookupTest`).
  **All three graphs must be in the same store** — the overlay is one query over one dataset, so a cross-store view
  is refused at construction (it used to fail silently in both directions); create views only via
  `store.CreateLayeredModel`, never by constructing `LayeredModel` directly.
- **A layered view is a working copy you stage into** (0042): `Commit()` on a resource read through one
  **stages** into the additions/removals graphs rather than writing — it was a silent no-op before — and
  `Accept()`/`Discard()` apply or abandon. Accept applies removals before additions (additions win, as on
  read) and **refuses** when a triple staged for removal is no longer in the baseline, because a stale
  changeset never fails on its own: it merges, leaving two values for a single-valued property that a
  mapped read then hides. `Accept(force: true)` overrides. Deleted values route conditionally — un-stage
  from additions, add to removals only if the baseline holds it — which is what keeps the ancestor
  reconstructible. Never write `WHERE { FILTER … }` with no pattern: **Virtuoso ignores a filter-only
  WHERE** and applies the operation unconditionally.
- **A layered view can be materialized** (0042): pass a fourth graph to `store.CreateLayeredModel(...)` and the
  effective triples are kept there, so queries run natively — which lifts every refusal that existed *for want of a
  faithful rewrite*, including unbounded property paths and inferencing. **Graph selection is not one of those and
  stays refused in both modes**: the view's `FROM` is *appended to* a caller's rather than replacing it, so a caller
  `FROM`/`GRAPH` reads the union of the two and serves triples staged for removal — including one nested in a
  `FILTER EXISTS`, which dotNetRDF keeps in the filter's *expression* tree where a child-pattern walk never
  reaches it. The check is **"no graph but this one"**: assigning `ISparqlQuery.Model` injects `FROM <effective>`,
  so refusing every dataset clause breaks all of LINQ and makes re-execution non-idempotent. A materialized view
  therefore still parses each caller query — which also means the **strict** parser must accept it, so Trinity's
  wider extended syntax is refused there, and a pattern-less query (`DESCRIBE <iri>`) has a null root pattern. Queries that reason over the *layers* (the divergence
  precondition) must keep the three-graph dataset — the materialized clause is a bare `FROM`, so its named-graph set
  is empty and a `GRAPH <removals>` block against it silently matches nothing. Staging keeps it in step at **O(changes)** (0.7 ms vs a 31.5 s rebuild at
  1M) — but only via **bound patterns**: `?s ?p ?o` plus `FILTER (?s = <r> || ?o = <r>)` cannot use an index, so
  that shape is O(baseline) wherever the filter sits (measured 3.9 s / 3.7 s / 3 ms; `DeleteResource` 12.5 s → 3 ms); `Discard()` and a *forced* `Accept()` rebuild, a clean `Accept()` needs none. **Virtuoso silently writes zero**
  when one `INSERT … WHERE` exceeds its transaction log limit (fine at 500k, zero at 1M), so `Refresh()` counts and
  compares and **throws** rather than serving an empty view. Out-of-band writes to a layer leave it stale
  undetectably — call `Refresh()`.
- **Discovery is global static state** (0020): consumers must `MappingDiscovery.RegisterAssembly`
  / `OntologyDiscovery.AddAssembly` at startup or mapping and SPARQL prefixes silently miss.
  `AddMappingClasses` attempts **every** class and reports the failures together as an
  `AggregateException`; it must never abort the batch, because an unregistered mapping raises no error
  at all — resources just come back as base `Resource` — and which classes survived would depend on
  `Assembly.GetTypes()` ordering. `RegisterAssembly` marks the assembly registered only *after* the
  batch succeeds, so a retry after fixing the offender is not an early-return no-op.
- **No configuration subsystem** (0011, 2.0): the `ontologies.config`/`app.config` loading,
  `InitializeFromConfiguration`, and `CreateStoreFromConfiguration` are gone. Seed schema/background
  graphs with `store.Read` / the thin `store.LoadGraphs(...)` helper, register vocab via
  `OntologyDiscovery`, and create stores from a connection string the caller supplies.
- **Stores own their capabilities** (0022): inferencing is a per-query `inferenceEnabled` flag
  a store may honor or ignore; there is no capability model. Custom stores implement `IStore`
  (its docstrings are stale — trust the code).
- **Lazy loading of linked resources is always on** (0023, via `ResourceCache`) — not disablable.
  **A property has two halves: the values it holds and the links still waiting in the cache**, and both count.
  `ListValues` returns both, because it is what the commit delta compares and what a document is written from.
  It used to return the waiting ones only while the property held nothing, so `AddProperty` on an unread
  collection made `Commit()` **delete every other link from the store**. `SetValue`, `AddProperty` on a single
  value and `RemoveProperty` drop the waiting links they replace; without that the old value comes back (#30).
  `InterruptedLoadTest` and `ResourceWriteSemanticsTest` are the guards. Still wrong: `HasProperty(p, link)` is
  `false` for a waiting link.
- **Bulk subject constraints are `VALUES`, never an equality chain** (0046): the lazy load under every
  mapped-property dereference binds its subjects with `VALUES ?s { … }`, emitted *before* the pattern,
  in batches of 1000, via the shared `SparqlSerializer.GenerateSubjectBinding(s)`. The chain it
  replaced (`FILTER(?s = <a>||…)`) is a **correctness** problem, not just a slow one: Virtuoso parses it
  as nested binary pairs and refuses past a compile-time depth with `SP031` — measured at 1024 subjects
  on 7.2.12/7.2.14, reported at 157 by a consumer, and **not** movable via `ThreadStackSize`. Because it
  sits under reads *and* writes (`Add`/`Remove` read before mutating), a capped collection is unusable
  in both directions. Three things are load-bearing and easy to break: the projection stays `?s ?p ?o`
  **in that order**, the triple pattern keeps its **trailing `.`** (both required for
  `ProvidesStatements()`, or materialization refuses the query outright), and **blank ids are skipped**
  rather than serialized — no SPARQL query can address a blank node by label. An empty or null subject
  set returns empty; it must never degrade to a whole-model scan. **All three `IModel` implementations
  share one loop** (`BulkResourceReader`) — the fix originally landed in two of them and `LayeredModel`
  kept issuing one unbounded block, which is why the reader exists rather than three copies. Neither a
  300-member nor a 2000-subject store test guards the shape: with batching at 1000, 2000 subjects are
  two queries of 1000, both under the 1024-term chain limit. `BulkResourceQueryShapeTest` captures the
  SPARQL each model actually emits and is the guard — verified by reverting the shape while keeping
  the batching.
  A **single-subject** `GetResource` on a model or a group sends the same query for one subject (#66): the
  `FILTER (?s = <u>)` it used made Oxigraph read every triple of the graph. `PointReadQueryShapeTest` is that guard.
- **Blank nodes and query subjects** (0046). *How* an IRI is written — `OriginalString`, verbatim or
  refused, `SerializeUri` vs `SerializeIriRef` — is in [Injection prevention](#injection-prevention-adr-0052);
  `SerializesVerbatimAndNeverNormalizes` is that rule's guard. This bullet is about which identifiers
  may be *used* where. Blank nodes split two ways and conflating them is a real defect. `IsBlankId()` asks *is this a blank
  node*; `IsBlankNodeLabel()` asks *is it spelled `_:`*. Virtuoso's blank ids are `nodeID://`
  **absolute IRIs**, so they must be **bracketed** — deciding serialization on the flag emits them
  bare and breaks writing them. **Serialization decides on the spelling.** But *using* one as a query
  subject is refused on **every** store, uniformly and by decision: Virtuoso's look addressable and
  `ContainsResource` does find them (the identifier goes straight into a pattern), yet `GetResource`
  binds the subject and a bound IRI term never matches a blank-node subject — a half-working
  capability on one backend is worse than none. Guards therefore call `CanBeQuerySubject()`, which is
  named for the decision so a guard asking the other question *looks* wrong; `IsBlankId` stays where
  the question really is "is this a blank node" (`CreateResource`'s existence check, the stores'
  mint-an-identifier branch). The flag lives on the `UriRef`, so **code that builds a resource from a result cell
  has to pass it on**: Virtuoso's `FindResourceTypes` dropped it, and its twin in `dotNetRDFQueryResult` ignored
  a blank node's type, so `GetResources<T>()` left such nodes out depending on row order. The guard itself is
  **one shared `QuerySubject.Require`**, because the
  contract was documented as uniform while `ModelGroup` had none — and its `ContainsResource` puts the
  identifier in a bare pattern position, where a `_:` label matches *everything* and answered `true`
  for any non-empty group. The test that enforces this **discovers** its call sites by reflecting over
  `IModel` (every method taking a `Uri` first, minus a reasoned exclusion list), because the previous
  hand-written list of nine was green while a tenth accessor went unguarded — a hand-maintained list
  cannot detect its own omission.
  The invariant underneath is **bind versus interpolate, not read versus write**: a bound term fails
  closed (matches nothing), an interpolated label fails open (an existential variable matching
  *everything*). So `Model.DeleteResource` is deliberately unguarded — it binds, the store refuses the
  blank `DELETE` template loudly (ADR-0039) and nothing changes — while `LayeredModel.DeleteResource`
  interpolates and must guard: that shape stages the whole baseline for removal, silently, on both
  backends. **Virtuoso's `DeleteResource` is the exception:** it interpolates, so in its `WHERE` a `_:`
  label is a match-everything variable. It fails safe only because the label is also in the `DELETE`
  template, where Virtuoso refuses it (SP031) and #50 swallows the refusal. Never rewrite it into a
  `DELETE WHERE` or any shape where the label appears only as a pattern.
- **SPARQL reuses registered ontology prefixes** (0024): `foaf:name` needs no `PREFIX` line. So **a query rebuilt
  from a caller's** (`Count()`, Virtuoso's pages) **starts with its `GetPrologue()`**: parsed again, it declares only
  registered prefixes, and a caller's `dc:` in another namespace was read in the registered one, silently.
- **URI identity is fragment-aware** (0025): use `UriRef`, not raw `Uri` — .NET's `Uri.Equals`
  ignores the fragment, which is wrong for RDF. Blank nodes/URNs have their own identity.
  This is a **rule, not a preference**, and overriding `Equals` was never enough to enforce it.
  **.NET 10 added `IEquatable<Uri>` to `System.Uri`**, and `EqualityComparer<T>.Default` prefers it —
  so every `HashSet<Uri>`/`Dictionary<Uri,…>`/`Contains`/`Distinct` bypassed `UriRef.Equals` and went
  fragment-blind, without a recompile, because the core is netstandard2.0. `UriRef` now implements
  `IEquatable<Uri>` and declares `==`/`!=` (operators bind **statically**, so `Equals` alone never
  covered them). **One hazard cannot be fixed**: `Uri a = someUriRef; a == b` still binds to
  `Uri.operator ==`. Hence `TRIN007` plus the `PropertyMapping<T>` throw. Internal identity collections
  are typed `UriRef` (`ResourceCache`, the LINQ translator's type constraints, `RdfClass/RdfPropertyAttribute.MappedUri`);
  everything keyed on `Uri.OriginalString` was left alone — it is fragment-safe already.
  **Run the suite on .NET 8, 9 and 10** — passing on one runtime is exactly what let this hide for a release.
  `DOTNET_ROLL_FORWARD=LatestMajor` gives the newest runtime installed. `Major` does **not** give .NET 9 where .NET 8
  is installed: it rolls forward only when the requested major version is missing. For .NET 9, set the framework
  version in `Build/Debug/test/Semiodesk.Trinity.Tests.runtimeconfig.json` to `9.0.0`, run with `--no-build`, and
  rebuild; `--diag` shows which `Microsoft.NETCore.App` the test host loaded.
- **`Commit()` writes a per-value delta, not the whole resource** (0039): it diffs against a snapshot
  taken whenever `IsSynchronized` became true, so concurrent writers touching different values no longer
  erase each other. **It names the term the store holds, not the one Trinity would write** (0056): an `int?`
  read from `"7"^^xsd:integer` is deleted as that, or both values stay. `Resource.StoredTerms` records a
  term only where the two differ. Values are compared as `HeldValue`, **not by their fragment alone**: a
  `TypedLiteral` is written as it is, so replacing that `int` with `"7"^^xsd:int` is a change. Never delete
  Trinity's own form "to be safe": Oxigraph and Virtuoso take it for the `xsd:integer` the same commit
  keeps. The readers feed it through `Resource.AddStoredValue`, so **a result reader passes the term, never
  the converted value** (and an IRI with `fromModel: true`), and any new write path takes its fragments from
  `SparqlSerializer` (`TrySerializeResourceDelta`, `SerializeWrittenTerms`), which apply the records. It
  still **does not cascade** (0029) — linked resources you changed must be committed
  individually. `HasUnsavedChanges()` is a per-resource dirty check (there is no aggregate one);
  `IsNew`/`IsSynchronized`/`IsReadOnly` remain the coarse flags and `Rollback()` re-fetches.
- **Deleting a resource removes triples where it's subject *and* object** (0030) — broad by design.
- **Transactions are ADO-style but unevenly supported** (0028): the non-transactional stores return a
  `NoOpTransaction` rather than `null` (0039) — never null, but never isolating either.
- **Query results are multi-modal** (0031): `GetResources`/`GetBindings`/`GetAnwser`(sic)/`Count` —
  pick the accessor matching the query form (with offset/limit paging, Virtuoso only: #103). A page's query
  (`SerializeOffsetLimit`) selects its subjects **first**, in the caller's `ORDER BY`, then reads their triples
  (#102); `PagingQueryShapeTest` pins both. The order is kept although it costs the store's sort, and Virtuoso
  refuses past 10,000 sorted rows (`SR353`): without it an ordered page held the wrong resources, silently. For
  deep ordered pages use `GetPage` (0059). `GetBindings(exactTerms: true)`,
  `GetStatements()` and `Write(stream, format)` return the stored terms unconverted (0056). On Virtuoso they
  fetch **text**, because the driver's cells do not tell `10:15:00Z` from `10:15:00`: a SELECT as JSON
  (`VirtuosoJson`), a CONSTRUCT as N-Triples (`VirtuosoNTriples`). Not RDF/JSON, which rounds a 17-digit
  double, and not dotNetRDF's N-Triples parser, which gives `"a"` the datatype `xsd:string`: two terms there.
- **Datatype & i18n mapping** (0026/0027/0048): `XsdTypeMapper` (culture-invariant via `XmlConvert`).
  A language-tagged literal is a **`LangString`** — one type, replacing the four shapes 0027 lived with.
  It **validates** the tag against the SPARQL/Turtle `LANGTAG` grammar `[a-zA-Z]+('-'[a-zA-Z0-9]+)*`
  and normalizes it with `ToLowerInvariant` at construction — one implementation, which
  `LocalizedValueStore.Normalize` and the LINQ translator both call rather than repeating, so a
  validated constructor cannot end up beside an unvalidated indexer, and a query cannot disagree with
  a read about which tag was asked for. **Not BCP-47 well-formedness**: an earlier version also capped
  subtags at eight characters, and because every literal read from a store is constructed here, one
  triple another writer tagged `@en-abcdefghij` — legal everywhere — made *every* read of that
  resource throw, untyped `GetResource` included. The grammar is the serialization boundary; length is
  no part of it, and policing a tag registry is not this type's job. This is
  why `AddProperty`/`HasProperty` cannot disagree about casing and why the 0039 delta is stable across a
  read/commit cycle. Validation is **load-bearing, not cosmetic**: a tag reaches the store as *syntax*
  (`'x'@de` has no place for a quoted tag), so `SparqlSerializer` escapes the value and interpolates the
  tag raw — an unvalidated tag from request data would carry query text into an update on `Commit()`. An
  **untagged literal is a plain `string`**: `LangString.Language` is never null, so there is no second
  way to spell "no tag", and `"Hallo"` can never equal `new LangString("Hallo","de")`. There is
  deliberately **no conversion to or from `string`** (ADR-0025 applied, not repeated — `label ==
  "Hallo"` must not compile), but `==`/`!=` between two `LangString`s are declared, or a class compares
  by reference.
- **A literal reads into a type that holds it, and writes back as the same datatype** (0053). Each of
  these was a defect a consumer worked around:
  - `xsd:integer` reads as the narrowest of `Int32`/`Int64`/`decimal`. It used to be `Int32` and
    overflow; a value that fits is still an `Int32`, so `int` properties are unaffected.
  - `xsd:date` reads as **`DateOnly`**, which is why the core multi-targets. On netstandard2.0 it reads as a
    `DateTime` at midnight UTC, and nothing tests that branch. A zone offset is dropped. A `DateTime`
    property still reads an `xsd:date`, as midnight UTC, but writes `xsd:dateTime` back. That conversion
    has one home, `DateConversion`: the mapping's setter, gate and remove path, `HasProperty` and the LINQ
    projection all call it.
  - Every `xsd:dateTime` reads as `Kind=Utc`. A zone-less one used to read as `Unspecified` in memory,
    where Virtuoso returned `Utc`, and a caller's `ToUniversalTime()` shifted it. The serializer was never
    the problem: `XmlConvert` writes `Unspecified` as it stands, as UTC.
  - `xsd:time` reads as `TimeOnly` (net8.0; a `TypedLiteral` on netstandard2.0), `xsd:unsignedByte` as `byte`
    and `xsd:byte` as `sbyte` (0056). On Virtuoso a time works only in a `DATA` block: a commit sends its
    times in one (`VirtuosoStore.BuildGroundUpdate`), a query cannot have one as a parameter, and staging an
    edit of one in a layered view throws. **Only the times go there**: a `DATA` block keeps an integer
    datatype that a template turns into `xsd:integer`, so sending the rest there would change what every
    commit stores. Deleting matches by value in both forms. A new blank node's times follow once the server
    has named it.
  - **Every other literal reads as a `TypedLiteral`**, text and datatype verbatim (0056): a datatype with no
    .NET type, text its datatype cannot read, and an `xsd:duration` with years or months. It used to become a
    `string`, and so an `xsd:string` on the next write. A mapped `string` still reads the text
    (`XsdTypeMapper.IsReadAsText`); a mapped `TypedLiteral` takes every literal without a language tag.
  - **LINQ compares both as .NET does** (0056), never with a bare `=` or `<`: `TermComparison` tests text and
    datatype of a `TypedLiteral` (`=` compares by value, and `!=` loses unknown datatypes), and `Comparable`
    turns an `xsd:time` into text without its zone, on both sides (stores disagree or return nothing).
  - `xsd:anyURI` reads as **`AnyUri`**, kept verbatim and written back as a literal. It used to be a
    `Uri`, which is written as an IRI. It has no conversion to `Uri` or `string`. A `UriRef` property still
    receives an absolute, writable one **read from the store** (`AddPropertyToMapping`, only with
    `fromModel`), so models from rc.6 keep their data. Never convert one the caller adds: it would be
    written as a link.
  - **A lexical form its deserializer cannot read never fails the read.** It lands unmapped, as a refused
    conversion does. One overflow used to fail every row of the query.
  - **Bindings have one contract.** An IRI, stored or computed, is a `UriRef`; an unbound variable is
    *absent*; no provider type reaches the caller. Virtuoso returned `DBNull` and `SqlExtendedString`.
    The dotNetRDF parser, which every other store shares, is the reference, and Virtuoso's must match it.
  - Virtuoso hands back a date as a `VirtuosoDateTime` (`Kind=Unspecified`, `ToXSD_String()` gives
    `yyyy-MM-dd`) and every dateTime as a plain UTC `DateTime`. `VirtuosoCell` turns a cell into the RDF
    term; where the driver cannot say whether there was a `Z`, it returns the other term as an *alternate*,
    which is deleted with the value and never written. `VirtuosoCellParsingTest` reaches every branch with
    constructed provider values. The test project references the vendored OpenLink DLL for that.
  - `AddProperty`/`RemoveProperty` take an `AnyUri`, `TypedLiteral`, `byte` and `sbyte` (on `IResource`), and a
    `DateOnly` and `TimeOnly` (on `Resource` only). An `IResource` member present in the net8.0 build alone
    would fail to load for a netstandard2.0 implementer.
  - `LiteralRoundTripTest`, `NumericRoundTripTest`, `StoredTermEditTest` and `ExactTermsTest` are the shared
    suites for all of this. **Overriding one of their parameterized tests needs its `[TestCaseSource]`
    repeated**, or NUnit runs no case at all and stays green. Found alongside, and still open:
    - Oxigraph cannot parse `COALESCE (`, so LINQ on a value-type member fails there (#78).
    - Virtuoso binds a computed boolean as an `Int32` (#80), and changes numbers on the server: integers
      at or beyond 64 bits and `xsd:decimal` precision (#81).
    - The in-memory engine casts a zone-less `xsd:dateTime("…")` in the machine's time zone (#82).
    - A LINQ comparison on a nullable value-type member throws (#84).
- **The property's declared type decides how tags are handled** (0048). `Resource.Language` and the
  `languageInvariant` flag are **gone** — there is no ambient state, so a resource is safe to read in
  two locales at once:

  | Declared type | Sees |
  |---|---|
  | `string`, `List<string>` | untagged literals only (what `languageInvariant: true` used to mean) |
  | `LocalizedString` | every language, one value each |
  | `LocalizedStringCollection` | every language, several values each |
  | `LangString`, `List<LangString>` | tagged literals, raw triple view |

  `HasProperty`/`RemoveProperty` with a tag **answer rather than throw** — a value cannot carry a
  malformed tag, so the answer is `false` and the removal a no-op; `AddProperty` still throws, because
  naming a tag to write is an intention.
  Containers hold **all** languages at once, so `Languages`/`ListLanguages()` can answer which exist and
  editing one never disturbs another. `Best()` is RFC 4647 **Lookup**, which truncates the *request* —
  `de-DE` finds a `de` value, `de` does not find `de-DE`. Indexers are exact-match on get *and* set, so
  `t[k] = t[k]` cannot move a value between languages. Declaring `LocalizedString` against genuinely
  multi-valued data is **lossy** — it keeps the last value — exactly as a mapped `string` already does
  to a multi-valued predicate; `LocalizedStringCollection` is the escape hatch. The dropped value is
  **orphaned, not deleted**, and this file previously claimed the opposite. The commit snapshot comes
  from `ListValues()`, i.e. the resource *after* the container dropped the duplicate, so it sits in
  neither side of the 0039 delta: `HasUnsavedChanges()` is `false` and `Commit()` emits nothing. The
  value stays in the store, permanently invisible through that property, and nothing will ever remove
  it. Same for a mapped `string` over a multi-valued predicate — both measured, and pinned by
  `AValueDroppedByASingleValuedContainerSurvivesInTheStore`.
  `[RdfProperty(uri, languageInvariant)]` still compiles for one release and raises
  **TRIN008**; `RdfPropertyAttribute`'s two-argument constructor is `[Obsolete]` and goes in 2.1.
  Containers are declared **get-only** — they are mutated in place, not assigned, and a setter both
  admits `null` and aliases one container across two resources, so **TRIN009** warns. The diagnostic is
  not the guarantee, though: a hand-written mapping never reaches the generator, so `SetValue` **copies
  into** the container the mapping owns rather than assigning the reference. Assigning `null` empties it
  (it used to leave the mapping holding none, so the next `ListValues()` threw and took `Commit()`,
  `HasUnsavedChanges()` and the snapshot with it) and `a.Title = b.Title` copies rather than aliases.
  Only `LocalizedString` and `LocalizedStringCollection` can be mapped — `ILocalizedText` is their
  shared surface, **not an extension point**, and anything else is refused at registration rather than
  accepted and silently dropped. The generator emits
  exactly the accessors the declaring half declares (each with its own modifiers, so `private set` and
  `init` round-trip); emitting `get`+`set` unconditionally used to make the get-only form CS9253.
  **LINQ** queries one language at a time: `Where(d => d.Label["de"] == "Hallo")`. The tag must be a
  constant, because it becomes part of the query text — a closure is folded to one by the partial
  evaluator, a per-row value is refused.
  **The tag is attached where a pattern is emitted, and it is part of the binding's cache key.** Both
  halves are load-bearing and neither fails loudly. Keying by predicate path alone gave `Label["de"]`
  and `Label["en"]` in one query *the same* variable, so the constraints met as
  `LANG(?v)="de" && LANG(?v)="en"` — unsatisfiable. Constraining at comparison time instead left every
  other consumer of that variable reading it bound to all languages.
  **Four functions own this and nothing else may re-derive it:** `MemberConstraint` decides
  *whether and to what*; `AddMemberPattern` emits a member's triple with it; `BindingKey` computes the
  cache key; `MemberOperand` turns a constrained binding into a filter operand (`STR(?v)`). Fixing
  this per call site is how it keeps regressing — first the tag was applied only on `== constant`,
  then only on paths going through `BindChain`, leaving `.Count`'s sub-select, `.Any()`'s EXISTS group
  and `SelectMany`'s element each emitting an unconstrained pattern of their own, and the projection
  paths computing the pre-tag key by hand so their reuse branch never ran.
  **`ChainKind.Localized` deliberately has no case in `TranslateChainComparison`.** It had one, ahead
  of `default`, and that position *was* the bug: `default` is where `== null` becomes a (NOT) EXISTS
  and where `inDisjunction` decides optional binding, so a case in front of it silently skipped both —
  `Title["de"] == null` threw, and `Title["de"] == x || Title["en"] == y` quietly meant *and*.
  Indexing a `LocalizedStringCollection` in a query is **refused**: its indexer yields every value for
  the tag, and recording that as a scalar made ordering drop rows.
  The emitted form is `LCASE(LANG(?v)) = "de"` plus `STR(?v) = "…"`, **not** `?v = "…"@de`: measured on
  dotNetRDF 3.5.2, a language-tagged literal inside a `FILTER` comparison matches regardless of its tag
  (`"x"@fr` matched a `@de` value), while the same literal in a *triple pattern* matches correctly and
  `STR`/`LANG` evaluate correctly. `LCASE` wraps `LANG` because stores disagree about the case they hand a
  tag back in. Measured by removing it: **Fuseki and GraphDB fail, Oxigraph and the in-memory engine
  pass** — so the defect is real on half the backends and invisible to the fast suite, and it needs a
  **region subtag** to show at all, since a bare `de` has no case to disagree about. Every localized
  test written before it used bare tags, which is why four green suites said nothing about it;
  `QueriesALocalizedPropertyByTagAcrossStores` is the guard and lives in the shared store fixture.
  Three things are **refused rather than approximated** (the ADR-0041 posture):
  `Best()`/`TryGetBest()`, because RFC 4647 lookup is a client-side fallback walk that `langMatches`
  would answer differently; projecting a single language (`Select(d => d.Label["de"])`), because the
  bound variable carries every language; and `.Count`/`.Any()` on a container, because
  `LocalizedString` counts *languages* while `LocalizedStringCollection` counts *values*, so no single
  triple count is right for both. Filter on the language in `Where` and project the resource instead.
  A mapped `string` binds with `LANG(?v) = ""`, so it never matches a tagged literal — previously true
  only for `==`, since a plain literal term matches only a plain literal, but *not* for `StartsWith`
  (SPARQL argument compatibility makes `STRSTARTS("x"@de, "x")` true) nor for `Select`, which returned
  tagged values unwrapped. Measured before keeping: over 20k documents the added filter is below the
  run-to-run noise floor.
  Such a constrained variable is then compared by **`STR(?v)`, never term equality** — on **Virtuoso
  7.2**, `?v = "x"` is false whenever a `LANG()` constraint on the same variable is in the query, even
  though `?v = "x"` alone and `LANG(?v) = ""` alone each return the rows. Every spelling of the
  language test fails that way and every one passes with `STR()`. It converges on the same comparison
  form the localized path uses for the opposite reason (a tagged term in a `FILTER` is matched
  tag-blind). It stayed invisible because Virtuoso's **only** LINQ coverage was two layered-model
  tests — a mapped-string `Where` was never queried against it directly.
- **A required `member == "constant"` on a mapped string is also looked up by value** (0051): that
  filter is not indexable, so the lookup grew with the model (30 ms per lookup at 100k on Virtuoso).
  The translator adds `{ SELECT DISTINCT ?s WHERE { { ?s <p> "x" } UNION { ?s <p> "x"^^xsd:string } } }`
  in front of the selection and keeps the filters, or only the plain branch on a store that declares
  `StoreBase.PlainLiteralsAreXsdStrings`. Both spellings elsewhere and the `DISTINCT` are load-bearing:
  **Virtuoso stores an untagged string in one of two forms by write path** (`Commit()`/`INSERT DATA` only
  match the plain constant, a replacing `Read` only the typed one), while the four RDF 1.1 stores treat
  the two as one term and would return every row twice. Those four declare the fact; a `SparqlEndpointStore` or a
  custom store does not, and gets both branches, which is right everywhere. Seed a Virtuoso test through Turtle only and
  you see one form. The lookup is evaluated before it is joined, so it trades O(model) for O(matches):
  `Any`/`First`/`Count` over a value many resources hold get slower (in memory `Any` ~1000× at 100k),
  kept on purpose for the point-lookup case (ADR-0051, `LinqSelectivityBenchmarks`). The second
  branch made it pure cost on Oxigraph (74 ms → 2.3 ms at 100k without it). **Through a layered view it still
  grows** on Oxigraph and Fuseki (#118): the overlays joined to the lookup hold a `MINUS`. Chained members, `||` and
  value types get no lookup (#117).

## Other architecture notes

- **RDF engine** (ADR-0038, supersedes the 0006 pin): dotNetRDF **3.5.2**, split across
  `dotNetRdf.Core` (engine) + `dotNetRdf.Client` (HTTP connectors) + `dotNetRdf.Inferencing`
  (`RdfsReasoner`); all netstandard2.0. A graph's identity is **`IGraph.Name` (an `IRefNode`) and it is
  immutable** — construct graphs with their name. Gotcha: a parsed `@base` overwrites `Graph.BaseUri`,
  and the Sesame/Fuseki connectors still pick the graph they *write* to from `BaseUri`, so the store
  read paths re-assign it after parsing.
- **Writing one resource as RDF** (ADR-0057): `resource.Write(stream, format)`, an extension on `IResource`,
  writes the resource's own triples from `ListValues()` — *not* `ListValues(forSerialization: true)`, which
  despite its name leaves the unmapped ones out. It replaced the Newtonsoft `JsonResourceConverter`. Some
  things are easy to break. It decides blank nodes by `IsBlankId()`, the **opposite** of `SerializeUri`,
  because a document leaves the store and Virtuoso's `nodeID://` would become a global IRI. It is a second
  place that turns a value into a term, so `EveryValueBecomesTheTermCommitWrites` compares it with
  `SerializeValue` for every type in `XsdTypeMapper`'s table. It writes a literal the way `Commit()` does,
  including the stored term a resource remembers (ADR-0056): an `xsd:integer` read into an `int` stays
  `xsd:integer`. So `StoredTerms` keeps each term object beside its SPARQL fragment; a writer that asks only for
  the fragments would drift from the commit again.
  And the bookkeeping members (`IsNew`,
  `Model.IsEmpty`, …) are `[IgnoreDataMember]` for the sake of applications that use plain Newtonsoft:
  without it, serializing a resource runs a query.
- **The five text formats are written by our own `RdfTextWriter`** (ADR-0057), because dotNetRDF's writers
  change what they are given: normalized IRIs, `5` for a decimal, a self-linked blank node split in two, an
  emoji as two surrogate escapes no parser accepts, and a stack overflow or an endless loop on a cyclic list.
  Never abbreviate in it anything that can be read as something else. RDF/XML, RDF/JSON and JSON-LD stay on
  dotNetRDF, written from a graph, which merges IRIs that differ only in spelling: `resource.Write` refuses what
  would be lost, `model.Write` does not.
  **Wherever a dotNetRDF writer is still used, never with its defaults**: `HighSpeedModePermitted = false` and at
  most `WriterCompressionLevel.Medium` (no list search), or `NTriplesSyntax.Rdf11`. `OxigraphConnector` and
  `VirtuosoManager` load graphs through one each. Fuseki's is inside dotNetRDF's connector and cannot be
  configured: a replace there percent-encodes non-ASCII IRIs (`doc/known-test-failures.md`). **Test a writer with
  one triple as well as several**, and a load both with `update` and without: they take different code paths.
- **Compacted JSON-LD** (ADR-0058): `Write(stream, format, JsonLdWriteOptions)` on a result, a model, a resource
  and a keyset page, all in `JsonLdDocument`. **Nothing is fetched**: dotNetRDF's processor fetches every URL a
  context names by default, so the document loader serves only `Contexts` and refuses the rest by name. Native types stay off, or `"007"^^xsd:integer` becomes the number 7. **Same graph, same
  bytes**: blank nodes are relabeled by RDFC-1.0, and where dotNetRDF's canonicalizer gives up (a plain
  `Exception` after 1000 recursions — a list of 100 equal items, six mutually linked blank nodes) they are
  numbered `_:b0`… instead; the expanded form is sorted before compaction. **dotNetRDF's JSON-LD reader is wrong**
  for a bare string under a full-IRI key: it applies the coercion of the term naming that IRI. The writer follows
  the spec (checked against jsonld.js 8.3.3); a store test whose context coerces will fail the round trip through
  `Read`, which is why `ExactTermsTest`'s context does not.
- **Reading JSON-LD never fetches a context** (ADR-0060), from a string, a stream or a file: a remote context is
  refused with a `NotSupportedException` naming the URL, before anything is written. Trusted ones go in
  `JsonLdReadOptions.Contexts`, taken by `Read` extension overloads on `IModel` and `IStore`, which parse in the core
  and hand the store N-Triples (one more parse, about 1.5× in memory). The reader and the writer share
  `JsonLdContextLoader`; **never construct a `JsonLdParser` without it**. A URL read still fetches, deliberately: the
  server it names can redirect the reader anywhere anyway. An inline `@import` fails inside dotNetRDF with an
  `ArgumentNullException` (no base IRI) before any loader is asked — refused, but not with Trinity's message.
- **Keyset paging** (ADR-0059): `model.GetPage(new KeysetView(focusSelect, viewConstruct, descending), size,
  after)`. The page query is the focus pattern grouped by node, `HAVING` after the cursor, `ORDER BY` key, key
  text, key datatype, IRI, `LIMIT size+1`; the view query is the caller's CONSTRUCT with `VALUES` inserted by
  `SparqlQueryPreprocessor.InsertIntoWhereClause`. **The shape is what the five stores answer alike, so do not
  "simplify" it**:
  - one level, nothing but aggregates after `GROUP BY` (`MIN(STR(?e))`, not `STR(?e)`), the cursor's IRI as
    `STR(<iri>)` and a string key as `STR(MAX(?k))` — Virtuoso 7.2 gave wrong pages for a sub-select, a bare
    `STR(?e)`, a string literal for the IRI and a string `MAX` against a literal (table in the ADR). `STR` only for
    a string key, or 10 sorts before 7;
  - the key's text and datatype between key and IRI, in `ORDER BY` and `HAVING` alike, because Jena orders keys
    equal in value but different as terms (`"7"^^xsd:int`, `"7"^^xsd:integer`) by text then datatype before any
    later condition — Fuseki lost nodes without them. They are `ORDER BY` *expressions*: projected beside the key,
    dotNetRDF leaves `STR(DATATYPE(MAX(?k)))` unbound and misorders the ties;
  - only numbers, strings, `xsd:date` and `xsd:dateTime` keys: every other datatype measured lost nodes on at
    least one store (Virtuoso repeated one forever), so each page refuses them from the rows it read. The datatype
    is not enough: NaN and text the datatype does not allow (`"abc"^^xsd:int`) compare with nothing and are refused
    too, checked as text for `xsd:decimal` and the unbounded integer types, which a .NET number can overflow.
  The focus node is read as `STR` of its IRI because dotNetRDF's result parsers percent-encode non-ASCII IRIs,
  which made paging endless on Oxigraph. The cursor is unsigned on purpose: its values reach the query only through
  `SparqlSerializer`, and it reveals the last node's key.
- **LINQ-to-SPARQL** (ADR-0037, supersedes 0007): an **owned provider** under `Trinity/Query/Sparql`
  (own SPARQL AST → serializer → `Model.ExecuteQuery`/`GetResources`); re-linq / Remotion.Linq retired.
  `IModel.AsQueryable<T>()` routes to it, and it emits SPARQL strings — so it's decoupled from
  dotNetRDF's Query Builder and the 3.x upgrade won't touch it. A few LINQ-provider gaps stay quarantined.
- **Oxigraph refuses what it cannot do** (ADR-0047). It is the thinnest backend: no reasoner, no
  client-visible transactions, no auth, and no dataset/repository concept — one server is one store,
  so `host` is the whole connection string. `inferenceEnabled: true` **throws** rather than being
  ignored the way Fuseki ignores it: ADR-0022 permits either, but its Consequences name the silent
  no-op as the defect, and an un-inferred answer is indistinguishable from a correct one. That
  inverts the second half of two `LayeredModelMaterializationTest` cases — materialization lifts
  *Trinity's* refusal (ADR-0042), it cannot conjure a reasoner. Covering a strict backend also found
  three defects the lenient ones hide: dotNetRDF emits **invalid RDF/XML** (unquoted DTD entity
  values) and **BOM-prefixed Turtle**, and its catch-all `Accept` header lets an ASK come back as the
  plain text `false`. The adapter writes BOM-less Turtle and picks `Accept` by query form — for
  `SELECT`/`ASK`, **SPARQL JSON results first**, not dotNetRDF's XML-first order, because Oxigraph writes a
  carriage return raw into XML results and an XML parser normalizes it to LF (XML 1.0 §2.11), so every
  read built on bindings returned a stored CR as LF while the stored value stayed exact (ADR-0052). A
  query of **unknown form** (a raw string the strict parser rejects) gets JSON results first too: offered
  dotNetRDF's catch-all header, Oxigraph answered `SELECT` and `ASK` in **CSV** despite its q=0.1, and the
  `ASK` as a bare `true` nothing could parse.
  `StoreBase.TryParse` is shared for the same reason `GroupByTargetGraph` is — GraphDB's copy had no
  TriG case, so TriG read from a string or stream was handed to the RDF/XML parser. Virtuoso kept two switches
  of its own until #55, with the same kind of gaps. The rule they share: a string or a stream goes into the graph
  the caller names, whatever graphs the document names; only a TriG **file** keeps its graph names. A **file** is
  read in the format given, through `StoreBase.LoadGraphFromFile` (ADR-0060), never dotNetRDF's `LoadFromFile`, which
  picked its own parser by extension and so read JSON-LD with the fetching one. The helper gives the graph the
  file's `file:` IRI as base — spelled as an IRI, since on Linux `new Uri(path)` is spelled as the path and no store
  accepts that — and decompresses a file given a zipped format or named `.gz` (N-Triples and RDF/JSON have no
  zipped format, so the name is their only sign). `LoadGraphs` maps extensions with
  `StoreExtensions.GetSerializationFormat`, which must keep every extension dotNetRDF's table had a format for.
  `DocumentReadTest` (every format, string and stream, `update` or not) and `MultiGraphTrigTest` run on all five.
  **A Graph Store `SaveGraph` is a `PUT`, i.e. a replace**: `Read(update: true)` must add through
  `UpdateGraph` (or Oxigraph's `AppendGraph`), and until the PR #46 review Fuseki and GraphDB lost data
  here. **Name graphs by `OriginalString`, never `AbsoluteUri`**, which lower-cases the host. dotNetRDF's
  connectors and its SPARQL results parsers both normalize that way; Oxigraph works around both, while
  Fuseki/GraphDB/Virtuoso are quarantined (`doc/known-test-failures.md`).
- **RDF 1.2 is in progress** (ADR-0055, for 2.0, on Fuseki 6 and Oxigraph only; the ADR lists the work items and
  which are done). Until a `TripleTerm` type exists, a triple as a term is refused wherever Trinity would get it
  wrong, and the two refusals have one home each: `StoreBase.RequireNoRdfStar` for a parsed document, called by
  `TryParse`, `GroupByTargetGraph` and `LoadGraphFromUrl`, and `StoreBase.RequireNoTripleTerms` for a graph to be
  written. **dotNetRDF reads and writes `<< s p o >>` with the meaning of the 2021 RDF-star draft; in RDF 1.2 the
  same text is another graph** (a reifier), so never hand such a document on, and never write that form. A new
  read path that parses with dotNetRDF directly needs the first check. A query result is not checked yet: a triple
  term there is `null` in a binding and missing from a resource.
  **RDF 1.2 syntax in a query or an update passes the preprocessor**, on Fuseki 6 and Oxigraph. dotNetRDF's
  tokeniser does not know it, so `SparqlPreprocessor` takes the seven pieces of punctuation out of the text first,
  through `LookaheadTextReader`. That has to stay a `ParsingTextReader`: dotNetRDF wraps any other reader in a buffer,
  and the text looked ahead at is then not the text it reads. The in-memory store, GraphDB and Virtuoso call
  `StoreBase.RequireNoTripleTermSyntax` in `ExecuteQuery` and `ExecuteNonQuery`, because two of them store the older
  model silently and the third reports success for an update it rejected (#50). **A triple inside `<<( )>>` or
  `<< >>` is named, not stated, and what `{| |}` says is about the reifier**, so `ProvidesStatements()` compares only
  the variables of the outer triple. `TripleTermSyntaxTest` and
  `TripleTermSyntaxRefusalTest` are the shared suites; the Fuseki 5 project leaves the first one out.
- **Fuseki is a first-class backend** (ADR-0043), not the experimental one the older ADRs describe. Covering
  it found three defects the other backends hid. The layered view's `FROM NAMED` dataset clause was emitted
  **twice**, because `SparqlPreprocessor` never recorded a `FROM NAMED` graph and so could not suppress the
  duplicate — Virtuoso and GraphDB tolerate the repetition, Jena rejects it (HTTP 400). Then moving the
  `ContainsModel` test into the shared `StoreCatalogTest<T>` found that **Virtuoso answered `true` for every
  URI** (it ran an `ASK` and counted rows, so it never read the boolean) and that the in-memory store
  answered `true` for a null URI. `SparqlPreprocessor` keeps `DefaultGraphs` and `NamedGraphs` apart for the
  same reason: `FROM <g>` and `FROM NAMED <g>` are independent clauses, and conflating them makes assigning
  a model silently empty the default graph. If you add a backend, or share a per-store test, expect it to
  find things — that is the point of having more than one.
- **Stores** (ADR-0008/0009): `IStore`/`IModel`/`StoreFactory`; providers registered **manually**
  via `StoreFactory.LoadProvider<T>()`. The `[Export]`/`System.Composition` MEF wiring is dead code.
  `provider=stardog` references and a Stardog test project exist but there is **no Stardog provider**.

## Conventions

- Every `.cs` starts with the MIT license header block (Copyright Semiodesk GmbH). Preserve it on new
  files. **New files name only Moritz Eberl** in the `AUTHORS` block — Sebastian Faubel no longer
  contributes. Existing files keep both names; the attribution was accurate when they were written, so
  there is nothing to correct.
- 4-space indent, Allman braces, XML-doc comments on public members. No `.editorconfig` yet.
- Nullable/ImplicitUsings are **not** enabled repo-wide (a deliberate later pass).

## Pointers

- **Decisions & history:** `doc/adr/README.md`; known-failing tests: `doc/known-test-failures.md`.
- **Releasing:** `RELEASING.md` — push a version tag, then approve the run (ADR-0062).
- **External consumers:** `C:\Projects\elxgen` (ElectrixOS), `C:\Projects\DevHub` (Relay) — real
  usage; both migrate to 2.0 (`partial` properties) when they adopt it.
- Persistent cross-session notes live in Claude's auto-memory.
