# 0060. Reading JSON-LD never fetches a context

Date: 2026-12-20

## Status
Accepted. Extends [0058](0058-json-ld-compacted-against-a-given-context.md) and
[0034](0034-rdf-serialization-formats.md).

## Context
Reading a JSON-LD document made Trinity fetch every remote `@context` the document named, over HTTP, from the
machine doing the reading (#95). This was measured on `develop` (`b9ad0a9`). A document naming a local
listener's context was read from a stream into the in-memory store. The listener received a `GET`, and the model
then held the triples that the served context produced. So a document from an untrusted source, such as an
upload to an import endpoint, chose which addresses the server sent requests to, internal ones included. It also
chose how the document itself was read.

dotNetRDF fetches by default. A `JsonLdParser` with no `DocumentLoader` uses dotNetRDF's built-in HTTP loader,
which follows redirects and loads up to ten remote contexts per document. Trinity reached that parser on three
paths:

| Path | How it read JSON-LD |
|---|---|
| A string or a stream, on all five stores | `StoreBase.TryParse`, with `new JsonLdParser()` |
| A file, on the in-memory, Fuseki, GraphDB and Oxigraph stores | dotNetRDF's `LoadFromFile`. It chose its own parser by extension, or guessed one from the text, and ignored the format it was given |
| A URL | dotNetRDF's `Loader`, which chooses the parser by the content type of the response |

## Decision
**Reading a string, a stream or a file never makes Trinity fetch a context.** A JSON-LD document that names a
remote context is refused with a `NotSupportedException`. The message names the URL and says to supply the
context in `JsonLdReadOptions.Contexts`. Nothing is sent. The document is parsed in full before anything is
written, so the graph stays as it was, whether the read adds or replaces.

**The reader and the writer share one loader.** `JsonLdContextLoader` is the `DocumentLoader` dotNetRDF calls.
It holds the supplied documents, parsed up front and keyed by spelling. It serves a supplied document, and for
any other URL it records the URL and refuses. dotNetRDF wraps whatever a loader throws, so the caller rethrows
the refusal. The reader throws a `NotSupportedException`. The writer throws an `ArgumentException` naming
`JsonLdWriteOptions.Contexts`, as it did before ([0058](0058-json-ld-compacted-against-a-given-context.md)).

**An `@import` inside an inline context fails before the loader is asked.** A document read from text has no
base IRI, and dotNetRDF resolves the import against that missing base, which throws an `ArgumentNullException`.
The document is refused all the same, with dotNetRDF's exception rather than Trinity's message, and nothing is
sent. An import inside a *supplied* context is different. It has that context's URL as its base, so it reaches
the loader, which serves or refuses it like any other URL.

**A context the application trusts is supplied as text**, the same way the writer takes contexts.
- `JsonLdReadOptions` has one member, `Contexts`. It maps each URL to the JSON-LD context document published
  there.
- URLs are matched as spelled (ADR-0025), so a URL with a fragment or a trailing slash is another URL.
- To read back a document written against `JsonLdWriteOptions.ContextUrl`, put that URL and the context's text
  in `Contexts`.

**Four `Read` overloads take the options**, on `IModel` and on `IStore`, each for a stream and for a string.
They are extension methods, so no interface changes. They take `JsonLd` only, and refuse any other format
before the document is opened. To read a file with options, the caller opens it and passes the stream.

**The overloads hand the triples to the store as N-Triples.** The steps are:
1. The document is parsed in the core into one graph, through a `GraphHandler`. As in `TryParse`, the triples
   of named graphs go into that graph too.
2. `RdfTextWriter` writes the graph as N-Triples, keeping every term exact
   ([0057](0057-per-resource-rdf-serialization.md)).
3. The text goes to the model's or the store's own `Read(string, NTriples, update)`.

So a read with options adds or replaces exactly as a read without them does. A model group or a layered view
refuses it, as they refuse any read.

N-Triples cannot hold every term a parsed graph can. `RdfTextWriter` refuses a malformed language tag (`en_US`),
and writes an IRI with a space with an escape. The hand-off never meets either, because dotNetRDF's JSON-LD
processor drops such a value before either path sees it. Measured on both paths, it dropped every malformed tag tried,
every IRI with a space, `<`, `{`, `\` or `^`, and refused a malformed datatype. A mixed-case host and an explicit
port were kept as spelled. `AReadWithOptionsGivesWhatAPlainReadGives` pins this, so a dotNetRDF upgrade that
keeps such values shows up there and not as a read that throws.

The cost is one more write and parse. Measured in memory, in Release, best of five:

| Document | Without options | With options |
|---|---|---|
| 4,000 triples | 85 ms | 128 ms |
| 40,000 triples | 889 ms | 1,536 ms |

Passing the options through `IStore.Read` would avoid this cost, but it would add a member to an interface that
every custom store implements. If the cost ever shows up in a profile, a protected overload on `StoreBase` that
takes a parsed graph would avoid it without an interface change.

**Every store reads a file in the format it is given.** The four stores that called `LoadFromFile` now call
`StoreBase.LoadGraphFromFile`. It reads the file as text and parses it with `TryParse`, exactly as a string or a
stream is parsed. Virtuoso already went by the format, and it now calls the same helper.

The helper keeps two things `LoadFromFile` did:
- **A relative IRI resolves against the file.** When the graph has no base IRI, it gets the file's `file:` IRI.
  Measured, each format behaves as before:
  - Turtle, N3 and RDF/XML resolve a relative IRI exactly as before.
  - JSON-LD still drops a relative `@id`.
  - RDF/JSON still refuses one.
  - Virtuoso used to read files without a base IRI, so a relative IRI failed to parse there. It now resolves.
- **A zipped file is decompressed** when the format given is a zipped one or its name ends in `.gz`, as
  dotNetRDF's loader decided by the name. The format still decides the syntax; the name decides only whether the
  bytes are gzipped. N-Triples and RDF/JSON have no zipped format, so for them the name is the only sign. Virtuoso
  used to read a zipped file as plain text.

The base IRI is spelled as a `file:` IRI, not as the path. On Linux, `new Uri(path)` is spelled as the path
itself, and Trinity writes an IRI by its spelling. GraphDB refused such an IRI ("Not a valid (absolute) IRI"),
and the other stores matched nothing with it.

One case does change. dotNetRDF's TriG parser ignores the base IRI when it reads into a single graph, so a
relative IRI in a TriG file read that way no longer resolves. The stores read TriG files through their own
branch, which keeps the graph names and has not changed. So this affects only the in-memory store's reasoner
schemas, and only a schema written in TriG.

**`LoadGraphs` and the reasoner schemas choose the format by extension.** That table now has every extension
that dotNetRDF's table had a format for:
- `.nq`;
- `.rj`;
- `.json`, read as RDF/JSON, as dotNetRDF chose;
- `.jsonld`;
- a `.gz` suffix, for the six zipped formats.

Without these, a seed file that loaded before would now be read as RDF/XML. A `.xml` file is read as RDF/XML;
dotNetRDF read it as TriX, which no format here reads. A zipped N-Triples or RDF/JSON file gets the plain format
and is decompressed by its name. The first version refused one by name, and so broke seed files and reasoner
schemas that dotNetRDF's loader read; review found it. A zipped TriG file keeps its zipped format, because plain
TriG sends a file down the stores' own TriG branch.

Two zipped TriG cases are as they were. That branch reads a file as text, so a `.trig.gz` file read with the plain
TriG format fails. And a file read with the zipped TriG format goes through the helper, into one graph, so it loses
its graph names.

**A URL read still fetches contexts.** `Read(graphUri, url, …)` fetches because the caller chose that server.
The server can already send the reader to any address by redirecting it, so refusing the contexts it names
protects nothing. It is also the one path where dotNetRDF picks the parser, by content type.

**Trinity keeps dotNetRDF's JSON-LD processor.** A loader callback is all this fix needs. A JSON-LD 1.1 processor
means context processing, expansion, conversion to RDF and compaction. That is a large body of code to own, and
it would fix one known defect: the reader's handling of a bare string under a full-IRI key
([0058](0058-json-ld-compacted-against-a-given-context.md)). That defect is reported upstream instead. If more
defects turn up, this is the decision to revisit.

## Consequences
- **Breaking:** a document that names a remote context, such as `https://schema.org/`, reads only if the
  application supplies that context.
- **Breaking:** on the in-memory, Fuseki, GraphDB and Oxigraph stores, a file whose content is not in the
  format given now fails to read. dotNetRDF used to guess. A `.xml` seed file is read as RDF/XML.
- A read with options parses the document twice, at the cost measured above.
- The server a URL read names can still send the reader anywhere. An application that reads URLs taken from
  untrusted input must check them itself, as before.
- Refusing an inline `@import` gives dotNetRDF's exception, not Trinity's message.

## Related
- [0034](0034-rdf-serialization-formats.md), [0057](0057-per-resource-rdf-serialization.md),
  [0058](0058-json-ld-compacted-against-a-given-context.md)
- `Trinity/Stores/JsonLdContextLoader.cs`, `Trinity/Types/JsonLdReadOptions.cs`,
  `Trinity/Extensions/JsonLdExtensions.cs`, `Trinity/Stores/StoreBase.cs` (`TryParse`, `LoadGraphFromFile`),
  `Trinity/Stores/StoreExtensions.cs` (`GetSerializationFormat`)
- `Trinity.Tests/JsonLdReadTest.cs`, `Trinity.Tests/FileFormatTest.cs`, `Trinity.Tests/Store/DocumentReadTest.cs`,
  `Trinity.Tests/Store/ExactTermsTest.cs`
