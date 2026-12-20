# 0058. JSON-LD is compacted against a context the caller supplies

Date: 2026-12-18

## Status
Accepted. Extends [0034](0034-rdf-serialization-formats.md) and [0057](0057-per-resource-rdf-serialization.md).

## Context
JSON-LD could only be written expanded, by dotNetRDF's `JsonLdWriter`, with every key a full IRI (#89). An
application that serves views of its graph to a web client wants the opposite: plain-looking JSON, compacted
against a context it publishes at a stable URL, which stays RDF for anything that reads it as JSON-LD. The
workaround was to call dotNetRDF's `JsonLdProcessor` directly, which ties the application to dotNetRDF and
Newtonsoft types.

The issue asked for four things: compaction against a given context, literals that keep their datatype and
language, a document that reads back as the same graph, and the same bytes for the same graph.

## Decision
**`JsonLdWriteOptions` describes the document**, with no Newtonsoft type in it:

| Member | Meaning |
|---|---|
| `Context` | The context as JSON text: a context, or a document holding one under `@context`. Without it, the document is expanded |
| `ContextUrl` | Where the application publishes `Context`. If set, the document names this URL instead of including the context |
| `Contexts` | The documents for any other URL the context imports, by URL, matched as spelled (ADR-0025) |
| `Indented` | `true` by default |

**One overload, `Write(stream, format, options, leaveOpen)`, on everything that writes RDF**: a query
result, a model and a resource, as extension methods so no interface changes, and a keyset page
([0059](0059-views-page-by-key.md)). It takes `JsonLd` and `GZippedJsonLd` and refuses any other format
before a query is sent. `Write` without options writes exactly what it wrote before.

**Nothing is fetched.** dotNetRDF's processor fetches every URL a context names, over HTTP, by default. The
writer gives it a document loader that serves the supplied documents and refuses the rest, naming the URL and
`JsonLdWriteOptions.Contexts`. The document is built before anything is written, so a refused context leaves
the stream untouched. Reading had the same problem (#95). It now refuses remote contexts too, through the same
loader, and takes trusted ones in `JsonLdReadOptions` ([0060](0060-reading-json-ld-never-fetches-a-context.md)).

**A literal keeps its term.** The expanded document is written with native types off, so `"007"^^xsd:integer`
stays the text `007` with its datatype; on, it becomes the JSON number 7. Compaction keeps `@type` and
`@language` unless the context declares exactly that datatype or language for the term. With a default
language in the context, an untagged string stays a value object, or a reader would give it that language.

**The same graph gives the same bytes**, whatever the order of its triples and the labels of its blank nodes:
- Blank nodes are relabeled by RDFC-1.0 (dotNetRDF's `RdfCanonicalizer`), because their labels come from the
  store and differ between two reads.
- The expanded document is sorted before compaction: nodes by `@id`, keys by name, and the values of a key by
  their JSON text. dotNetRDF's writer orders neither.
- `@context` comes first, where dotNetRDF puts it last. Line breaks are `\n` on every platform, and the text is
  UTF-8 without a byte order mark.

**Where dotNetRDF cannot canonicalize, the blank nodes are numbered** in order of appearance, `_:b0`,
`_:b1`, …, rather than the write failing. Its canonicalizer gives up after 1000 recursions and throws a plain
`Exception`. That happens sooner than one might think:

| Graph | Canonicalized? |
|---|---|
| A list of 10 equal items | yes, 32 ms |
| A list of 100 equal items | no, gave up after 53 ms |
| A ring of 16 blank nodes, all alike | yes, 7 ms |
| A ring of 32 | no, 32 ms |
| Four blank nodes all linked to each other | yes, 3 ms |
| Six | no, 40 ms |
| 1000 blank nodes holding the same value, under one subject | yes, 32 ms |

A list is written as `@list`, so its labels never appear and its document stays the same. Elsewhere only the
labels differ, so the document is the same graph, but two reads can give different bytes. The `c14n` and `b`
prefixes tell the two cases apart. The limit also bounds the work on a graph built to be expensive: every
shape measured gave up within 60 ms.

## What was checked against the reference implementation
dotNetRDF both writes and reads JSON-LD here, so a round trip through it only shows that its two halves agree.
The expected documents in `JsonLdCompactionTest` were worked out by hand from the JSON-LD 1.1 algorithms, then
checked with jsonld.js 8.3.3. It compacts the same expanded input to the same document, key order included,
and reads each document back as the triples it was written from.

**dotNetRDF's reader gets one case wrong.** When a value does not fit a coerced term, the compaction algorithm
writes it under the property's full IRI. Under such a key there is no term definition, so a bare string means
an untagged string. dotNetRDF 3.5.2, the latest release, applies the coercion of the term that names the IRI
anyway:

| The term naming the IRI has | A bare string under the full IRI reads as |
|---|---|
| a datatype | a literal of that datatype |
| `@type: @id` | an IRI relative to the document, dropped when there is no base |
| `@type: @vocab` | an IRI under `@vocab` |
| a language | a string with that language |
| a container | read correctly |

The writer follows the specification and is kept that way; the use case's reader is a web client. A value
object or a node object under such a key is read correctly, so only a string that does not fit its property's
coercion is affected, for example a plain string among dates. Trinity's own `Read` uses dotNetRDF's reader,
so it misreads such a document. `AValueACoercedTermCannotExpressIsWrittenUnderTheFullIri` pins the document,
and the shared store test uses a context that avoids the case.

## Consequences
- A host can serve a CONSTRUCT result, a model, a resource or a page as JSON a client reads without knowing
  RDF, and a document that is still RDF.
- **A document compacted against `ContextUrl` is only as good as the context published there.** Trinity
  compacts against `Context` and cannot check that the URL serves the same document.
- **Canonicalization costs time on graphs with many blank nodes.** A graph without one skips it.
- **The options change the output even without a context**: expanded JSON-LD written with options is sorted and
  canonical, while `Write` without options keeps dotNetRDF's order and labels.
- A document read back through dotNetRDF can misread a string that does not fit its property's coercion, as
  above. Fixing it belongs in dotNetRDF.

## Related
- [0034](0034-rdf-serialization-formats.md), [0056](0056-a-literal-keeps-its-term.md),
  [0057](0057-per-resource-rdf-serialization.md), [0059](0059-views-page-by-key.md)
- `Trinity/Types/JsonLdWriteOptions.cs`, `Trinity/Stores/JsonLdDocument.cs`,
  `Trinity/Extensions/JsonLdExtensions.cs`, `Trinity/Extensions/ResourceExtensions.cs`
- `Trinity.Tests/JsonLdCompactionTest.cs`, `Trinity.Tests/Store/ExactTermsTest.cs`
