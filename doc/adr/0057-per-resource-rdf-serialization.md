# 0057. A single resource is written as RDF; the JSON converter is removed

Date: 2026-12-16

## Status
Accepted. Supersedes the JSON converter in [0034](0034-rdf-serialization-formats.md). Written as 0055, which
is reserved for the RDF 1.2 proposal ([0056](0056-a-literal-keeps-its-term.md)). Extended by
[0058](0058-json-ld-compacted-against-a-given-context.md): `resource.Write(stream, format, JsonLdWriteOptions)`
writes the resource as compacted JSON-LD, with the same refusals.

## Context
RDF could be written for a whole graph (`IModel.Write`, `IStore.Write`) but not for one resource. The only
way to serialize a resource was `JsonResourceConverter`, a Newtonsoft.Json converter that was never
finished (#51):

- It could not write. `WriteJson` threw, so the output was Newtonsoft's reflection over public members.
- Reading loaded the resource from the store and applied the JSON on top. A change to a localized text was
  dropped without an error, while a change to a plain string beside it was applied.
- The result was not JSON-LD, although the name suggested it.

No code in ElectrixOS, Aether or DevHub uses it. DevHub wrote its own JSON-LD converter over
`Resource.ListValues()` instead, which shows both that the need is real and that writing is the part needed.

## Decision
**`resource.Write(stream, format)` writes one resource in any `RdfSerializationFormat`.** It has the same
parameters as `IModel.Write`. It is an extension method on `IResource`, because `IModel.GetResource(uri)`
returns that interface and a new member on it would break other implementations.

**The document holds the resource's own triples**, as `ListValues()` reports them: mapped and unmapped,
committed or not. A linked resource is a link and nothing more, the rule `Commit()` follows
([0029](0029-resource-commit-rollback-change-tracking.md)). No store is queried.

**A link that is not loaded yet is part of that.** `ListValues()` used to leave out the links waiting in the
`ResourceCache` ([0023](0023-lazy-loading-via-resourcecache.md)), so a document written after an interrupted
load was incomplete. The same list is what `Commit()` compares, so it was also a loss of data: adding a link
to a collection nobody had read deleted all the others from the store. Setting a property now drops its
waiting links, and they no longer come back (#30).

**Values become dotNetRDF nodes directly.** No text is built and parsed back. That leaves two places that
decide a value's term: `SparqlSerializer.SerializeValue`, as SPARQL text, and `ResourceExtensions`, as a
node. `EveryValueBecomesTheTermCommitWrites` compares them for every type in `XsdTypeMapper`'s table and
fails for a type that has no sample, so they cannot drift apart unnoticed.

**A literal is written as `Commit()` writes it**, including the terms a resource remembers from the store
([0056](0056-a-literal-keeps-its-term.md)). `StoredTerms` keeps the term beside its SPARQL text for this.

**A blank node is recognized by `IsBlankId()`, not by its spelling.** This is the opposite of the rule for
queries ([0046](0046-bulk-subject-binding-with-values.md)), because the readers differ. A query is read by
the store that issued the identifier, so Virtuoso's `nodeID://b10000` must reach it as it is. A document is
read by anyone, and there the same text would be a global IRI that names nothing.

**An IRI that cannot be written is refused**, as everywhere else
([0052](0052-one-serializer-for-literals-and-iris.md)). dotNetRDF would percent-encode it, and the document
would describe a different resource. A whole graph is the exception: dotNetRDF's N-Triples parser lets such an
IRI into a store, and one of them must not block an export, so `IModel.Write` writes the character as a `\u`
escape, which reads back unchanged.

**The five text formats have a writer of our own, `RdfTextWriter`.** dotNetRDF's change what they are given
(see below) and offer no way to replace only that part. Ours writes Turtle, N3, TriG, N-Triples and N-Quads,
zipped or not, for a resource and for a whole graph. It abbreviates nothing that could be read as something
else: a typed value always carries its datatype, a blank node always its label, and a prefix is used only where
it spells the IRI letter for letter. It uses the serializers of ADR-0052 for literals and IRIs.

**RDF/XML, RDF/JSON and JSON-LD stay with dotNetRDF**, and `resource.Write` refuses what they would change.
The first two normalize every IRI, so an IRI that is not in its normalized form is refused. All three are
written from a dotNetRDF graph, which keeps only one of two links that differ in spelling alone, so that is
refused as well. The message names the IRI and the formats that can hold it. `IModel.Write` does not refuse:
it exports a graph that already went through dotNetRDF.

**The converter, its settings class and the localized-text converter are removed**, without an
`[Obsolete]` release first. 2.0 is a breaking release, and nobody was found using them.

## Two claims in the issue (#51) that did not hold
- **Newtonsoft.Json stays in the dependency graph.** Trinity no longer references it, but `dotNetRdf.Core`
  3.5.2 does. Only the direct reference is gone. An application that uses Newtonsoft.Json without
  referencing it, as DevHub does, keeps compiling.
- **The `[JsonIgnore]` attributes were not pointless.** They also apply when an application serializes a
  resource with plain Newtonsoft. Without them the output gains `IsNew`, `IsDisposed` and `IsReadOnly`, and
  Newtonsoft reads `Model.IsEmpty`, which runs a query for every resource. They are now
  `[IgnoreDataMember]`, which is part of .NET and which Newtonsoft honours.
  `PlainJsonLeavesOutTheBookkeeping` is the guard.

## What dotNetRDF's writers changed
Measured on dotNetRDF 3.5.2, with the default settings. A whole-graph `Write` had the same defects.

| Defect | Formats |
|---|---|
| An emoji is written as the escapes of its two UTF-16 halves, which no parser accepts | N-Triples and N-Quads always; Turtle and N3 in "high speed mode", which they choose for about one triple per subject |
| A list that continues into itself ends the process with a stack overflow | Turtle, N3 |
| A list node whose `rdf:rest` is both `rdf:nil` and part of a cycle: the writer never ends | Turtle, N3, RDF/XML |
| An IRI is written in its normalized form, so `http://example.org:80/a` becomes another resource | all but JSON-LD |
| A decimal without a fraction is written as a bare `5`, which is an integer | Turtle, N3, TriG |
| A blank node that links to itself becomes two nodes | Turtle, N3 |

RDF/XML is now written at the compression level `Medium`, which turns the search for lists off.

**Our writer is faster than the ones it replaces**, also than their high speed mode. Measured for 200,000
triples on .NET 8, writing a whole graph to memory, the median of eight runs:

| Format | dotNetRDF, one triple per subject | Ours, one | dotNetRDF, ten triples per subject | Ours, ten |
|---|---:|---:|---:|---:|
| Turtle | 557 ms, 21.7 MiB | 234 ms, 13.9 MiB | 570 ms, 13.1 MiB | 275 ms, 9.2 MiB |
| N3 | 439 ms, 21.7 MiB | 214 ms, 13.9 MiB | 714 ms, 13.1 MiB | 310 ms, 9.2 MiB |
| TriG | 377 ms, 14.3 MiB | 203 ms, 13.9 MiB | 614 ms, 13.9 MiB | 281 ms, 9.2 MiB |
| N-Triples | 388 ms, 21.9 MiB | 97 ms, 13.7 MiB | 363 ms, 21.5 MiB | 96 ms, 13.3 MiB |
| N-Quads | 403 ms, 21.9 MiB | 95 ms, 13.7 MiB | 365 ms, 21.5 MiB | 91 ms, 13.3 MiB |

Keeping dotNetRDF's writer and only turning its high speed mode off would have taken 1108 ms for the first
Turtle case.

**The adapters load a graph through dotNetRDF's writers too**, and had the same two kinds of defect.
- Virtuoso's bulk loader stored the two halves of an emoji as broken characters, in literals and IRIs, so no
  query found the value (#76). It now gets the RDF 1.1 syntax.
- Oxigraph refused such a graph with HTTP 400, and a cyclic list ended the process. High speed mode and the
  search for lists are now off. Loading 200,000 triples takes about 5% longer with one triple per subject, and
  the same with ten.
- Fuseki is not fixed, because the writer is inside dotNetRDF's own connector. Replacing a graph there
  percent-encodes IRIs with characters outside ASCII, and never ends on the second kind of list. Both are in
  [`known-test-failures.md`](../known-test-failures.md).

## Consequences
- One resource can be written in every format, including JSON-LD with language tags and datatypes.
- **There is no per-resource read.** `model.Read(stream, format, update: true)` adds triples and replaces
  nothing. Applying an edited document needs a decision about what a missing value means, and that is left
  open.
- **A document states what `Commit()` would store.** A literal read from the store and not changed since is
  written as the store held it, also where its .NET value would be written otherwise: an `xsd:integer` read
  into an `int`, an `xsd:dateTime` with a zone, `"007"^^xsd:int`. A changed value carries the datatype of its
  .NET type, as it does in the store after a commit. This was written first as a limit, because a resource
  kept only .NET values: `xsd:integer` became `xsd:int`, and `xsd:gYear`, `xsd:time` and custom datatypes
  became plain strings. [0056](0056-a-literal-keeps-its-term.md) made resources remember the stored terms,
  and the document uses them. What a store normalizes before Trinity reads it is gone in every export: Oxigraph
  and Virtuoso keep a number's value, not its text. `AReadLiteralIsWrittenAsTheStoreHoldsIt` and
  `AnEditedResourceIsWrittenAsCommitWouldStoreIt` are the guards.
- **Some limits of dotNetRDF remain.**
  - Its parsers and graphs normalize an IRI when a document is *read* (#53), so a document can be exact and
    still come back changed.
  - JSON-LD leaves out a list that contains itself, without an error, because the JSON-LD algorithm does.
  - RDF/XML returns a carriage return as a line feed, and refuses a control character XML does not allow.

## Related
- [0017](0017-resources-open-mapped-and-dynamic.md), [0034](0034-rdf-serialization-formats.md),
  [0048](0048-localized-literals-typed-containers.md), [0056](0056-a-literal-keeps-its-term.md)
- `Trinity/Extensions/ResourceExtensions.cs`, `Trinity/Stores/RdfTextWriter.cs`,
  `Trinity/Stores/StoreBase.cs`, `Trinity/Resources/ResourceCache.cs`
- `Trinity.Tests/ResourceSerializationTest.cs`, `Trinity.Tests/Store/InterruptedLoadTest.cs`,
  `Trinity.Tests/Store/DocumentReadTest.cs`
