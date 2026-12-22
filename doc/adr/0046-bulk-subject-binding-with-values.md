# 0046. Bulk subject binding uses VALUES, never an equality chain

Date: 2026-09-22

## Status
Accepted (2.0).

## Context

`IModel.GetResources(IEnumerable<Uri>, Type, ITransaction)` is the bulk lazy-load query. It is the
sole production caller of the mapped-property dereference path (`ResourceCache.LoadCachedValues`),
which means it sits under **every** read of a mapped collection or resource reference — and under
every write of one too, because `Add`/`Remove`/`Link` read the collection before mutating it.

Three implementations of that one overload existed. Two of them, `Model` and `ModelGroup`, built the
subject constraint as a chain of equalities:

```sparql
SELECT ?s ?p ?o WHERE { ?s ?p ?o. FILTER(?s = <a>||?s = <b>||…) }
```

A consumer on `2.0.0-rc.3` reached a mapped `List<T>` of 158 elements and every read and write of it
failed against their Virtuoso with:

```
SP031: The nesting depth of subexpressions exceed limits of SPARQL compiler
```

Virtuoso parses `a || b || c || …` as nested binary pairs, and its SPARQL compiler caps how deep it
will walk that tree. The third implementation, `LayeredModel` (ADR-0041), already used `VALUES` and
was unaffected — the divergence is what let the defect survive.

### Measured, through the real store path

Against `openlink/virtuoso-opensource-7`, seeded with 2000 subjects, issued through
`VirtuosoStore.ExecuteQuery` (the ADO path a consumer actually hits), not the HTTP endpoint:

| subjects | equality chain | `VALUES` |
|---|---|---|
| 157 | OK, 33 ms | OK, 13 ms |
| 158 | OK, 34 ms | OK, 10 ms |
| 300 | OK, 132 ms | OK, 28 ms |
| 1000 | OK, 957 ms | OK, 83 ms |
| 2000 | **SP031** | OK, 170 ms |

Bisected thresholds, identical on **7.2.12 and 7.2.14**:

| shape | last size that compiles | failure past it |
|---|---|---|
| equality chain | **1024** | `SP031: SPARQL: Internal error: sparp_gp_trav_int(): stack overflow` |
| `VALUES` | **4094** | `SP030: Too many arguments for standard built-in function` |

Two things this measurement settled that the bug report could not:

- **The threshold is a property of the server build, not a universal constant.** The reported 157/158
  did not reproduce here; on both these builds the chain compiles 1024 subjects. It is also **not**
  a tunable: setting `ThreadStackSize = 60000` moved it not at all, despite the error naming a stack
  overflow. So there is no "safe" chunk size for the chain that can be justified — only removing the
  shape is defensible.
- **The `VALUES` ceiling is an argument count, not a query-text length.** 4094 subjects is 172 KB of
  query text and compiles; 4095 does not, and the error names built-in function arguments. Chunking
  therefore has to count subjects, and no amount of shortening the IRIs would buy headroom.

Independently, ADR-0041 had already measured the planner cost of the `FILTER` form at **15x**
(in-memory) and **38x** (GraphDB) against `VALUES`, because the filter gets pushed into a `UNION`
containing an anti-join. The same shape was therefore both slower everywhere and unusable past a
threshold on Virtuoso.

## Decision

**Subjects are bound with `VALUES`, emitted before the pattern they constrain, by one shared helper.**

```sparql
SELECT ?s ?p ?o WHERE { VALUES ?s { <a> <b> … } ?s ?p ?o. }
```

`LayeredModelSparql.BindSubjects` was promoted to `SparqlSerializer.GenerateSubjectBinding` and the
original deleted — **no forwarder**, because a forwarder is how a fourth copy starts. `Model`,
`ModelGroup` and `LayeredModel` now share it.

**One implementation, not three.** `BulkResourceReader` holds the loop; each model supplies the query
its binding goes into, how to execute it, and the flags to stamp. This is not tidiness: the first cut
of this ADR shipped the fix in `Model` and `ModelGroup` and left `LayeredModel` calling the unbatched
binder, so a mapped collection read through a layered view still issued one unbounded block. Three
copies is what the ADR set out to remove, and leaving the third behind is exactly how the original
defect survived. Making the unbatched helper `private` is what surfaced it — the compiler named the
one remaining caller.

**Why not just raise the chunk size of the chain.** Because the chain's limit is a compile-time
constant of the server build that this code cannot see, and a consumer already observed it at 157
where these builds sit at 1024. Any chunk size picked here would be a guess about someone else's
server. `VALUES` moves the constraint from the expression tree, where the limit is, into the data
block, where it is 4x larger and better characterised.

### The projection shape is load-bearing, not cosmetic

`ISparqlQuery.ProvidesStatements()` is a token-level heuristic (`SparqlQueryPreprocessor`), not a
parse: it latches only when a pattern terminator is reached while exactly three global-scope
variables are in scope **in the projection's order**. If it returns false, resource materialization
refuses the query outright with `ArgumentException: The given query cannot be resolved into
statements.` — a failure that does not look like a query problem at all.

The emitted shape survives it, for reasons worth writing down:

- `VALUES ?s` reuses `?s`, and `GlobalScopeVariables` is deduplicated, so the count stays 3.
- The `VALUES` block's own `{`/`}` clear the in-scope accumulator, so its leading `?s` cannot
  pollute the comparison against the projection.
- The **trailing `.`** after `?s ?p ?o` is required. At the closing `}` of the `WHERE`,
  `_parseVariables &= _nestingLevel > 0` turns the comparison off *before* it runs, so a pattern
  with no terminator never latches. `SparqlSerializerTest.DroppingTheTrailingDotWouldBreakMaterialization`
  pins this in both directions.

### Batching at 1000 subjects per query

`VALUES` is not unbounded, so `GenerateSubjectBindings` splits the subjects into blocks of 1000 and
the caller issues one query per block. 1000 keeps a 4x margin under the measured 4094 — margin that
matters precisely because the ceiling belongs to the server build rather than to this code — and it
is where the advantage has already saturated (83 ms at 1000, against the chain's 957 ms).

Partitioning **by subject** is what makes this safe without merge logic: every triple of a given
resource stays inside one batch, so the results concatenate.

### Blank nodes are skipped, not serialized

There is no SPARQL query shape that addresses a blank node **label**. A label is not a legal
`DataBlockValue` (`iri | RDFLiteral | NumericLiteral | BooleanLiteral | 'UNDEF'`), it is not legal in
a `FILTER` expression either, and where it *is* legal it means a fresh existential variable rather
than a reference.

**Two questions that look like one.** *Is this a blank node* and *how is it spelled* have different
answers, and conflating them is a defect in both directions:

| | `_:b0` | Virtuoso's `nodeID://b10000` |
|---|---|---|
| `IsBlankId()` — is it a blank node | `true` | **`true`** (the flag is set) |
| `IsBlankNodeLabel()` — is it spelled as a label | `true` | **`false`**, it is an absolute IRI |
| serialized as | `_:b0`, bare | `<nodeID://b10000>`, **bracketed** |
| usable as a query subject | no | **no** — see below |

**Serialization decides on the spelling.** Deciding it on the flag emits Virtuoso's identifiers bare,
which breaks writing them at all; that regression was introduced and caught here by the Virtuoso
suite, while the in-memory store — whose blank ids really are `_:` labels — showed nothing. ADR-0043's
lesson again: a second backend finds what the first hides.

**Naming, because this was got wrong while writing about it.** An earlier version of this table
labelled the second row *"can I write it"* and then filled it with the negation of what the method
returns. `IsBlankId` and `IsBlankNodeLabel` both name *facts about the node*, so at a guard they read
as interchangeable flavours of "is it blank?" and the reader has to remember which. The predicate a
guard should call is therefore named for the **decision** — `CanBeQuerySubject()` — so
`if (!uri.CanBeQuerySubject()) throw` reads as what it enforces, and a guard asking the other question
looks wrong rather than merely being wrong. `IsBlankNodeLabel()` stays as the internal lexical
primitive that serialization uses.

Which answer you get is decided by the **static type of the receiver**: a `Uri` binds to the
extensions, a `UriRef` also has the narrow `IsBlankId` property. Neither is invocable at the other's
type, so there is no silent slip — but changing a local's declared type, or adding an `as UriRef` for
an unrelated reason, flips the question with no diagnostic.

**Blank nodes are refused as query subjects on every store, and that is a contract, not a spelling
limitation.** It is tempting to allow the ones that look addressable, since Virtuoso's are absolute
IRIs and `ContainsResource` does find them — it puts the identifier straight into a triple pattern,
where Virtuoso resolves it back to the blank node. But `GetResource` binds the subject, and a bound
IRI term never matches a blank-node subject however it is spelled. Allowing them would buy a
capability that half works on one backend (`ContainsResource` yes, `GetResource` not found) and does
not exist on the others. `GetResourceWithBlankIdTest` and its two neighbours have always asserted the
uniform refusal; `AStoreMintedBlankIdentifierIsStillRefusedAsAQuerySubject` now asserts it against an
identifier the *store* minted, which is the only case that distinguishes the two predicates — and it
does so only on Virtuoso.

**The guard is shared, because the contract was written down as uniform while it was not.**
`Model` and `LayeredModel` carried a copy each; `ModelGroup` carried none, on any of its three
single-resource accessors. Its `ContainsResource` interpolates the identifier into a triple pattern,
so a bare `_:b0` arrived there not as a reference but as a **fresh existential variable** — matching
any subject with any property, and answering `true` for any non-empty group. A silently wrong answer,
which is worse than the half-working capability this contract exists to refuse, and it had been there
since the method was written. `QuerySubject.Require` is now the single guard, for the same reason
`BulkResourceReader` is the single loop: this is the third time a rule stated once has been
implemented twice.

### Bind versus interpolate, which is the invariant underneath all of this

The rule is not read versus write. **A bound term fails closed; an interpolated label fails open.**

| shape | a blank label there | outcome |
|---|---|---|
| bound (`VALUES`, `@subject`) | an IRI term that matches no blank node | **nothing** comes back |
| interpolated into a pattern | an existential variable | matches **everything** |

That is the same distinction that separated `ContainsResource` from `GetResource` two rounds earlier —
one put the identifier in pattern position and answered `true` for any non-empty model, the other
bound it and found nothing — which is some evidence it is the real invariant rather than a local
rationalization. It also decides where a guard is load-bearing:

- `Model.DeleteResource` **binds**, and the store refuses a blank node in a `DELETE` template outright
  (ADR-0039's open quarantine). It fails loudly and changes nothing, so it is deliberately left
  unguarded: there is no silently-wrong outcome to prevent, and guarding at the model layer would
  foreclose ADR-0039's fix at the wrong layer — the blocker is the store's template, not the caller's
  argument. `ModelGroup.DeleteResource` throws `NotSupportedException`, being read-only.
- `LayeredModel.DeleteResource` **interpolates**, and is therefore guarded. Issued on its own,
  `INSERT { GRAPH removals { _:0 ?p ?o } } WHERE { GRAPH baseline { _:0 ?p ?o } }` stages the entire
  baseline for removal, without error, on the in-memory store and on Virtuoso alike (measured). The
  four operations it sits in happen to mask that today, and *how* they do it is the reason not to rely
  on it: dotNetRDF refuses to **construct** the `DELETE` command, so the parse of the whole joined
  script fails and the `INSERT` never runs. Nothing rolled back, because nothing started — the
  protection is not even in the same phase as the damage. Reordering the operations, splitting them
  across two `ExecuteNonQuery` calls, or changing the un-staging to a shape dotNetRDF will construct
  each unmask it. Virtuoso does not offer even that: with the guard removed it reports **no error at
  all**. Its test therefore asserts what was *staged* before asserting that the call threw — the only
  ordering that survives both backends.

**And the fourth time was the list of where to call it.** Sharing the implementation left the
*enumeration* of call sites duplicated by hand — twelve in the product, nine listed literally in the
test — with nothing connecting the two. The sweep was green while `GetResource(Uri, Type)` went
unguarded on all three models: it reaches the guard only by reflectively invoking `GetResource<T>`, so
what a caller saw was a `TargetInvocationException` rather than the `ArgumentException` every sibling
accessor justifies. A hand-maintained list cannot detect its own omission.

So the sweep **discovers** its subjects: it reflects over `IModel`, asserts every method whose first
parameter is a `Uri`, and subtracts an explicit exclusion list with a reason per entry —
`CreateResource` (a blank identifier is how a blank node is created), `DeleteResource` (a write path;
refusing there would prevent deleting a blank node, which is a separate decision), and `Read` (the
`Uri` is a document location, not a resource identifier). A method added to the interface is asserted
**by default** and fails until it is guarded or excluded deliberately. The test unwraps exactly one
layer of `TargetInvocationException` — the one its own reflective call adds — so an accessor that
reaches the guard only transitively still fails, which is how this gap was found.

**If addressing blank nodes ever becomes a wanted capability**, it belongs behind a store-capability
flag ([0022](0022-store-capabilities-and-istore-extension.md)) and it needs *both* predicates, not a
loosened guard. `ModelGroup.ContainsResource` is instructive here precisely because it was accidentally
the naive version: putting the identifier in a bare pattern position is the shape that would address a
blank node — but only for `nodeID://`, and only on Virtuoso, while for a `_:` label the same shape
silently matches everything. So the capability would have to be store-gated *and* keyed on the
spelling: the same two-predicate split as serialization, one layer up. A guard that merely stopped
refusing would reinstate the wrong answer this ADR removed.

**The rule, applied in one place and stated once:** *asking for one blank node by identity is an
error; a blank node among many is skipped.* The single-resource reads (`GetResource`,
`ContainsResource`, the write paths) refuse it, because the caller named exactly that resource and
returning nothing would answer a different question. The bulk read skips it, because refusing loses
every addressable subject with it — and on the lazy-load path that makes one blank member of a mapped
collection hide the whole collection.

The old code interpolated it as `<_:0>` — an invalid *relative IRI reference* — which took the whole
query down, including every addressable subject in it. That was the recorded cause of the
long-quarantined `ResourceWriteSemanticsTest.CanRemoveBlankNodeValuedLink`
(`RdfParseException: "Cannot resolve a Relative URI Reference since there is no in-scope Base URI"`).

`GenerateSubjectBindings` skips them. `ResourceCache.LoadCachedValues` then materializes whatever did
not come back as an unresolved resource, so a blank-node-valued link still appears in its mapped
collection, with its identity, without its properties.

**This fixed the read half of that quarantined test and not the write half**, exactly as
`doc/known-test-failures.md` predicted it would. The read is now covered by
`ResourceWriteSemanticsTest.CanReadBlankNodeValuedLink`; the removal still fails, one layer further
in, with `SparqlUpdateException: "Cannot create a DELETE command where any of the Triple Patterns
are not constructable triple patterns (Blank Node Variables are not permitted)"`. That is a
write-semantics defect (ADR-0039) and stays quarantined under its own, now accurate, reason.

### Three adjacent defects in the same two methods

Fixed here because they live in the code being replaced:

| Where | Defect |
|---|---|
| `Model.cs` | Empty or null `uris` skipped the `FILTER` entirely, leaving `SELECT ?s ?p ?o WHERE { ?s ?p ?o. }` — **the whole model**, materialized as resources |
| `ModelGroup.cs` | No guard at all: empty `uris` emitted `FILTER ( )` (a syntax error), null threw `NullReferenceException` out of `string.Join` |
| both | `$"?s = <{s}>"` interpolates `Uri.ToString()`, which **unescapes percent-encoding**. `SparqlSerializer.SerializeUri` uses `OriginalString` deliberately. See below for what this actually cost |
| `Model.cs` | `uris` was enumerated twice (`.Count()`, then the projection) |
| `Model.cs` | A **dangling `if`**: `if (type.IsAssignableFrom(r.GetType()))` guarded only `r.IsNew = false;`, while `IsSynchronized` and `SetModel` ran unconditionally |
| `Model.cs` | No null guard, where `ModelGroup` and `LayeredModel.Materialize` both skip the nulls a missing `rdf:type` produces |

The dangling `if` was **removed rather than braced**, on evidence rather than taste: git shows it was
born unbraced in `64de7f2` (2020) when the method called the *untyped* `result.GetResources()`, and
was made vestigial two days later in `5b162fa` when that became `result.GetResources(type)`.
`MappingDiscovery.GetMatchingTypes` filters candidates with `type.IsAssignableFrom(...)` and the
fallback is `Activator.CreateInstance(type, uri)`, so the condition is now unconditionally true.

### What `Uri.ToString()` actually cost, measured

`Uri.ToString()` returns the *display* form, which unescapes percent-encoding; `OriginalString` and
`AbsoluteUri` do not. Swept across encodings against the in-memory store, comparing the old
interpolation with the new serialization:

| encoding | `ToString()` yields | old query | new query |
|---|---|---|---|
| `%20` | `a b` | **`RdfParseException`** | correct |
| `%3E` | `a>b` | **`RdfParseException`** | correct |
| `%22` `%3C` `%7B` `%7D` `%7C` `%5E` | `a"b`, `a<b`, … | correct | correct |
| `%23` `%2F` `%3F` `%5C` | left escaped | correct | correct |
| `%C3%A9` | `aéb` | correct | correct |

So the cost is **narrower and sharper** than "a resource is silently not found": it bites only where
the unescaped character is one SPARQL forbids inside an `IRIREF`, and then it is a **parse error that
takes the whole query down** — every other subject in the same batch with it. A space is the case a
consumer would plausibly hit. dotNetRDF re-normalizes the rest, so those worked by luck, and
`.NET` leaves reserved delimiters like `%23` escaped, so a `%23` could never have been misread as a
fragment separator.

### An IRI that cannot be written verbatim is refused, not rewritten

`OriginalString` preserves an *encoded* IRI but never escapes a *raw* one, so
`new UriRef("http://example.org/a b")` still produces a query that cannot parse. The obvious cure —
serialize from `AbsoluteUri`, which escapes — is **refused**, and the reason is worth writing down
because it looks like a free win:

`AbsoluteUri` normalizes host casing, default ports, dot-segments and percent-encoding case. Trinity
compares and hashes resources on the **ordinal** `OriginalString` (`Resource.Equals`/`GetHashCode`),
the LINQ provider joins two result sets on it (`SparqlQueryProvider.RestoreMultiplicity`), and
`XsdTypeMapper` records that Virtuoso specifically cannot take the lower-cased host .NET produces. A
normalized spelling would therefore break mapped-collection dedup and silently drop LINQ rows — a
wrong answer traded for a parse error. `SparqlQueryWriter.WriteIri` had already made this call on the
read path; this keeps the two sides in step.

So `SerializeUri` **refuses** an `OriginalString` containing a character the `IRIREF` grammar forbids,
naming the identifier and saying to percent-encode it. The caller could never have used such an IRI;
they now find out where the mistake is instead of inside an unrelated batch.

`SerializesVerbatimAndNeverNormalizes` pins this in the other direction, and is the guard that did not
exist: nothing would have failed if `SerializeUri` had quietly adopted `AbsoluteUri`.

### A blank node label is not an IRI, and some positions accept only an IRI

`SerializeUri` emits a label bare, which is valid only where an RDF term is expected. `PREFIX`
declarations, datatype IRIs and dataset clauses demand an `IRIREF`, so those use `SerializeIriRef`,
which always brackets and refuses a label outright. Routing them through `SerializeUri` — as an
earlier pass did — imports its bare-label branch into positions where a bare token cannot parse.

Because the cost is a parse error rather than a silent miss, the codebase was audited for the same
shape — any `Uri` reaching SPARQL text without going through `SerializeUri`. **Three more sites had
it**, each now fixed and each guarded by a test that was verified to fail when the fix is reverted:

| Site | What it emits | Reach |
|---|---|---|
| `Model.GetResources<T>(bool, ITransaction)` | `?s a <{type.Uri}>` from `[RdfClass]` | every type-constrained read |
| `SparqlPreprocessor.AddPrefix` | `{prefix}: <{uri}>` from a registered namespace | **every query that declares a prefix** (0024) |
| `SparqlSerializer.SerializeTypedLiteral` | `'{v}'^^<{typeUri}>` | every typed literal written |

Confirmed clean, and worth naming so the audit is not repeated: `SparqlQuery.Bind` routes through
`SerializeValue` → `SerializeUri`; the LINQ writer (`SparqlQueryWriter`) uses `OriginalString`
directly; `StoreBase` and the Virtuoso update paths use `OriginalString`; and Virtuoso's
`UnmarshalUri` uses `AbsoluteUri`, which — unlike `ToString()` — preserves escaping.

**This is not the .NET 10 `Uri` problem of [0025](0025-resource-identity-uriref-blanknodes.md)**, and
the distinction matters when diagnosing: that one is `EqualityComparer<T>.Default` preferring the
`IEquatable<Uri>` that .NET 10 added, which bypasses `UriRef.Equals` and makes *identity* in a
`HashSet`/`Dictionary` fragment-blind. This one is `ToString()` on the *serialization* path, it is
identical on .NET 8 and .NET 10, and it has been there since 2020. They are the same *family* —
`System.Uri` applying web-URI equivalences (escaping, fragments) that RDF treats as significant;
`Uri("a%20b").Equals(Uri("a b"))` is `true` on every runtime — but they are different members,
different symptoms and different fixes.

### The subjects are materialized once, and that is a correctness requirement

`ResourceCache.LoadCachedValues` passes its **live** `HashSet<UriRef>` as `uris` and removes from it
while consuming the result. That was safe only by accident — the old iterator drained `uris` on the
first `MoveNext()`, before the first `yield`. Batching re-enumerates, so the set is now copied in an
eager wrapper before any query runs. Without that, batch 2 would throw
`InvalidOperationException: Collection was modified`.

## Consequences

- The ceiling on a mapped collection goes from a server-dependent threshold — 1024 on these builds,
  157 on the consumer's — to **no practical ceiling**, since batching is transparent.
- Reads get faster at every size, not just large ones: 28 ms against 132 ms at 300 subjects, 83 ms
  against 957 ms at 1000.
- Argument validation is now **eager** rather than deferred to the first `MoveNext()`, matching
  `LayeredModel`. A caller that built the enumerable and never enumerated it would previously not
  have seen the `ArgumentException` for a non-`IResource` type.
- Test counts: in-memory `793 / 0 / 3 = 796`, Virtuoso `321 / 0 / 1 = 322` (was `303 / 0 / 1`),
  GraphDB `332 / 0 / 1`, Fuseki `334 / 0 / 1`.
- **A bulk read is no longer atomic**, and that is a real consequence of batching rather than an
  oversight. If a later batch fails, the earlier ones are already in the mapped collection. The
  exception does reach the caller, and the load is self-healing — the cache entry survives, so the
  next read re-queries only what is missing and `AddToMapping` dedupes — but a caller who catches the
  exception and carries on would otherwise see a silently short collection. `Resource.IsPartiallyLoaded`
  is how they can tell. Only list mappings larger than one batch can be affected; a scalar reference
  holds at most one subject.

### What the guard actually is

Neither a 300-member round-trip **nor** the 2000-subject store test guards the shape, and both were
verified not to. The 300-member one passes against a stock Virtuoso because 300 is far under the
chain's 1024. The 2000-subject one passes because **batching hides it**: 2000 subjects at 1000 per
batch are two queries of 1000 terms each, and a 1000-term chain still compiles. The first "break the
fix on purpose" pass missed this because it removed the batching along with the shape, and so tested
a different regression than the one the test advertised.

The guard is `BulkResourceQueryShapeTest`, which captures the SPARQL each model actually emits through
a decorating `IStore` and asserts it contains `VALUES ?s` and no `||`. It pins the **call site**, which
is the thing that was wrong in the first place — the helper's own output was already pinned by
exact-text assertions, and a model that stops calling the helper is invisible to those. Reverting the
shape while keeping the batching now fails five of its six cases.

`GetResourcesByUriCompilesBeyondTheEqualityChainLimit` stays, with its claim corrected: it proves a
subject set larger than one batch round-trips against a real server, which is worth having, and is
deliberately cheap because the subjects need not exist.

dotNetRDF has no nesting limit, so the in-memory run of any of these proves only that the round-trip
is correct. **The Virtuoso suite is the guard**, which is the same lesson as ADR-0043: a defect the
other backends hide is found by covering one more.

## Amendment (2026-12-20): one subject is bound the same way

The decision covered the bulk reads. `Model.GetResource(uri)` and both `ModelGroup.GetResource` overloads still
read one resource with `?s ?p ?o . FILTER (?s = <u>)`. That answered correctly everywhere and was fast in
memory, on Fuseki and on GraphDB. Oxigraph does not turn the equality into a bound term, though, so it read
every triple of the graph, or of every member, to find one resource (#66). The three reads now send the bulk
read's own query through a one-subject overload of `SparqlSerializer.GenerateResourceQuery`: `VALUES ?s { <u> }`
before `?s ?p ?o .`, `SELECT DISTINCT` for a group, and a plain `SELECT` for a model, as the bulk read has it,
since one graph holds each triple once.

Measured per resource, median in ms, before → after, with `PointReadBenchmarks` (untyped `GetResource` on a
model) and `ModelGroupPointReadBenchmarks` (a group of 1 and of 16 members holding the same resources):

| Backend | Resources | `Model.GetResource(uri)` | Group of 1, untyped | Group of 16, untyped | Group of 16, typed |
|---|---|---|---|---|---|
| Oxigraph 0.5.14 | 1,000 | 18.6 → 0.36 | 1.61 → 0.68 | 1.78 → 0.69 | 1.90 → 0.68 |
| Oxigraph 0.5.14 | 100,000 | 99.4 → 0.34 | 104.2 → 0.62 | 102.8 → 0.75 | 102.0 → 0.82 |
| Fuseki 5.1.0 | 1,000 | 2.73 → 3.38 | 3.92 → 3.95 | 3.09 → 3.54 | 3.97 → 3.93 |
| Fuseki 5.1.0 | 100,000 | 3.55 → 3.45 | 2.74 → 3.21 | 2.95 → 3.26 | 3.05 → 3.32 |
| Virtuoso 7.2.14 | 1,000 | 0.65 → 0.64 | 0.83 → 0.97 | 0.95 → 1.03 | 0.95 → 1.06 |
| Virtuoso 7.2.14 | 100,000 | 0.66 → 0.65 | 0.77 → 0.91 | 0.95 → 1.03 | 0.92 → 1.02 |
| In memory | 1,000 | 0.15 → 0.19 | not run | not run | not run |
| In memory | 100,000 | 0.14 → 0.14 | not run | not run | not run |

The reads are flat on Oxigraph now, about as fast as the typed read of the same resource, which never used the
filter (0.34 ms on a model, 0.59 to 0.64 ms through the union model). Fuseki and Virtuoso were
flat before and stay within the run-to-run spread: on Virtuoso the group rows are up to 0.15 ms slower, and so is
the typed read through the union model, whose query did not change. Each read allocates no more than before, and a
group of 16 about 13 KB less. The in-memory group rows are not run: a group read there took 0.8 s for two members
at 100,000 triples with the old binding (`LayeredReadBenchmarks`).

Before the change, a model read on Oxigraph took 18.6 ms at 1,000 resources while a group of the same size took
1.6 ms. The point-read class runs after the two group classes in the same store, so the old shape's cost
probably followed what the store held rather than the size of the model. That was not investigated further,
because the new shape is flat either way.

`PointReadQueryShapeTest` is the guard. It captures the query for each of the three reads and asserts
`VALUES ?s` ahead of the pattern and no `FILTER`, and it sweeps every `IModel.GetResource(Uri, …)` overload of
the three models for a `FILTER`-bound subject, so an overload added later is covered without being listed.
A model's typed `GetResource<T>` was never affected: it reads through the store's own describe query.

## Related
- [0023](0023-lazy-loading-via-resourcecache.md) — the lazy-load path this query serves
- [0025](0025-resource-identity-uriref-blanknodes.md) — blank-node identity, and why a label is not a reference
- [0039](0039-resource-write-semantics.md) — the delta write whose blank-node half stays quarantined
- [0041](0041-layered-read-views.md) — where `VALUES` was already the rule, and the 15x / 38x planner numbers
- [0043](0043-fuseki-store-revival.md) — covering one more backend is what finds these
