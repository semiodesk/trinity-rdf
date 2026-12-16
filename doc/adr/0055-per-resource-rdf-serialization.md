# 0055. A single resource is written as RDF; the JSON converter is removed

Date: 2026-12-16

## Status
Accepted. Supersedes the JSON converter in [0034](0034-rdf-serialization-formats.md).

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

**Values become dotNetRDF nodes directly.** No text is built and parsed back. That leaves two places that
decide a value's term: `SparqlSerializer.SerializeValue`, as SPARQL text, and `ResourceExtensions`, as a
node. `EveryValueBecomesTheTermCommitWrites` compares them for every type in `XsdTypeMapper`'s table and
fails for a type that has no sample, so they cannot drift apart unnoticed.

**A blank node is recognized by `IsBlankId()`, not by its spelling.** This is the opposite of the rule for
queries ([0046](0046-bulk-subject-binding-with-values.md)), because the readers differ. A query is read by
the store that issued the identifier, so Virtuoso's `nodeID://b10000` must reach it as it is. A document is
read by anyone, and there the same text would be a global IRI that names nothing.

**An IRI that cannot be written is refused**, as everywhere else
([0052](0052-one-serializer-for-literals-and-iris.md)). dotNetRDF would percent-encode it, and the document
would describe a different resource.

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

## A defect this found: an emoji made a document unreadable
Four dotNetRDF writers, with their default settings, escape a character outside the Basic Multilingual Plane
as its two surrogates (`😀`). No RDF syntax allows that, and dotNetRDF's own parsers refuse it.
Measured on dotNetRDF 3.5.2:

| Format | Affected | Setting used now |
|---|---|---|
| N-Triples, N-Quads | always | the RDF 1.1 syntax |
| Turtle, N3 | a graph with about one triple per subject | "high speed mode" off |
| TriG, RDF/JSON, JSON-LD, RDF/XML | no | unchanged |

Whole-graph `Write` had the same defect, so the settings are in the shared `StoreBase.WriteGraph`.
dotNetRDF's `GZipped…Writer` classes cannot be configured, so a zipped format is now the plain format's
output, zipped.

High speed mode exists for a reason, so its cost was measured. For 200,000 subjects with one triple each,
Turtle takes 864 ms instead of 406 ms and the file is 37% smaller, because prefixes are used. For 20,000
subjects with ten triples each nothing changes.

## Consequences
- One resource can be written in every format, including JSON-LD with language tags and datatypes.
- **There is no per-resource read.** `model.Read(stream, format, update: true)` adds triples and replaces
  nothing. Applying an edited document needs a decision about what a missing value means, and that is left
  open.
- **The limits of dotNetRDF's writers apply**, as for whole graphs: an upper-case host is lower-cased (#53),
  and RDF/XML returns a carriage return as a line feed and refuses a control character XML does not allow.
- **Two adapters still use an affected writer with its default settings when they load a graph into a
  store.** Oxigraph answers HTTP 400 for a one-triple graph holding an emoji. Virtuoso returns the string
  intact, but the escaped form may be why an equality lookup does not find it (#76, not verified). Both are
  separate from writing a document and are not changed here.

## Related
- [0017](0017-resources-open-mapped-and-dynamic.md), [0034](0034-rdf-serialization-formats.md),
  [0048](0048-localized-literals-typed-containers.md)
- `Trinity/Extensions/ResourceExtensions.cs`, `Trinity/Stores/StoreBase.cs`,
  `Trinity.Tests/ResourceSerializationTest.cs`
