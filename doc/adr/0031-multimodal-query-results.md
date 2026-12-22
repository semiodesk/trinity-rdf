# 0031. Multi-modal SPARQL query results (resources, bindings, ASK, count)

Date: 2026-07-13 (grounding decision, original to the design)

## Status
Accepted

## Context
SPARQL has several query forms (SELECT, ASK, CONSTRUCT, DESCRIBE) returning different shapes.
A single result abstraction should serve all of them, supporting both object materialization
and raw variable bindings, with paging for large results.

## Decision
`ISparqlQueryResult` (`Trinity/Query/ISparqlQueryResult.cs`) exposes:
- `GetResources()` / `GetResources<T>()` (with optional `offset`/`limit`) — materialize mapped
  resource objects from DESCRIBE/CONSTRUCT/interpretable SELECT forms;
- `GetBindings()` → `IEnumerable<BindingSet>`, where a `BindingSet` is a
  `Dictionary<string, object>` = one solution row — raw SELECT variable bindings;
- `GetAnwser()` → `bool` for ASK forms;
- `Count()`.

[0056](0056-a-literal-keeps-its-term.md) adds three ways to read a result without converting its values:
`GetBindings(exactTerms: true)`, `GetStatements()` and `Write(stream, format)`.

[0058](0058-json-ld-compacted-against-a-given-context.md) adds `Write(stream, format, JsonLdWriteOptions)`,
which writes JSON-LD compacted against a context the caller supplies.

> **Note (2026-12-19):** offset paging on a result works on Virtuoso only; the other stores'
> `GetResources(offset, limit)` throw `NotImplementedException`. [0059](0059-views-page-by-key.md) pages a view
> by key instead, on every store: `model.GetPage(view, size, after)`, outside `ISparqlQueryResult`.

> **Note (2026-12-22):** a page selects its subjects first, in the caller's order, and then reads their triples
> (#102). It read `?s ?p ?o` first, which an engine evaluating in written order answers by reading the whole
> dataset: on Fuseki a page of a model of 500,000 triples took 189 ms and takes 6 ms now. Virtuoso answered most
> pages fast, but took 13.3 s for one at offset 500 through a layered view that size, and takes 4.9 ms now.
>
> Its sub-select also dropped the caller's `ORDER BY`, so a page without inference held arbitrary subjects, with
> no error. It keeps the order now, and an ordered page costs the store's sort: 2.6 → 108 ms on Virtuoso at
> 500,000 triples, against 99 ms for the same query written by hand. Virtuoso sorts at most 10,000 rows for an
> offset and throws `SR353` past that, where it used to return wrong subjects. The right page or an error was
> chosen over a fast wrong page; [0059](0059-views-page-by-key.md) is the way to page deep in an order.
>
> The order *within* a page is still not guaranteed, since SPARQL does not require the join that reads the
> triples to keep it. The same query serves Virtuoso's `GetResources<T>()` without offset or limit. Paging on
> the other stores is #103.

## Consequences
- One result type covers both object-mapped reads and low-level tabular access — valuable when
  a query does not map cleanly onto resources ([0016](0016-resource-centric-not-triple-centric.md)).
- Paging on `GetResources` (offset/limit) underpins data virtualization
  ([0032](0032-data-virtualization-paged-collections.md)).
- The dual "resources vs bindings" surface means callers must pick the accessor matching their
  query form; using the wrong one yields empty results. (Note the historical typo `GetAnwser`.)

## Related
- [0032](0032-data-virtualization-paged-collections.md), [0016](0016-resource-centric-not-triple-centric.md),
  [0024](0024-sparql-reuses-registered-prefixes.md), [0059](0059-views-page-by-key.md)
