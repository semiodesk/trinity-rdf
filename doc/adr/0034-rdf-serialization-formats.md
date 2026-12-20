# 0034. RDF (de)serialization formats and JSON-LD resource converter

Date: 2026-07-13 (grounding decision, original to the design)

## Status
Accepted. The JSON converter described here was removed in 2.0 and replaced by writing a single resource as
RDF ([0057](0057-per-resource-rdf-serialization.md)). JSON-LD can be written compacted against a context the
caller supplies ([0058](0058-json-ld-compacted-against-a-given-context.md)). Reading JSON-LD never fetches a
context, and every store reads a file in the format it is given
([0060](0060-reading-json-ld-never-fetches-a-context.md)).

## Context
Resources and graphs must move in and out of the store and across the wire in standard RDF
syntaxes, and integrate with JSON tooling used by application layers.

## Decision
`IStore`/`IModel` `Read`/`Write` operate over an `RdfSerializationFormat` enum
(`Trinity/RdfSerializationFormat.cs`) — Turtle, TriG, N-Triples, RDF/XML, JSON-LD, etc. — using
dotNetRDF writers/parsers (e.g. `CompressingTurtleWriter`, `TriGWriter`). A
`JsonResourceConverter` (`Trinity/Serialization/`) provides Newtonsoft.Json (de)serialization of
resources. `Resource.ListValues()` lists mapped **and** unmapped properties
([0017](0017-resources-open-mapped-and-dynamic.md)).

> **Correction (2026-12-16):** this record said that `ListValues(forSerialization: true)` includes the
> unmapped properties. It is the other way round: despite its name, the flag leaves them out.

## Consequences
- Interop with the common RDF syntaxes and with JSON pipelines (consumers such as `elxgen`
  round-trip through `RdfSerializationFormat.Turtle` and `JsonLd`).
- JSON handling is on **Newtonsoft.Json** ([0006](0006-build-on-dotnetrdf.md)); a possible later
  move to `System.Text.Json`.

## Related
- [0006](0006-build-on-dotnetrdf.md), [0017](0017-resources-open-mapped-and-dynamic.md),
  [0057](0057-per-resource-rdf-serialization.md), [0058](0058-json-ld-compacted-against-a-given-context.md)
