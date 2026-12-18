# Known test failures (quarantined)

These `Trinity.Tests` cases are `[Ignore]`d so the suite is green on CI while the underlying
issues are tracked. None are regressions from the SDK/CPM modernization (Milestone 1) — they
are pre-existing or net472→net8 runtime-behavior differences. Revisit as noted.

| Test | Bucket | Why | Follow-up |
|---|---|---|---|
| `LinqTestBase.CanSelectResourcesWithOperatorTypeOf` | semantics | Needs **polymorphic base-type queries**: its last assertion expects `Query<Agent>()` to also return resources typed with a subclass (`Person`). `is T`, `GetType() == typeof(T)` and `OfType<T>().Count()` are all implemented now — only that assertion fails | **Open decision** (ADR-0037): `GetTypes()` emits a class's own `[RdfClass]` only, so a `Person` is not typed `foaf:Agent`. Either expand a base-type constraint to a UNION over registered subclasses, or leave it to store-side `rdfs:subClassOf` inference |
| `ResourceWriteSemanticsTest.CanRemoveBlankNodeValuedLink` | defect (**write** path) | **The read half of this was fixed by ADR-0046** and is now covered by the split-out `CanReadBlankNodeValuedLink`, which passes. The test now reaches the delta it was written for and fails there: `SparqlUpdateException: "Cannot create a DELETE command where any of the Triple Patterns are not constructable triple patterns (Blank Node Variables are not permitted)"`. The recorded cause until then — `RdfParseException: "Cannot resolve a Relative URI Reference since there is no in-scope Base URI"` — was the lazy-load filter interpolating the blank id as `<_:0>`; that shape is gone | Make the delta delete a blank-node-valued triple **through a variable bound by a WHERE** instead of naming the node, which is what the old whole-resource rewrite did implicitly. Extends item 6 of `doc/trinity-write-semantics.md` |

`CanSelectResourcesWithOperatorTypeOf` runs under both `LinqModelTest` and `LinqModelGroupTest`
(2 results); with the blank-node case that is the entire quarantined set in `Trinity.Tests`. The
blank-node entry lives in the shared `ResourceWriteSemanticsTest<T>` fixture, so it is also skipped once
per store suite.

**The blank-node entry changed cause, not just wording (ADR-0046).** It was quarantined as a *read*
defect; the read is fixed and covered, and what remains is the write hazard the test was originally
written for. That is the outcome the previous follow-up note predicted — fixing the read moves the
failure one layer in — so the entry is narrower now, not resolved.

The two `…WithInferencingEnabled` cases were quarantined here until **ADR-0045** finished in-memory
inferencing; they now pass. `CanSelectResourcesWithOperatorTypeOf` stays, because it is not an
inferencing gap: it wants a base-type query to return subclasses with the flag **off**, which
contradicts `SparqlLinqExemplarTest.FiltersToExactType`. ADR-0045 settled the flag-*on* half; the
flag-off half is still an open semantics choice.

Of these, the LINQ entry is an open design decision. **The blank-node entry is a genuine defect** — the
only quarantined case that is. No quarantined test is a missing LINQ translation or a datatype bug.

### Store suites: what each backend skips, and why

These are `Assert.Inconclusive` overrides in the per-store fixtures, not `[Ignore]`s, and each names a
store limitation rather than a Trinity defect. The shared blank-node case above is skipped once per
store on top of these, and so is the exact-IRI defect described after the table.

**Oxigraph's inferencing cases are not here, deliberately.** It has no reasoner, so the four shared
inferencing tests and the two materialized ones would be the obvious candidates to skip — but the
store *refuses* an inferencing query rather than answering it without (ADR-0047), so the per-store
fixtures override them to **assert the refusal** instead. Six assertions rather than six skips.

| Store | Skipped | Why |
|---|---|---|
| **Fuseki** | `TestInferencing`, `GetTypedResourcesWithInferencingTest`, `MappingTypeWithInferencingTest`, `MappingTypeCollectionWithInferencingTest` | Fuseki has **no per-query inference switch**: a Jena reasoner is a property of the dataset, so it applies to every query or to none. Giving the test dataset a reasoner would make these four pass and make `inferenceEnabled: false` quietly lie. ADR-0022 makes inferencing a capability a store may ignore; ADR-0043 records the decision |
| **In-memory** | `TwoTypedLiteralMembersCompareInLinqAsInDotNet` | dotNetRDF does not see an outer variable in a filter inside `EXISTS`, so `t.Items.Any(i => i == t.Other)` finds nothing, whatever the type. Measured with plain SPARQL on 3.5.2 (#93) |
| **Virtuoso** | `Int64Test`, `Uint64Test`, `Int16Test`, `Uint16Test`, `UintTest`, `TimeSpanTest`, `TimeSpanResourceTest` | Virtuoso widens the small integer types into an integer box and does not support `xsd:long`/`xsd:duration`. The `Test<TValue>` helper reads the **unmapped** bag, which declares no target type to convert into (ADR-0040) |
| **Virtuoso** | In `LiteralRoundTripTest`: the integer subtypes written by a commit, durations, and an `xsd:time` as a query parameter. In `StoredTermEditTest`: replacing or copying a literal of an integer datatype. In `ExactTermsTest`: durations. In `NumericRoundTripTest`: integers at or beyond 64 bits | A commit's `INSERT` template turns every integer datatype into `xsd:integer`, an `xsd:duration` cannot be stored, and an `xsd:time` in a pattern or filter fails with `DT011` (ADR-0056, #92). The server wraps such integers (#81) |
| **Oxigraph** | `Int64Test`, `Uint64Test`, `Int16Test`, `Uint16Test`, `UintTest` | Oxigraph canonicalizes the integer-derived XSD datatypes into `xsd:integer`, so a literal written as `"5"^^xsd:short` reads back as `Int32` — confirmed at the protocol level with raw SPARQL, so it is the store's value-space normalization rather than anything the adapter does. Same split as Virtuoso: mapped properties convert into their declared type (ADR-0040), the unmapped bag has none to convert into |
| **Oxigraph** | The LINQ cases on a value-type member in `LiteralRoundTripTest` and `NumericRoundTripTest` | Oxigraph cannot parse `COALESCE (`, which such a comparison contains (#78) |
| **GraphDB** | — | none, apart from the exact-IRI defect below |

**One per-store skip is a defect, not a limitation: `StoreCatalogTest.AGraphIsAddressedByTheExactIriItWasNamedWith`**,
skipped on Fuseki, GraphDB and Virtuoso. Their Graph Store writes name the graph by `Uri.AbsoluteUri`, inside
dotNetRDF's `FusekiConnector`, its Sesame connector (which `GraphDBConnector` builds on) and the Virtuoso
manager. `AbsoluteUri` lower-cases the host and re-escapes the path, while the SPARQL path uses
`OriginalString`. So a graph named `http://Example.org/g` is written under one IRI and queried under
another, and a `Read` into it seems to vanish. Oxigraph passes because `OxigraphConnector` addresses graphs
itself. Two related findings: dotNetRDF's SPARQL results parsers (JSON and XML) lower-case the host of
every IRI they return, so `OxigraphConnector.ListGraphNames` reads names through `STR(?g)`; and any IRI
coming back in a result set has lost its case on the backends that parse results with dotNetRDF (all but Virtuoso).
**Graph results (`DESCRIBE`, `CONSTRUCT`) differ by store, not by parser**: measured on a subject written
through `Commit()`, the in-memory store and Fuseki hand it back with its host lower-cased, while GraphDB,
Oxigraph and Virtuoso keep it — though GraphDB and Oxigraph parse with dotNetRDF and the in-memory store
parses nothing. `ResourceMappingTest.GetResourceOfAMixedCaseHostSubjectReadsItself` is the guard, and it is
why `Model.GetResource<T>` falls back to `UriRef` equality when no subject matches exactly. Below that,
dotNetRDF compares graph nodes by `Uri` equality, so IRIs differing only by host case, default port,
dot-segments or percent-encoding are one node in a graph result (`DescribeAnswerMatchTest`). The fix for the three stores is
the same connector override Oxigraph has; it was left out of the Oxigraph PR to keep that PR reviewable.

**Replacing a graph on Fuseki has two more defects**, skipped in `FusekiDocumentReadTest`. It goes through
dotNetRDF's `FusekiConnector.SaveGraph`, which sends RDF/XML written with that writer's defaults. `update: true`
takes another path and has neither.

`AnEmojiInAnIriIsLoadedUnchanged`: the writer uses `Uri.AbsoluteUri` for every IRI, which percent-encodes
characters outside ASCII. `http://example.org/Müller` is stored as `http://example.org/M%C3%BCller`, another
resource, and is not found under the name it was read with (measured; the same family as #53). Literals are not
affected.

Two cases of `ACyclicListIsLoaded`: the writer abbreviates lists. When the `rdf:rest` of a node is both
`rdf:nil` and part of a cycle, the search for lists never ends, so `Read(update: false)` hangs. Such a document
is valid RDF but very unusual, and a plain cycle is no problem. Oxigraph's adapter had the same defect, with a
stack overflow, and no longer does, because it is our own code (ADR-0057).

The fix for both is the same connector override as for the exact-IRI defect above.

**No store suite has a failing test.** Virtuoso and GraphDB each carried four *failing* inferencing
tests until ADR-0044; both turned out to be provisioning gaps — Virtuoso's rule set was declared only
in the `ontologies.config` that ADR-0011 retired, and GraphDB's reasoner had no `nco` class hierarchy
to work from because the shared `TestOntologies` never seeded it. Fuseki's four remain inconclusive
because it genuinely cannot switch inference per query.

Fuseki additionally requires a **5.x server**. Jena 4.x answers HTTP 500 *"Not a valid UUID string"* to
any query naming a `urn:uuid:` IRI — which is what `Model.CreateResource()` mints by default — so on
4.x such a resource is writable but permanently unreadable (ADR-0043).

### Why in-memory inferencing did not work (diagnosed on dotNetRDF 3.5.2) — **fixed in ADR-0045**
Kept because the diagnosis was right and the shape recurs. Three independent gaps, any one of
which would have been enough:
1. **The flag is ignored.** `dotNetRDFStore` never reads `inferenceEnabled` — it accepts the parameter
   and drops it, so `Query<Agent>(true)` emits exactly the same SPARQL as `Query<Agent>()`.
2. **No reasoner is ever created** in these tests. `dotNetRDFStore` only builds an `RdfsReasoner` when
   the connection string carries a `schema=` key; the tests use plain `provider=dotnetrdf`.
3. **Even with a reasoner it would not help.** dotNetRDF materializes inference when a graph is *added*
   to the store (`AddInferenceEngine` + `Add`), but Trinity writes data via SPARQL UPDATE through
   `LeviathanUpdateProcessor`, which bypasses the store's inference engine entirely.

What the tests want is `rdfs:subClassOf` reasoning (`foaf:Person`/`foaf:Group` ⊑ `foaf:Agent`) gated
behind `inferenceEnabled` — **the same capability as the polymorphic base-type query** that
`CanSelectResourcesWithOperatorTypeOf` wants ungated (ADR-0037). Implementing it is a design choice:
query-time expansion (e.g. `?s rdf:type/rdfs:subClassOf* <T>`, which needs the schema axioms in the
queried dataset — today the ontologies live in separate graphs from the model) versus materializing
inferred triples on write. Deciding it would resolve all three remaining quarantined cases at once.

**Resolved by the LINQ provider rebuild (ADR-0037):** `CanSelectResourcesFromQuerySourceProperty`
(returned 1 of N resources), `ProjectionTest` (emitted invalid SPARQL) and `SelectAdditionalFrom`
(the multiple-`from` query form) now pass and are no longer `[Ignore]`d.

**Resolved — the three URI-equality tests that failed on the .NET 10 runtime (ADR-0025 amendment):**
`UriRefTest.EqualsTest`, `ResourceTest.Equal` and `ResourceTest.ResourceConstructorTest` passed on
net8.0 but failed when the same assembly was rolled forward onto .NET 10, where a URI with a fragment
compared *equal* to the same URI without one. This was **not** a test-runner artifact and was **not**
unreachable, as this note previously claimed: .NET 10 added `IEquatable<Uri>` to `System.Uri`, and
`EqualityComparer<T>.Default` prefers it over the `object` overload, so it bypassed `UriRef.Equals`
entirely. `Trinity` targets netstandard2.0, so any consumer *running* on .NET 10 got fragment-blind
identity without recompiling anything. `UriRef` now implements `IEquatable<Uri>` and declares
`operator ==`/`!=`. The suite is run under `DOTNET_ROLL_FORWARD=LatestPatch|Major|LatestMajor` —
.NET 8, 9 and 10 — because passing on one runtime is what let this hide.

**Resolved by fixing the `DateTime` deserializer (ADR-0026):**
`CanSelectDateTimeWithBinaryExpression` — a stored UTC `DateTime` read back one hour off in UTC+1
because `DateTime.TryParse` with default styles shifts a `…Z` value into the local zone. Now parsed
with `DateTimeStyles.RoundtripKind` + `InvariantCulture`. It was neither a net8 nor a dotNetRDF 3.x
behaviour change — it reproduced identically on both engine versions.

The former config cases (`DotNetRDFStoreTest.LoadOntologiesTest`, `LegacyConfigurationTest`) were
**deleted**, not ignored, when the configuration subsystem was retired (ADR-0011).

Update (Milestone 2 done): `Trinity.Tests` is now fully driven by the Roslyn source generator
(`Trinity.Generator`) — every mapped model class is `partial` — so the whole suite passes
cross-platform with **no** IL weaving. The cilg post-build weave, the `[Category("Weaver")]`
split, and the `-p:WeaveTests=false` harness have been removed.
