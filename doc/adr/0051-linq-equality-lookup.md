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
- **Oxigraph is not fixed, and loses on common values.** *Amended below:* it is, on models and groups. It pushes a binding into neither a sub-select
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

## Amendment (2026-12-22): a store that holds one term per string gets one pattern

**Decided and implemented: the store fact and the lookup with one pattern.** The cases under "The cases left to
the filter" are proposals for review; no code implements them yet (#64).

### Why
Oxigraph was not fixed: a point lookup took 60 ms at 100k there, and grew with the model.

The sub-select looks for both spellings of a string because Virtuoso stores an untagged string in two forms (see
Context). Every other store in the suite follows RDF 1.1, where `"x"` is shorthand for `"x"^^xsd:string`: one term, so
one pattern finds every match. The translator cannot tell the two kinds of store apart, so every store gets both
branches. On Oxigraph the second branch is what makes the lookup slow.

**The cause on Oxigraph, from its query plans.** Oxigraph starts a join from the part it expects to be smallest. For a
named graph, 0.5.14 estimates with constants: 1,000 rows for `?s <p> "x"`, 1,001 for `?s a <Class>` and 2,000 for the
two-branch `UNION`. So it reads every resource of the type first and joins the lookup to them afterwards. With one
branch the lookup is the smallest part, and everything else follows from it by index. The development version still
does this for named graphs.

This corrects the Consequences above, which say that Oxigraph pushes a binding into neither a sub-select nor a
`UNION`. A sub-select takes no bindings, but it can lead the join, which is all the lookup needs. A `UNION` of plain
patterns does take them.

### What was measured
Three throwaway probes sent each form as raw SPARQL, the text the translator emits today with only the lookup swapped.
They used 1,000 and 100,000 people with six or seven triples each, on Oxigraph 0.5.14, Fuseki 5.1.0 (the harness's
version), Virtuoso 7.2.14 and in memory. GraphDB was measured only through LINQ, below. The tables from here to the chained member come from
the third probe, which ran every form in turn, up to ten times after a warmup. Virtuoso is listed for comparison only:
its test data holds one spelling, and one pattern would miss the other.

**A value one resource holds**, median ms per query, 1k / 100k:

| Form | In memory | Oxigraph | Fuseki | Virtuoso |
|---|---|---|---|---|
| Sub-select with both branches (emitted today) | 1.16 / 0.99 | 1.67 / 60.4 | 5.84 / 5.33 | 1.33 / 1.25 |
| Sub-select with one pattern (proposed) | 0.95 / 0.96 | 1.14 / 1.10 | 4.86 / 5.00 | 1.09 / 1.21 |
| The literal in the pattern, no sub-select | 0.91 / 0.76 | 1.17 / 1.09 | 5.37 / 4.75 | 1.08 / 1.13 |

**The same lookup on a model group** of two graphs that both hold the resource:

| Form | In memory | Oxigraph | Fuseki | Virtuoso |
|---|---|---|---|---|
| Sub-select with both branches (emitted today) | 22.4 / 5,611 | 1.91 / 58.5 | 5.14 / 5.24 | 1.49 / 1.38 |
| Sub-select with one pattern (proposed) | 21.6 / 5,901 | 1.48 / 1.46 | 5.47 / 5.14 | 1.48 / 1.40 |
| The literal in the pattern, no sub-select | 24.5 / 5,551 | 1.72 / 1.78 | 5.58 / 5.20 | 1.37 / 1.62 |

**A value half the model holds**, at 100k:

| Query | Form | In memory | Oxigraph | Fuseki | Virtuoso |
|---|---|---|---|---|---|
| `Any` | Both branches (emitted today) | 674 | 56.8 | 5.46 | 1.65 |
| | One pattern (proposed) | 538 | 1.13 | 5.46 | 1.49 |
| | The literal in the pattern | 0.81 | 0.98 | 5.51 | 1.46 |
| `First` | Both branches (emitted today) | 768 | 55.7 | 6.54 | 1.83 |
| | One pattern (proposed) | 647 | 1.25 | 5.92 | 1.80 |
| | The literal in the pattern | 576 | 1.16 | 5.60 | 1.70 |
| `Count` | Both branches (emitted today) | 677 | 193 | 300 | 45.1 |
| | One pattern (proposed) | 547 | 154 | 265 | 47.2 |
| | The literal in the pattern | 498 | 146 | 257 | 42.5 |

Three things follow:
- **One pattern takes 1 to 1.5 ms on Oxigraph at 100k** in every case but `Count`, which has to visit every match. On
  the three measured stores that would get it, no cell is slower than today beyond the spread between runs.
- **The sub-select has to stay for a group.** With the literal in the pattern, Oxigraph and Virtuoso returned every
  row of the group's lookup twice (64 rows instead of 32), once for each graph that holds the value. The sub-select's
  `DISTINCT ?s` prevents that, with one pattern as with two.
- **No form helps a group in memory.** That lookup takes over 5 seconds at 100k whatever the lookup looks like.

A `VALUES` block naming both spellings would need no fact about the store, and the second probe ruled it out. Inside
the sub-select it is as slow as the `UNION` on Oxigraph (56.4 ms), for the same reason. Inline it is slower than today
for a common value: `Any` in memory 629 → 861 ms, `Count` on Oxigraph 193 → 271 ms and on Fuseki 300 → 454 ms.

### Decision
1. **The store declares one fact**: whether a plain literal and its `xsd:string` twin are one term. `StoreBase`
   gets `protected internal virtual bool PlainLiteralsAreXsdStrings => false`. The in-memory store, Oxigraph,
   Fuseki and GraphDB override it with `true`; GraphDB follows RDF 1.1 like the others, and its store suite checks
   the answer. Virtuoso, `SparqlEndpointStore` (whose server is unknown) and any custom store keep `false`, so a
   store that declares nothing gets both branches, which is right everywhere.
2. **The translator drops the second branch on such a store.** `SparqlQueryProvider` already holds its model. It reads
   the fact from the model's store and passes it to the `SparqlQueryTranslator` it creates, and `LookupPattern` then
   emits `{ SELECT DISTINCT ?s WHERE { ?s <p> "x" . } }`. Nothing else changes: the member's binding and both
   filters stay, and the lookup still leads the group.
3. **For models, groups and layered views alike.** The shape stays a sub-select, so what holds for the two branches
   holds for one. A layered view rewrites each pattern into its overlay, so it sends one overlay less.
4. **No per-model switch for this step**, because no measured cell gets slower.

**Considered: the literal in the pattern on a plain model.** An earlier draft proposed it. It is as fast as one
pattern in a sub-select everywhere, and in memory it takes `Any` over a common value from 538 to 0.81 ms, which would
undo the regression the Consequences above accepted. But it is wrong for a group, so the translator would need two
shapes and a rule for choosing between them. Not proposed; it can be added later if that `Any` matters to someone.

### Measured through LINQ
The implemented lookup against the old one, in turn on the same data, with every answer compared. Median ms, both
branches → as the store declares, with 100,000 people (in memory 20,000):

| Query | Oxigraph | Fuseki | GraphDB | In memory |
|---|---|---|---|---|
| Model, one match | 73.9 → 2.25 | 11.2 → 12.0 | 5.41 → 6.56 | 0.77 → 0.77 |
| Group of two, one match | 127 → 3.54 | 12.0 → 12.8 | 8.16 → 7.65 | 2,794 → 2,422 |
| View, one match | 190 → 159 | 452 → 401 | 9.03 → 8.34 | 1.50 → 1.34 |
| Model, `Any`, common value | 54.1 → 0.80 | 5.10 → 4.75 | 3.28 → 2.72 | 144 → 136 |
| Model, `First`, common value | 58.8 → 1.19 | 5.11 → 5.23 | 3.02 → 2.72 | 203 → 136 |
| Model, `Count`, common value | 178 → 147 | 290 → 275 | 269 → 245 | 174 → 131 |
| View, `Any`, common value | 122 → 91.1 | 135 → 100 | 4.71 → 4.71 | 205 → 253 |

Virtuoso gets the same text as before, and its times did not move. The differences of about 1 ms on Fuseki and
GraphDB are smaller than the spread within a cell (GraphDB's first: 4.6 to 9.4 ms before, 4.6 to 8.3 ms after). The
last cell in memory was 211 → 179 ms in an earlier run.

**A layered view is not fixed.** On Oxigraph and Fuseki a lookup through one still reads the whole baseline. The
lookup itself is fast now: on Oxigraph, a value no resource holds takes 1.05 ms, from 57.9 ms. But the overlays joined to it
each hold a `MINUS`, into which neither store passes the resource found
([0041](0041-layered-read-views.md)).

### Why this does not reopen ADR-0022
The store-capabilities decision (ADR-0022) says Trinity has no capability model: it does not list, expose or
negotiate what a store supports, and callers must know their backend. This is none of those. Nothing is exposed:
the member is `protected internal`, and only the query generator in the core reads it. Nothing is negotiated: no
store can refuse a request because of it, and no caller sees a different answer, only a faster one. It is a fact
about how the store compares terms, declared by the adapter that already owns that store's other quirks, such as
Oxigraph's `Accept` header chosen by query form (ADR-0047) or Virtuoso's `DATA` block for times (ADR-0056). That is
the shape ADR-0022 chose: differences pushed down into each implementation.

The fact describes the data model, not the engine. The chained member below needs no other: the same fact serves it.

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
- **Oxigraph is fixed** for the covered case, on models and groups but not on layered views. As raw SPARQL at 100k, a point lookup goes from
  60.4 to 1.10 ms, `Any` and `First` over a common value from about 56 ms to 1.1 and 1.3 ms, and `Count` from 193 to
  154 ms.
- **In memory a common value costs 16 to 20% less** (`Any` 674 → 538 ms), but the regression accepted above stays.
- **Fuseki changes little.** Its `Count` goes from 300 to 265 ms.
- **Virtuoso and stores that declare nothing are unchanged.**
- **The answer is unchanged.** On a store holding one term per string, both branches matched the same triples.

### The cases left to the filter
What they cost on Fuseki 5.1.0 through LINQ at 100k: a chained member 1,226 ms, `||` on one member 989 ms, `||`
across two members 1,307 ms and a value type 802 ms, against 5.3 ms for the covered case. Raw SPARQL below, median
ms, 1k / 100k.

**A chained member** (`p.Friend.FirstName == "x"`), from the third probe. The sub-selects are this ADR's lookup on
the chain end, projecting its variable instead of `?s`:

| Form | In memory | Oxigraph | Fuseki | Virtuoso |
|---|---|---|---|---|
| The filter alone (emitted today) | 10.3 / 1,868 | 6.07 / 886 | 14.7 / 1,225 | 6.48 / 67.5 |
| Sub-select with both branches | 1.20 / 1.04 | 3.08 / 295 | 5.62 / 5.55 | 1.28 / 1.34 |
| Sub-select with one pattern | 1.09 / 1.04 | 1.25 / 1.22 | 5.19 / 5.45 | 1.33 / 1.36 |
| The literal in the pattern, no sub-select | 34.5 / 5,006 | 1.26 / 1.32 | 5.47 / 5.36 | 1.25 / 1.13 |

Virtuoso's 67.5 ms for the filter was 635 ms in the second probe; the reason is not known. The other cells above
100 ms agree within 20%.

**A chained member whose value half the model holds**, at 100k:

| Query | Form | In memory | Oxigraph | Fuseki | Virtuoso |
|---|---|---|---|---|---|
| `Any` | The filter alone (emitted today) | 1.58 | 1.02 | 4.89 | 1.54 |
| | Both branches | 1,715 | 276 | 6.17 | 1.71 |
| | One pattern | 1,566 | 1.06 | 5.77 | 1.59 |
| `First` | The filter alone (emitted today) | 2,216 | 1.18 | 5.79 | 1.62 |
| | Both branches | 1,964 | 277 | 5.97 | 1.95 |
| | One pattern | 1,851 | 1.28 | 5.68 | 1.86 |
| `Count` | The filter alone (emitted today) | 1,995 | 886 | 1,218 | 91.1 |
| | Both branches | 1,748 | 560 | 799 | 80.1 |
| | One pattern | 1,628 | 608 | 800 | 80.7 |

Proposed: the lookup on the chain end, with one pattern or both branches by the same fact as above. When one resource
matches, one pattern is flat on the three measured stores that would declare it. The fact has to come first: with both
branches, Oxigraph's `Any` over a common value would go from 1 to 276 ms.

One cost remains. In memory, `Any` over a common value goes from 1.6 ms to 1.6 seconds, because dotNetRDF evaluates
the whole lookup before it looks for the first match. This ADR accepted the same trade for a direct member. Proposed:
ship this step with a per-model switch that turns the equality lookups off, for both kinds of member.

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

A `UNION` of the two patterns, measured inline with `SELECT DISTINCT`, would serve every store but Oxigraph (185 ms at
100k). The two branches differ, so none can be dropped, and Oxigraph again starts from every resource of the type.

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
1. the store fact and the lookup with one pattern (done);
2. the lookup on a chained member, with the per-model switch;
3. `||` on one member, once its common-value cost is measured;
4. the required binding for a value type, and `||` across two members, if their numbers justify them.

## Related
- ADR-0037 (the LINQ provider), ADR-0048 (the language constraint the filter carries), ADR-0050 (the
  `PointReadBenchmarks` that measure this, and whose answer check caught the first version)
- #64, #52
- `Trinity/Query/Sparql/SparqlQueryTranslator.cs` (`RecordEqualityLookups`, `LookupPattern`)
- `Trinity.Tests/Query/Sparql/LinqEqualityLookupTest.cs` (the shape),
  `ResourceMappingTest.QueriesAMappedStringByValueAcrossStores` (the answers, on every store)
