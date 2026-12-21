# 0051. A LINQ equality on a mapped string looks the resource up by value

Date: 2026-10-01

## Status
Accepted

## Context
`AsQueryable<T>().Where(p => p.FirstName == name)` binds the member to a variable and compares it in a
`FILTER`, as `LANG(?v) = ""` and `STR(?v) = "…"` (ADR-0048, #52). Every row of the property has to be
read to evaluate that filter, so the lookup's cost grew with the model (#64): at 100k resources, 28.5 ms
on Virtuoso and 746 ms in memory per lookup (the first row of the table below), against 0.2–1.3 ms for
the same lookup with the literal bound in the pattern. Called once per resource, a lookup like that
makes a loop quadratic.

#64 asked for a fix that keeps the filter's answers, and proposed
`VALUES ?v { "x" "x"^^xsd:string }`. Measuring that proposal and its alternatives on all five backends
showed that no single form is right everywhere, for two reasons nobody had written down:

- **The four RDF 1.1 stores** (in-memory, Oxigraph, Fuseki, GraphDB) treat `"x"` and
  `"x"^^xsd:string` as one term. Anything naming both spellings matches the same triple twice and
  returns every row twice, and a duplicated row is a doubled value in a mapped collection.
- **Virtuoso stores an untagged string in one of two forms, depending on how it was written.**
  `Commit()`, `INSERT DATA` and an updating `Read` store a term only the plain constant matches. A
  replacing `Read` (the vendored manager's `SaveGraph`) stores one only the `xsd:string` constant
  matches, even when the Turtle wrote it plain. A one-row `VALUES` matched neither form there. A
  test seeded only through Turtle sees just one of the two, which is how the first version of this
  fix passed the Virtuoso suite and returned nothing in the benchmark.

Measured at 100k resources with a probe that sent each shape as raw SPARQL, with data in all three
Virtuoso spellings and a unique value (median time per lookup; ✗ = wrong answer). These are the figures
this ADR quotes unless it says otherwise:

| Shape | Virtuoso | in memory | Oxigraph | Fuseki | GraphDB |
|---|---|---|---|---|---|
| `FILTER` alone (before) | 28.5 ms | 746 ms | 214 ms | 94 ms | 130 ms |
| `?s p "x"` | ✗ misses half | 0.7 ms | 2.4 ms | 8.9 ms | 3.7 ms |
| `VALUES ?v { "x"^^xsd:string }` | ✗ none | 0.5 ms | 0.6 ms | 6.3 ms | 3.2 ms |
| `VALUES ?v { "x" "x"^^xsd:string }` | 1.0 ms | ✗ dup | ✗ dup | ✗ dup | ✗ dup |
| the same, guarded against duplicates | 65–148 ms | 1.0–1.4 ms | 0.6–181 ms | 6–68 ms | 5–7 ms |
| `UNION` + `FILTER NOT EXISTS` | 2.1 ms | 0.7 ms | 217 ms | 9.4 ms | 5.1 ms |
| **`DISTINCT` sub-select over a `UNION`** | **1.6 ms** | **0.7 ms** | **153 ms** | **7.1 ms** | **5.1 ms** |

## Decision
For every `member == "constant"` that a root predicate requires (reached through `&&` only, not under
`||` or `!`), on a direct mapped `string` member of the selected resource, the translator adds in
front of the selection:

```sparql
{ SELECT DISTINCT ?s WHERE { { ?s <p> "x" . } UNION { ?s <p> "x"^^xsd:string . } } }
```

The member's binding and both filters stay exactly as they were. Both spellings make Virtuoso right;
`DISTINCT ?s` keeps the RDF 1.1 stores from doubling every row. Projecting only `?s` leaves the
member's variable alone, so the lookup holds however that variable ends up bound, an `OPTIONAL`
introduced by a disjunct included: the conjunct is required of every row, so one of these triples is
too. It leads the group, ahead of the type constraints, because an engine that joins in written order
would otherwise start from every resource of the type. The type constraints bind `?s` too, so the
position does not change the answer, and the lookup is added only when there are type constraints.

`Where`, `Any`, `Count`, `First`, `Last` and `Single` all take their predicate through one
`AddRootPredicate`, so every one of them gets the lookup.

## Consequences
- **A lookup of a unique value no longer grows with the model on four backends.** From the table:
  Virtuoso 28.5 → 1.6 ms, in memory 746 → 0.7 ms, Fuseki 94 → 7.1 ms, GraphDB 130 → 5.1 ms. Through the
  mapper (`PointReadBenchmarks.LinqPoint`, which materializes the resource too) a Virtuoso lookup is
  2.5 ms at both 1k and 100k, and an in-memory one 1.5 ms and 1.0 ms.
- **A lookup of a common value can get slower.** A sub-select is evaluated before it is joined, so the
  lookup costs one row per resource holding the value, whatever the outer query needs. That swaps a
  cost that grew with the model for one that grows with the number of matches: a large win for a unique
  value, and a loss where the old plan could stop at the first match. `Any`, `First` and `Take` can no
  longer do that, and `Count` pays to join the whole set. Measured in the review of #74 with 100k
  `PersonContact`s, half of them holding the value, median ms with the lookup off → on:

  | | point read (unique) | `Take(10)` | `Any` | `First` | `Count` |
  |---|---|---|---|---|---|
  | in memory | 646 → 1.1 | 747 → 902 | 0.7 → 714 | 709 → 789 | 660 → 781 |
  | Oxigraph | 134 → 133 | 50 → 98 | 0.6 → 154 | 32 → 75 | 141 → 205 |
  | GraphDB | 93 → 5.8 | 5.8 → 8.9 | 2.9 → 4.2 | 3.6 → 4.8 | 135 → 233 |
  | Fuseki | 337 → 8.1 | 10.8 → 10.3 | 6.7 → 7.3 | 6.9 → 7.3 | 229 → 252 |
  | Virtuoso | 34.8 → 0.8 | 1.4 → 1.6 | 1.0 → 1.1 | 1.6 → 1.4 | 71.7 → 52.5 |

  Virtuoso does not regress, because it pushes the join down. In memory, `Any` over a common value goes
  from constant time to O(matches), about 1000× at 100k. `LinqSelectivityBenchmarks` keeps this side
  measured.

  The lookup is kept for every predicate anyway, on purpose. #64's case, a lookup called once per
  resource, is the common one, and so is `FirstOrDefault(p => p.Name == x)` as a point lookup.
  Skipping the lookup for `Any` or the limit-1 terminals would give up exactly those. And the new cost
  is bounded by the size of the answer rather than the model.
- **Oxigraph is not fixed, and loses on common values.** It pushes a binding into neither a sub-select
  nor a `UNION`, so a unique-value lookup does not improve (214 → 153 ms in the table, 134 → 133 ms in
  the review). Every query over a common value gets 1.5–250× slower. Every shape Oxigraph does answer
  from an index was wrong or slow on another backend. A fix there needs store-specific SPARQL, which the
  translator does not produce; #64 stays open for it.
- **Small Virtuoso models pay about 1 ms per lookup** for the sub-select: `LinqPoint` at 1k went from
  1.6 to 2.5 ms. The break-even is near 2k resources.
- **The answer narrows in one way.** The filter alone matched an untagged literal of any datatype
  with the right lexical form, `"5"^^xsd:int` for `== "5"`. The lookup matches only the plain and
  `xsd:string` spellings, which are the ones a mapped `string` reads; a mapped `string` does not
  convert an `xsd:int`, so such a row came back with the property unset anyway.
- Not covered: chained members (`p.Group.Name == "x"`), localized indexers, value types, and anything
  inside `||`, `!` or a nested scope. Those keep the filter alone.
- `Any(predicate)` made the first `ASK` with a sub-select Trinity ever generated, and the SPARQL
  preprocessor got two things wrong about that shape. It took the query form from the sub-select's
  `SELECT`, and it put the model's `FROM` before the sub-select's `WHERE`. Both are fixed for every
  caller, not only LINQ.

## Amendment (proposed, 2026-12-21): a store that holds one term per string gets the plain pattern

**This section is a proposal for review. No code implements it yet (#64).**

### Why
Oxigraph is still not fixed. Measured as raw SPARQL on 400k triples, Oxigraph 0.5.14 answers the sub-select in 86
ms and the same lookup with the literal in the pattern in 0.5 ms. Fuseki 6.3.0 answers the sub-select in 3.3 ms.

The sub-select exists for Virtuoso, which stores an untagged string in two forms (see Context). Every other store
in the suite follows RDF 1.1, where `"x"` is shorthand for `"x"^^xsd:string`: one term, so one pattern finds every
match, and in a single graph finds it once. The translator cannot tell the two kinds of store apart, so every store
pays for Virtuoso's.

Two throwaway probes measured the alternatives through the benchmark harness, as raw SPARQL beside the LINQ query.
They used 1,000 and 100,000 people with six or seven triples each, on Oxigraph 0.5.14, Fuseki 5.1.0 (the harness's
version), Virtuoso 7.2.14 and in memory; GraphDB was not measured. Each form is the text the translator emits today
with only the lookup swapped. Every form returned the expected rows on every store, except that the value-type
query emitted today fails on Oxigraph (#78).

**A value one resource holds**, median ms per query, 1k / 100k:

| Form | In memory | Oxigraph | Fuseki | Virtuoso |
|---|---|---|---|---|
| The sub-select (emitted today) | 1.08 / 1.06 | 1.63 / 53.3 | 4.41 / 4.62 | 1.40 / 1.41 |
| The literal in the pattern | 0.93 / 1.35 | 1.34 / 1.54 | 4.16 / 4.48 | 1.16 / 1.20 |
| `VALUES` of both spellings, in a sub-select | 0.94 / 1.03 | 1.68 / 56.4 | 4.64 / 4.72 | 1.30 / 1.44 |
| `VALUES` of both spellings, inline, `SELECT DISTINCT` | 1.13 / 1.28 | 1.25 / 1.48 | 4.63 / 4.62 | 1.40 / 1.54 |
| Through LINQ (the sub-select) | 1.58 / 1.80 | 2.57 / 61.9 | 5.16 / 5.34 | 2.07 / 2.26 |

**A value half the model holds**, at 100k. `Any` is an `ASK`, `First` already wraps the lookup in a `SELECT
DISTINCT ?s … LIMIT 1`, and `Count` counts `DISTINCT ?s`, so none of the three needs a `DISTINCT` for a lookup that
matches a subject twice.

`Any`:

| Form | In memory | Oxigraph | Fuseki | Virtuoso |
|---|---|---|---|---|
| The sub-select (emitted today) | 629 | 55.3 | 5.99 | 2.15 |
| The literal in the pattern | 0.90 | 1.07 | 4.95 | 2.14 |
| `VALUES` of both spellings, in a sub-select | 677 | 62.4 | 5.31 | 2.03 |
| `VALUES` of both spellings, inline | 861 | 1.03 | 4.83 | 1.94 |

`First`:

| Form | In memory | Oxigraph | Fuseki | Virtuoso |
|---|---|---|---|---|
| The sub-select (emitted today) | 695 | 55.8 | 4.71 | 2.02 |
| The literal in the pattern | 553 | 1.29 | 4.57 | 1.89 |
| `VALUES` of both spellings, in a sub-select | 790 | 56.2 | 4.60 | 2.11 |
| `VALUES` of both spellings, inline | 1,030 | 1.20 | 4.81 | 1.86 |

`Count`:

| Form | In memory | Oxigraph | Fuseki | Virtuoso |
|---|---|---|---|---|
| The sub-select (emitted today) | 606 | 193 | 300 | 48.1 |
| The literal in the pattern | 458 | 137 | 262 | 42.3 |
| `VALUES` of both spellings, in a sub-select | 715 | 190 | 308 | 45.6 |
| `VALUES` of both spellings, inline | 855 | 271 | 454 | 43.0 |

Three things follow:
- **On Oxigraph the sub-select itself is the cost.** `VALUES` inside it is as slow as the `UNION`, and both inline
  forms are fast for a point lookup, `Any` and `First`. Oxigraph does not pass bindings into a sub-select (see
  Consequences above).
- **No single form serves every store.** A `VALUES` block naming both spellings, inline, is correct everywhere and
  fast for one match. For the common value it costs more than today: in memory every terminal gets slower (`Any`
  629 → 861 ms), and `Count` gets slower on Oxigraph (193 → 271 ms) and Fuseki (300 → 454 ms). On a store holding
  one term per string it also produces every match twice, so a resource query would need `SELECT DISTINCT` over all
  its rows.
- **The literal in the pattern is as fast or faster in every cell but one**, but it is wrong on Virtuoso, where it
  misses the typed form. The exception is the in-memory point lookup at 100k (1.06 → 1.35 ms), which the first
  probe measured the other way round (1.08 → 0.97 ms). In memory it takes `Any` from 629 to 0.90 ms, which undoes
  the regression the Consequences above accepted (0.7 ms there with the lookup off, on other data).

### Proposed decision
1. **The store declares one fact**: whether a plain literal and its `xsd:string` twin are one term. `StoreBase`
   gets `protected internal virtual bool PlainLiteralsAreXsdStrings => false`. The in-memory store, Oxigraph,
   Fuseki and GraphDB override it with `true`; GraphDB follows RDF 1.1 like the others, and its store suite checks
   the answer. Virtuoso, `SparqlEndpointStore` (whose server is unknown) and any custom store keep `false`, so a
   store that declares nothing gets the sub-select, which is right everywhere.
2. **The translator gets it from the provider.** `SparqlQueryProvider` already holds its model. For a `Model` it
   reads the fact from the model's store and passes it to the `SparqlQueryTranslator` it creates. `LookupPattern`
   then emits `?s <p> "x" .` instead of the sub-select. Nothing else changes: the member's binding and both filters
   stay, and the lookup still leads the group.
3. **Only on a model.** A `ModelGroup` keeps the sub-select. A value present in several member graphs is a triple
   in each, which Oxigraph, GraphDB and Virtuoso return once per graph, and a LINQ resource query has no `DISTINCT`
   unless the caller asks for one. Inline, the lookup would multiply a resource's rows by that count, where the
   sub-select's `DISTINCT ?s` collapses them. A layered view keeps the sub-select as well: its queries are
   rewritten into the overlay, where neither form has been measured.
4. **No per-model switch.** On the stores that declare the fact, the lookup's measured cost is gone: no covered
   cell is slower than the sub-select beyond the spread between the two probes, and the common value costs about
   what the Consequences table above measured with the lookup off. Virtuoso never regressed. That leaves stores
   that declare nothing, which can declare the fact. Revisit if a measurement shows a cost the fact cannot remove.

### Why this does not reopen ADR-0022
The store-capabilities decision (ADR-0022) says Trinity has no capability model: it does not list, expose or
negotiate what a store supports, and callers must know their backend. This is none of those. Nothing is exposed:
the member is `protected internal`, and only the query generator in the core reads it. Nothing is negotiated: no
store can refuse a request because of it, and no caller sees a different answer, only a faster one. It is a fact
about how the store compares terms, declared by the adapter that already owns that store's other quirks, such as
Oxigraph's `Accept` header chosen by query form (ADR-0047) or Virtuoso's `DATA` block for times (ADR-0056). That is
the shape ADR-0022 chose: differences pushed down into each implementation.

The fact describes the data model, not the engine, and that is where it stops. The chained member below has a form
that is flat on Oxigraph and slower in memory; choosing it per store would need a fact about how each engine plans
a query, which is a capability model. Not proposed.

### Prior art
Object mappers with one shared query translator commonly ask the backend for declared facts:
- **LINQ to DB**: every data provider fills in `SqlProviderFlags`, booleans such as `IsDistinctOrderBySupported`
  that the shared SQL builder consults.
- **Hibernate ORM**: one `Dialect` subclass per database, which the shared translator asks, for instance
  `getLimitHandler()` for how a page is written.
- **EF Core**: a provider subclasses the shared `QuerySqlGenerator` and registers member and method translators for
  what its SQL spells differently.

In all three the caller sees one API, and the backend contributes facts or pieces to one translator. This proposal
is the smallest form of that: one boolean, read in one place.

### Consequences
- **Oxigraph is fixed** for the covered case. As raw SPARQL at 100k, a point lookup goes from 53.3 to 1.54 ms,
  `Any` and `First` over a common value from about 55 ms to 1.1 and 1.3 ms, and `Count` from 193 to 137 ms.
- **The in-memory store loses the common-value regression**: `Any` 629 → 0.90 ms, `First` 695 → 553 ms, `Count` 606
  → 458 ms. Fuseki's lookups get up to 1 ms faster, and its `Count` goes from 300 to 262 ms.
- **Virtuoso, groups, views and stores that declare nothing are unchanged.**
- **The answer is unchanged.** On a store holding one term per string the literal matches exactly what the
  sub-select's two branches matched, since they named one term.

### The cases left to the filter
What they cost on Fuseki 5.1.0 through LINQ at 100k: a chained member 1,226 ms, `||` on one member 989 ms, `||`
across two members 1,307 ms and a value type 802 ms, against 5.3 ms for the covered case. Raw SPARQL below, median
ms, 1k / 100k.

**A chained member** (`p.Friend.FirstName == "x"`), from the second probe:

| Form | In memory | Oxigraph | Fuseki | Virtuoso |
|---|---|---|---|---|
| The filter alone (emitted today) | 10.2 / 1,912 | 5.98 / 760 | 14.0 / 1,148 | 6.51 / 635 |
| The sub-select on the chain end | 1.21 / 1.55 | 3.44 / 273 | 5.92 / 5.42 | 1.55 / 1.54 |
| The literal in the pattern | 27.8 / 4,897 | 1.49 / 1.59 | 5.53 / 4.97 | 1.29 / 1.51 |
| `VALUES` of both spellings, in a sub-select | 1.17 / 1.16 | 3.67 / 275 | 5.56 / 5.47 | 1.31 / 1.58 |
| `VALUES` of both spellings, inline, `SELECT DISTINCT` | 4.23 / 793 | 1.46 / 1.77 | 5.59 / 5.18 | 1.25 / 1.50 |
| Through LINQ (the filter alone) | 11.0 / 1,737 | 7.63 / 761 | 17.3 / 1,226 | 7.48 / 636 |

The sub-select on the chain end (this ADR's form, projecting the chain end's variable instead of `?s`) is faster
than today on every store and needs no fact. It is not flat on Oxigraph: 273 ms at 100k, from 760. The literal in
the pattern is flat there but 2.6 times slower than today in memory, where only a sub-select is fast. Proposed: the
sub-select on every store, with Oxigraph's remaining cost recorded.

**`||` on one member** (`p.FirstName == a || p.FirstName == b`), from the first probe:

| Form | In memory | Oxigraph | Fuseki | Virtuoso |
|---|---|---|---|---|
| `OPTIONAL` and the filter (emitted today) | 36.3 / 4,096 | 5.55 / 439 | 13.8 / 1,003 | 5.86 / 472 |
| Required, the filter alone | 4.97 / 654 | 2.88 / 156 | 7.58 / 311 | 3.45 / 28.4 |
| Required, `VALUES` of the two literals | 1.22 / 1.17 | 1.46 / 1.39 | 4.58 / 5.55 | 1.21 / 1.27 |
| Through LINQ | 39.2 / 4,074 | 6.89 / 443 | 15.9 / 989 | 7.49 / 493 |

The member is bound `OPTIONAL` today because of the disjunction. A disjunction of equalities on one member with no
`null` constant is false when the member is unbound, though, so the binding can be required. With the fact, the
lookup becomes `VALUES ?k { a b }` on a store holding one term per string, and names both spellings of each
constant elsewhere. The probe measured only the first form, and only for values one resource holds; the common
value is unmeasured, and inline `VALUES` was the slow form for it in memory.

**`||` across two members**, from the first probe:

| Form | In memory | Oxigraph | Fuseki | Virtuoso |
|---|---|---|---|---|
| `OPTIONAL` and the filter (emitted today) | 38.4 / 4,396 | 7.13 / 556 | 17.0 / 1,254 | 9.96 / 819 |
| A `UNION` of the two patterns, `SELECT DISTINCT` | 1.51 / 1.56 | 3.47 / 185 | 4.91 / 5.41 | 1.70 / 1.39 |
| Through LINQ | 38.9 / 4,412 | 8.25 / 552 | 17.7 / 1,307 | 10.9 / 807 |

A `UNION` of the two patterns, measured inline with `SELECT DISTINCT`, would serve every store but Oxigraph, where
a `UNION` is not flat either (185 ms at 100k).

**A value type** (`p.Age == 30`), from the first probe:

| Form | In memory | Oxigraph | Fuseki | Virtuoso |
|---|---|---|---|---|
| `OPTIONAL` and `COALESCE` (emitted today) | 11.9 / 2,330 | fails / fails | 12.0 / 782 | 3.29 / 192 |
| Required, the filter alone | 2.46 / 403 | 2.89 / 140 | 7.11 / 260 | 1.38 / 1.39 |
| The term in the pattern (not exact) | 0.87 / 1.06 | 1.40 / 1.27 | 4.37 / 4.60 | 1.48 / 1.39 |
| Through LINQ | 13.0 / 2,312 | fails / fails | 12.6 / 802 | 3.74 / 199 |

A value type cannot be looked up by a term in the pattern on any store. SPARQL `=` compares numbers by value, so
`"30"^^xsd:integer` and `"030"^^xsd:int` both equal 30 and Trinity reads both into an `int` (ADR-0053), while a
pattern matches one spelling. The `OPTIONAL` with `COALESCE` is needed only when the constant is the type's
default, which an unset property reads as. For any other constant the binding can be required: flat on Virtuoso, 3
to 6 times faster in memory and on Fuseki, still growing with the model there, and 140 ms on Oxigraph, where the
emitted query fails. It would also drop the `COALESCE (` that Oxigraph cannot parse (#78), which still fails on
0.5.14.

Proposed order, one pull request each, every one measured before and after on all backends:
1. the store fact and the plain lookup;
2. the chained member's sub-select;
3. `||` on one member, once its common-value cost is measured;
4. the required binding for a value type, and `||` across two members, if their numbers justify them.

## Related
- ADR-0037 (the LINQ provider), ADR-0048 (the language constraint the filter carries), ADR-0050 (the
  `PointReadBenchmarks` that measure this, and whose answer check caught the first version)
- #64, #52
- `Trinity/Query/Sparql/SparqlQueryTranslator.cs` (`RecordEqualityLookups`, `LookupPattern`)
- `Trinity.Tests/Query/Sparql/LinqEqualityLookupTest.cs` (the shape),
  `ResourceMappingTest.QueriesAMappedStringByValueAcrossStores` (the answers, on every store)
