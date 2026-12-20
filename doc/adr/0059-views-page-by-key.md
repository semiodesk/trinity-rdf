# 0059. Views page by key, not by offset

Date: 2026-12-19

## Status
Accepted. Extends [0031](0031-multimodal-query-results.md). Builds on [0046](0046-bulk-subject-binding-with-values.md),
[0052](0052-one-serializer-for-literals-and-iris.md) and [0056](0056-a-literal-keeps-its-term.md); a page is
written as JSON-LD by [0058](0058-json-ld-compacted-against-a-given-context.md).

## Context
An application that serves views of its graph to a web client sends them a page at a time (#90): the latest
events of a project, say, with the subgraph each event needs. Paging by offset has three problems there.

- **A page shifts when the data changes between two requests.** An event added before the offset shows the last
  event of the previous page again; one removed skips an event nobody saw. `KeysetPageTest` shows both with
  `OFFSET`.
- **On a query result, offset paging works on Virtuoso only.** The other stores' `GetResources(offset, limit)`
  throw `NotImplementedException`.
- **A CONSTRUCT cannot be paged by node at all.** Its `LIMIT` counts triples, not nodes, and its result has no
  order.

Keyset paging fixes the first: the next page holds the nodes whose key comes after the last node shown, so a
change before that point does not move it.

## Decision
**A view is two queries.**
- The **focus query** is a `SELECT` of two variables: the focus node, then its key.
- The **view query** is a `CONSTRUCT` whose `WHERE` clause uses the focus variable.

A page chooses its nodes with the first and reads their subgraph with the second, with the focus variable bound by
`VALUES` (0046). One query cannot do both, for the CONSTRUCT reasons above.

```csharp
var view = new KeysetView(
    new SparqlQuery("SELECT ?e ?date WHERE { ?e a ex:Event ; ex:project @p ; ex:date ?date }").Bind("@p", project),
    new SparqlQuery("CONSTRUCT { ?e ?p ?o } WHERE { ?e ?p ?o }"),
    descending: true);

KeysetPage page = model.GetPage(view, 20, token == null ? null : KeysetCursor.Parse(token));
page.Write(response, RdfSerializationFormat.JsonLd, jsonLdOptions);
string next = page.Next?.ToString();
```

| Member | Meaning |
|---|---|
| `new KeysetView(focus, view, descending)` | Checks both queries and copies them, bound parameters included |
| `model.GetPage(view, size, after)` | An extension on `IModel`, so every model kind has it. `size` is 1 to 1000, as many nodes as one `VALUES` block binds |
| `KeysetPage.Focus` | The page's nodes, in page order |
| `KeysetPage.Next` | The cursor for the next page, or `null` on the last |
| `KeysetPage.GetStatements()`, `Write(…)` | The page's subgraph, as exact terms (0056) or as a document (0058) |
| `KeysetCursor.ToString()`, `Parse`, `TryParse` | The cursor as a token for a client, and back |

**A view refuses what a page cannot keep.** The focus query must name its two variables, with no `SELECT *` and
no expression, and must bind both in its `WHERE` clause: the page reads them from the pattern, where a constant, a
copy of the focus variable or a variable nothing binds is unbound, and the view would be empty without an error. It
must have no `ORDER BY`, `LIMIT`, `OFFSET`, `GROUP BY`, `HAVING` or outer `VALUES`, because the
page adds those. The view query must write its template out: in the short form `CONSTRUCT WHERE { … }`, the
`VALUES` block would become part of the template. It must use the focus variable in its `WHERE` clause, or every
page would hold the whole view, and must have no `LIMIT` or `OFFSET`, which would cut a page's subgraph short.
Neither may name graphs with `FROM`: the model decides what is read.

### The page query
For a descending view after a cursor:

```sparql
SELECT (MAX(?date) AS ?keysetKey) (MIN(STR(?e)) AS ?keysetIri)
WHERE { <the focus query's pattern> FILTER(isIRI(?e) && LANG(?date) = "") }
GROUP BY ?e
HAVING (MAX(?date) < <key> || (MAX(?date) = <key> &&
         (STR(MAX(?date)) < "<text>" || (STR(MAX(?date)) = "<text>" &&
           (STR(DATATYPE(MAX(?date))) < "<datatype>" || (STR(DATATYPE(MAX(?date))) = "<datatype>" &&
             MIN(STR(?e)) > STR(<iri>)))))))
ORDER BY DESC(?keysetKey) DESC(STR(MAX(?date))) DESC(STR(DATATYPE(MAX(?date)))) ?keysetIri
LIMIT <size + 1>
```

An ascending view uses `MIN`, `>` and `ASC`. The rules:

- **A node with several keys is placed by its latest key** when descending, and by its earliest when ascending.
- **The order and the filter make the same comparison**, level by level: the key's value, the key's text, the
  key's datatype, then the text of the IRI. So they agree on every store, and a node is neither repeated nor
  skipped.
- **The key's text and datatype come before the IRI because of Jena.** Keys equal in value but written as
  different terms, such as 7 as an `xsd:int`, an `xsd:integer` and an `xsd:double`, or one instant in two time
  zones, are equal to the other four stores, which go on to the next condition. Jena orders them by their text and
  then their datatype first. With the IRI next, Fuseki lost nodes at every page boundary inside such a tie;
  with these two levels, every store orders them as Jena does. Trinity writes an `int` as `xsd:int` and Turtle
  writes `xsd:integer`, so such ties are not exotic. Oxigraph stores numbers canonically, `"7"^^xsd:int` as
  `"7"^^xsd:integer` and `"7.0"` as `"7"`, so there some such keys become one term and the IRI decides;
  `KeysEqualInValueArePlacedByTheirTerm` works the expected order out from the keys as each store holds them.
- **They are ordered by as expressions, not projected.** Projected beside the key, dotNetRDF 3.5.2 leaves
  `STR(DATATYPE(MAX(?date)))` unbound, and its ordering of the nodes tied on the key then goes wrong.
- **One row more than the page** says whether there is a next page. The cursor holds the key and IRI of the
  page's last node.
- **The results are read as exact terms** (0056), so the cursor holds the key as stored: a date stays a date.
- **Only an IRI is a focus node, and only a key without a language tag counts.** `LANG` of a non-literal is an
  error, which a filter takes for false.
- **The focus node is read as `STR` of its IRI.** dotNetRDF's result parsers give an IRI outside ASCII back
  percent-encoded, while the store sorts and compares the text it holds. On Oxigraph, a cursor holding the parsed
  spelling let the same nodes through again, and paging never ended.
- **Only `isIRI`, `LANG`, `STR`, `DATATYPE`, `MAX` and `MIN` are used.** Oxigraph cannot parse `isLiteral`,
  `isBlank`, `sameTerm` or `COALESCE` as the preprocessor writes them (#78).
- **The cursor's values are written by `SparqlSerializer`**: the key as a literal, its text and datatype as
  strings, the IRI as an `IRIREF` (0052).

**A page refuses a key it cannot be cut after.** Keys must be numbers, strings, `xsd:date` or `xsd:dateTime`
values. Any other key on a page throws `NotSupportedException`, naming the node and the datatype, and so does a
node the store gives no key for; a cursor holding such a key is refused before any query. The check uses the rows
the page has read anyway, the one after the page included, so it costs no query and fires on the first page,
before a client holds a cursor. Measured before it existed, with page size 1:

| Key | In-memory | Oxigraph | Fuseki | GraphDB | Virtuoso |
|---|---|---|---|---|---|
| `xsd:anyURI`, a datatype of one's own | lost | lost | lost | lost | lost; ascending, one node forever |
| `xsd:token` | lost | lost | ok | lost | lost; ascending, one node forever |
| `xsd:gYear` | lost | ok | ok | ok | ok |
| `xsd:boolean` | ok | lost | ok | ok | ok |

"Lost" means the first page is right and the pages after it are short or empty. SPARQL 1.1 defines `<` for
numbers, strings, booleans and `xsd:dateTime` only; `xsd:date` works on all five stores and the suite tests it.

**A key must also be a value that compares with others.** NaN equals no value, itself included, and text its
datatype does not allow, such as `"abc"^^xsd:int` or `"300"^^xsd:byte`, makes every comparison an error. Such a key
is refused the same way, on a page and in a cursor. Measured in memory before the check, with page size 1: after a
cursor holding `"abc"^^xsd:int` the next page was empty and the view ended, and paging from the earliest key never
reached the node holding it. The in-memory engine orders NaN below every number and lost nothing, but SPARQL
compares numbers as XSD does, where every comparison with NaN is false. The text is checked by the datatype's own
reader in `XsdTypeMapper`, except for `xsd:decimal` and the integer types without a fixed range, which are checked by
their lexical form and sign, so that a value too large for a .NET number is not refused. A date or dateTime after
the year 9999, which that reader cannot read, is refused.

### What Virtuoso needs
The query has one level, everything after its `GROUP BY` is an aggregate, and two comparisons are spelled in a
form Virtuoso 7.2 answers correctly. Each means the same on the other four stores. Measured shapes:

| Shape | Virtuoso 7.2 |
|---|---|
| `ORDER BY` on an aggregate a sub-select returns | ignored |
| a grouped sub-select returning `STR(?e)` | loses rows |
| a `HAVING` mixing an aggregate with `STR(?e)` | `SQI01: loop in dfe_next`; `SQ156` with an `IF` |
| `MIN(STR(?e)) > "…"`, an IRI's text against a string literal | wrong beyond ASCII |
| `MIN(STR(?e)) > STR(<…>)` | correct |
| a string `MAX(?s)` against any literal: `"…"`, `MAX("…")`, `STR("…")`, `STRDT(…)`, `xsd:string(…)` | never true |
| `STR(MAX(?s)) < "…"` in `HAVING` | correct, beyond ASCII too |
| `STR(MAX(?s)) < CONCAT("", "…")` | wrong beyond ASCII |
| a date, dateTime or integer `MAX` against a literal | correct |
| `ORDER BY DESC(MAX(?s))` over strings | correct |

So the cursor's IRI is compared as `STR(<iri>)`. A string key, given as a string or an `xsd:string`, is compared
as `STR` of the aggregate. No other key is: `STR` of a number compares its text, and 10 would come before 7.

### The cursor
The token is `k1.` followed by base64url of the UTF-8 text of the direction, the IRI, the datatype and the key's
text. `Parse` is strict and throws `FormatException` for anything else: another prefix, other characters, an
impossible length, a second spelling of the same bytes, text that is not UTF-8, a direction other than `d` or
`a`, and an IRI or datatype that is not absolute or not writable in SPARQL. A cursor made for the other
direction is refused by `GetPage`.

**The cursor is neither signed nor encrypted.** A client can read it and make up its own, but that only moves
where a page starts within what the view returns anyway. Its key and IRI reach the query as a literal and an
`IRIREF`, never as query text, and `AKeyFromACursorIsWrittenAsALiteral` pages with the hostile literal corpus as
keys. A cursor is not tied to a view either: it works with any view paged in the same direction.

**A cursor shows the key of the page's last node.** The node's IRI is on the page; its key is only if the view
query includes it. A view ordered by a value its client must not see therefore needs a token the application
encrypts with authenticated encryption, since a client that can alter a token it cannot read can still probe
where a key falls. The same applies to cursors that must be tied to a user or a view.

**A query that has been run is refused.** Running a query adds its model's graphs to it as `FROM` clauses, so a
copy of it would read that model whatever model a page is read from. Make the view from queries that have not been
run. A query with a parameter that has no value is refused too, as an `ArgumentException`.

**Layered views**: an unmaterialized one refuses before any query is sent, because the overlay rewriter refuses a
CONSTRUCT (0041). A materialized one is paged like a model.

## Consequences
- A host can serve a view page by page, and the next page stays where it was when data changes before the
  cursor.
- Paging works on every store and every model kind, where `GetResources(offset, limit)` worked on Virtuoso only.
- **The two queries are not one transaction.** A node can change between choosing it and reading its subgraph.
- **A node without a key, or keyed by an IRI, a blank node or a literal with a language tag, is not in the view.**
- **Keys must be comparable with each other**: numbers with numbers, dates with dates. A key of another datatype
  is refused, but a view mixing the accepted kinds is not. SPARQL cannot compare a string with a number, or an
  `xsd:dateTime` with a zone with one without, and a node whose key cannot be compared with the cursor's is
  missing from the pages after it. After a string key, though, every key is compared as text,
  so numbers can follow it. Which happens depends on where the store sorts the types: with keys 1, 2 and `"x"`,
  the in-memory store and Fuseki leave the string out, and GraphDB, Oxigraph and Virtuoso show all three. On every
  store no node is repeated and paging ends (`KeysThatCannotBeComparedRepeatNoNode`).
- **Every page groups and sorts the whole view.** A page costs about the same at the start and in the middle, and
  6 to 14 times as much at 100k events as at 10k. `KeysetPagingBenchmarks`, a page of 20 events at 100k, mean of
  ten runs, in milliseconds:

  | Store | First page | by hand | Middle page | by hand, after the key | by hand, `OFFSET` |
  |---|---|---|---|---|---|
  | In-memory | 1509 | 3924 | 1775 | 2237 | 4240 |
  | Oxigraph | 824 | 282 | 1178 | 566 | 341 |
  | Fuseki | 525 | 265 | 610 | 347 | 1325 |
  | GraphDB | 511 | 335 | 628 | 254 | 845 |
  | Virtuoso | 408 | 10 | 435 | 9 | refused |

  The queries by hand assume one key per node, so they need no `GROUP BY`; that grouping is the price of placing a
  node by its latest or earliest key. On Oxigraph, Fuseki and GraphDB a page costs 1.5 to 3 times as much as the
  query by hand, and in memory less; Virtuoso answers the queries by hand from an index, 40 to 50 times faster. It refuses the `OFFSET` query outright past 10,000 sorted rows
  (`SR353: Sorted TOP clause specifies more then 50020 rows to sort. Only 10000 are allowed`), so there offset
  paging cannot reach the middle of this view at all. A first run, taken while another job loaded the machine,
  measured every case at about twice these times, the queries by hand included.

- **Paging by an `xsd:time`, `xsd:gYear`, boolean, URI or custom key is refused.** Adding one needs it measured on
  all five stores first, as above.

## Related
- [0031](0031-multimodal-query-results.md), [0041](0041-layered-read-views.md),
  [0046](0046-bulk-subject-binding-with-values.md), [0050](0050-benchmark-harness.md),
  [0052](0052-one-serializer-for-literals-and-iris.md), [0056](0056-a-literal-keeps-its-term.md),
  [0058](0058-json-ld-compacted-against-a-given-context.md)
- `Trinity/Query/KeysetView.cs`, `Trinity/Query/KeysetCursor.cs`, `Trinity/Query/KeysetPage.cs`,
  `Trinity/Extensions/KeysetExtensions.cs`, `Trinity/Query/SparqlQueryPreprocessor.cs`
- `Trinity.Tests/KeysetViewTest.cs`, `Trinity.Tests/Store/KeysetPageTest.cs`,
  `benchmarks/Trinity.Benchmarks/KeysetPagingBenchmarks.cs`
