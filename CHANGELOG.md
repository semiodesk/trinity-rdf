# Changelog

All notable changes to Semiodesk.Trinity are recorded here. The format follows
[Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and the project follows
[Semantic Versioning](https://semver.org/spec/v2.0.0.html).

Architectural decisions live in [`doc/adr/`](doc/adr/README.md); entries here link to the ADR that
records the reasoning. Release mechanics are in [`RELEASING.md`](RELEASING.md).

## [Unreleased]

### Added

- **Queries and updates can use the RDF 1.2 syntax for facts about triples, on Fuseki 6 and Oxigraph.** This covers
  annotations `{| |}`, reifiers `~`, reified triples `<< >>` and triple terms `<<( )>>`. They used to be refused, or
  sent without their brackets. A triple term in a result is not readable yet: it is still `null` in a binding.
  ([ADR-0055](doc/adr/0055-rdf-1.2-triple-terms.md))

### Changed

- **The in-memory store, GraphDB and Virtuoso refuse a query or an update that uses this syntax**, with a
  `NotSupportedException`. They have no triple terms. Fuseki 5 is not told apart from Fuseki 6 and gives
  `<< >>` and `{| |}` an older meaning, so use this syntax only with Fuseki 6.1 or later.

### Fixed

- **An escaped `~` in a prefixed name, as in `ex:a\~`, is sent with its backslash.** Without it, an RDF 1.2 store
  read the name as `ex:a` and added a reifier.

## [2.0.0-rc.7] - 2026-12-23

Reads a literal into a type that can hold it and writes it back as the same datatype. A commit now
replaces the value the store holds, whatever way it is written there. Query results can be read as exact
RDF terms, bindings follow one contract on every store, and a single resource can be written in any RDF
format. JSON-LD can be compacted against a context you supply, and a view can be paged by key rather than by
offset. It also fixes a loss of data: adding a link to a collection could delete the links already in it.
Reading JSON-LD no longer makes Trinity fetch the remote contexts a document names. Several reads on Oxigraph,
and reads through a layered view on Oxigraph and Fuseki, no longer go through the whole graph.
([ADR-0053](doc/adr/0053-literal-datatypes-that-round-trip.md),
[ADR-0056](doc/adr/0056-a-literal-keeps-its-term.md),
[ADR-0057](doc/adr/0057-per-resource-rdf-serialization.md),
[ADR-0058](doc/adr/0058-json-ld-compacted-against-a-given-context.md),
[ADR-0059](doc/adr/0059-views-page-by-key.md),
[ADR-0060](doc/adr/0060-reading-json-ld-never-fetches-a-context.md))

The authoring model is unchanged. Some values read back as different types now:

| Value | Was | Now |
|---|---|---|
| `xsd:date` | `DateTime` | `DateOnly` |
| `xsd:anyURI` | `Uri` | `AnyUri` |
| `xsd:time` | `string` | `TimeOnly` |
| `xsd:unsignedByte`, `xsd:byte` | `string` | `byte`, `sbyte` |
| A datatype without a .NET type, such as `xsd:gYear`, `xsd:token` or your own | `string` | `TypedLiteral` |
| An `xsd:duration` with years or months | `TimeSpan`, counting 365 and 30 days | `TypedLiteral` |
| Text its datatype does not allow, such as `"abc"^^xsd:int` | an exception | `TypedLiteral` |
| An IRI in an in-memory, Fuseki, GraphDB or Oxigraph binding | `Uri` | `UriRef` (derives from `Uri`) |
| An unbound variable in a Virtuoso binding | `DBNull` | absent from the binding |

When upgrading from rc.6:

- **Code that reads untyped values must handle the new types.** This covers `ListValues` and
  `GetBindings` results. For the text of a `TypedLiteral`, use its `Value`.
- **A mapped `string` property still reads the text of these literals.** If you change it, the new value is
  written as an `xsd:string`, as before. Declare the property as `TypedLiteral` to keep the datatype.
- **A mapped `TimeSpan` property no longer receives a duration with years or months.** Read it with
  `ListValues`, or declare the property as `TypedLiteral`.
- **A mapped `DateTime` property still reads an `xsd:date`, as midnight UTC.** If you change it, the new
  value is written as an `xsd:dateTime`. Declare the property as `DateOnly` to keep the datatype.
- **A mapped `UriRef` property still reads an `xsd:anyURI`, if the text is an absolute IRI.** A value you
  don't change stays a literal in the store. If you change it, the new value is written as an IRI, which
  is a link to a resource. Declare the property as `AnyUri` to keep the datatype.
- **Code that tested a Virtuoso binding for `DBNull` should use `TryGetValue`.** That already worked on
  every other store.
- **A literal with the legacy datatype `xsd:boolean_` no longer reads as a `bool`.** It now reads as a
  `TypedLiteral`. Trinity wrote booleans this way only before November 2017; every listed release since
  1.0.0-rc001 writes `xsd:boolean`. If a store still holds such data, run this once per model, with the
  model's URI in place of `http://example.org/model`:

  ```sparql
  WITH <http://example.org/model>
  DELETE { ?s ?p ?o } INSERT { ?s ?p ?b }
  WHERE { ?s ?p ?o FILTER(DATATYPE(?o) = <http://www.w3.org/2001/XMLSchema#boolean_>)
          BIND(STRDT(STR(?o), <http://www.w3.org/2001/XMLSchema#boolean>) AS ?b) }
  ```

  Keep the `WITH`. Without it, the update changes nothing on most stores, and on GraphDB it removes the
  values from the model.
- **`AddProperty(property, (byte)5)` now writes an `xsd:unsignedByte`.** It used to pick the overload for
  `short` and write an `xsd:short`.
- **A custom store or resource type must implement new interface members.** `ISparqlQueryResult` has
  `GetBindings(bool)`, `GetStatements()` and `Write(...)`. `ISparqlQuery` has `GetPrologue()`. `IResource` has
  `AddProperty` and `RemoveProperty` for `AnyUri`, `TypedLiteral`, `byte` and `sbyte`. For a store derived from
  `StoreBase`, `TryBuildDeltaUpdate` is no longer static, and `SerializeTripleBlock` is replaced by
  `SerializeTriples`.
- **The package now ships a `net8.0` assembly beside `netstandard2.0`.** `DateOnly` and `TimeOnly` exist only
  in `net8.0`. On `netstandard2.0`, an `xsd:date` reads as a `DateTime` at midnight UTC, and an `xsd:time`
  as a `TypedLiteral`.
- **If you used the JSON converter to write a resource**, use
  `resource.Write(stream, RdfSerializationFormat.JsonLd)`. The output is JSON-LD, so its keys are the
  properties' IRIs, not the C# names.
- **If you used it to read one**, load the resource from its model and set the changed properties. There is
  no replacement that applies a document to a resource.
- Serializing a resource with plain Newtonsoft.Json gives the same output as before.
- **Turtle, N3, TriG, N-Triples and N-Quads documents look different.** They state the same triples, but lists
  and blank nodes are no longer abbreviated to `( … )` and `[ … ]`, and a number carries its datatype. This
  matters only if you compare the text. RDF/XML no longer abbreviates lists either.
- **Virtuoso: a JSON-LD, TriG or N-Quads document read from a stream goes into the graph you pass**, as on
  every other store, even if it names graphs of its own. To keep those names, read a TriG document from a file.
- **Virtuoso: text with an emoji that an earlier release loaded with `Read` is probably damaged in the store.**
  Only a `Read` with `update: true` of a document without blank nodes kept it. Load such documents again.
  Values written with `Commit()` are not affected.
- **Virtuoso: a blank node with a mapped type is now refused as a query subject**, for example by
  `GetResource` and `Rollback()`, as every other blank node already was.
- **A JSON-LD document that names a remote context, such as `https://schema.org/`, is refused** when it is read
  from a string, a stream or a file. The `NotSupportedException` names the URL. If you trust that context, put its
  text in `JsonLdReadOptions.Contexts` under that URL, and read with the overload that takes the options. A
  document you wrote against `JsonLdWriteOptions.ContextUrl` reads back the same way. Reading from a URL still
  fetches contexts.
- **In-memory, Fuseki, GraphDB and Oxigraph: a file is read in the format you pass.** These stores used to choose
  a parser by the file's extension, or guess one from the text, as Virtuoso never did. A file whose content does
  not match the format now fails to read. A file whose name ends in `.gz` is still decompressed, whatever format
  you pass. `LoadGraphs` chooses the format by extension, as before, and now knows `.nq`, `.rj`, `.json`,
  `.jsonld` and a `.gz` suffix. It reads a `.xml` file as RDF/XML, where these stores read it as TriX.
- **A document that uses `<< s p o >>` or `{| p o |}` is refused**, and so is writing a graph that holds a triple as
  the subject or object of another. Trinity stored and wrote both with a meaning they no longer have in RDF 1.2.
- **Virtuoso: an ordered page can now fail where it used to hold the wrong resources.**
  `GetResources<T>(offset, limit)` keeps the query's `ORDER BY`, and Virtuoso refuses to sort more than 10,000
  rows for a page (`SR353`). To page further into an order, use `model.GetPage`.

### Security

- **Reading JSON-LD fetched every remote `@context` the document named**, over HTTP, from the machine doing the
  reading ([#95](https://github.com/semiodesk/trinity-rdf/issues/95)). A document from an untrusted source, for
  example an upload to an import endpoint, chose which addresses your server sent requests to, internal ones
  included, and how the document was read. This affected strings and streams on every store, and files on the
  in-memory, Fuseki, GraphDB and Oxigraph stores. Such a document is now refused, and nothing is sent.
  ([ADR-0060](doc/adr/0060-reading-json-ld-never-fetches-a-context.md))

### Added

- **`resource.Write(stream, format)` writes a single resource** in any RDF format, JSON-LD included. The
  document holds the resource's own values, mapped and unmapped, and its links. A linked resource's values
  are not included. A literal is written as `Commit()` would write it, so one read from the store and not
  changed keeps its datatype and text. ([#51](https://github.com/semiodesk/trinity-rdf/issues/51),
  [ADR-0057](doc/adr/0057-per-resource-rdf-serialization.md))
- **JSON-LD can be compacted against a context you supply** (#89), with
  `Write(stream, format, JsonLdWriteOptions)` on a query result, a model, a resource and a keyset page. The
  context is passed as JSON text, and the document can name the URL you publish it at instead of including it.
  Nothing is fetched: a context that imports a URL you did not supply in `Contexts` is refused. A literal keeps
  its datatype and language, and the same graph gives the same bytes.
  ([ADR-0058](doc/adr/0058-json-ld-compacted-against-a-given-context.md))
- **`JsonLdReadOptions` supplies the contexts a JSON-LD document may name** (#95), for `Read` on a model or a
  store, from a stream or a string. Each context is given as JSON text under its URL, and nothing is fetched. A
  context that imports a URL you did not supply is refused, naming that URL.
  ([ADR-0060](doc/adr/0060-reading-json-ld-never-fetches-a-context.md))
- **A view can be paged by key** (#90). A `KeysetView` is two queries: a SELECT of the focus node and its key,
  and a CONSTRUCT of each node's subgraph. `model.GetPage(view, size, after)` returns the page's nodes, their
  subgraph and a cursor for the next page, which a client holds as a token (`KeysetCursor.ToString()` and
  `Parse`). Unlike an offset, a page does not shift when data changes before it, and it works on every store
  and model kind. ([ADR-0059](doc/adr/0059-views-page-by-key.md))
- **`TypedLiteral`, for a literal of any datatype** (#85). It keeps the text and the datatype verbatim. Use it
  as a mapped property type, an unmapped value, a query parameter or a LINQ constant, for example to write
  an `xsd:integer`, where an `int` writes `xsd:int`.
- **Query results can be read as exact RDF terms** (#88), without converting them to .NET values:
  - `GetBindings(exactTerms: true)` returns each term of a SELECT as a `UriRef`, `string`, `LangString` or
    `TypedLiteral`. Bound as a parameter, it is written as the same term, so it can be deleted or copied
    as it is stored.
  - `GetStatements()` returns the triples of a CONSTRUCT or DESCRIBE.
  - `Write(stream, format)` writes those triples, for example as JSON-LD. The literals are exact in every
    format. Turtle, N3, TriG, N-Triples and N-Quads write an IRI as the store returned it; the in-memory store
    and Fuseki return it normalized. RDF/XML and RDF/JSON normalize it, for example to a lower-case host, and
    JSON-LD does so only for datatypes.
- **`TimeOnly`, `byte` and `sbyte` can be used as mapped property types** (#83). They read from and write
  back as `xsd:time`, `xsd:unsignedByte` and `xsd:byte`.
- **LINQ compares a `TypedLiteral` and a `TimeOnly` as .NET does**: a literal by its text and datatype, and a
  time without its zone. A floating-point literal is compared by its value.
- **`AnyUri`, for `xsd:anyURI` literals.** It keeps the lexical form verbatim, compares ordinally, and
  writes back as `"…"^^xsd:anyURI`. It can be used as a mapped property type.
- **`DateOnly` can be used as a mapped property type** (also `DateOnly?` and `List<DateOnly>`). It reads
  from and writes back as `xsd:date`.
- **`AddProperty` and `RemoveProperty` take an `AnyUri`, a `TypedLiteral`, a `byte` or an `sbyte`, and on
  `Resource` a `DateOnly` or a `TimeOnly`**, so they can be written without a mapping.

### Removed

- **`JsonResourceConverter`, `JsonResourceSerializerSettings` and `JsonLocalizedTextConverter`**, the whole
  `Semiodesk.Trinity.Serialization` namespace. The converter could not write, and it ignored a changed
  localized text without an error.
- The package's direct reference to Newtonsoft.Json. dotNetRDF still depends on it, so it stays in your
  application's dependency graph.

### Fixed

**Links between resources:**

- **Adding a link to a collection nobody had read yet deleted all its other links on `Commit()`.** This
  affects `AddProperty` with a linked resource. The same happened to the links still missing after loading a
  large collection had failed halfway.
- **Setting a linked property without reading it first had no effect.** The next read brought the old link
  back, and `Commit()` wrote it ([#30](https://github.com/semiodesk/trinity-rdf/issues/30)). `RemoveProperty`
  on such a link did nothing.
- **`GetResources<T>()` could leave out a blank node**, depending on the order of the query's rows, on every
  store but Virtuoso. On Virtuoso such a resource lost the mark that it is a blank node, and was then written
  to a document as an IRI that names nothing.

**Reading documents:**

- **A document in the RDF-star syntax, `<< s p o >>` or `{| p o |}`, was stored as something it does not
  say.** Fuseki 6 kept one annotation block with two facts as two unrelated nodes. In memory, a read could give
  the annotation to another resource. Such a document is now refused, with a `NotSupportedException`, and
  nothing is stored. RDF 1.2 gives this syntax a new meaning, and support for it is being worked on
  ([ADR-0055](doc/adr/0055-rdf-1.2-triple-terms.md)).
- **Virtuoso could not read N-Triples, RDF/JSON, JSON-LD, TriG or N-Quads from a string, nor a JSON-LD, TriG
  or N-Quads document without a graph name from a stream**
  ([#55](https://github.com/semiodesk/trinity-rdf/issues/55)).
- **Virtuoso: reading from an http address with `update: true` replaced the graph** instead of adding to it.
- **Virtuoso: an emoji was damaged when a document was loaded**, in values and IRIs, so no query found it
  ([#76](https://github.com/semiodesk/trinity-rdf/issues/76)).
- **Oxigraph: loading a document with about one triple per subject failed with HTTP 400 if it held an emoji.**
  A list that continues into itself ended the process with a stack overflow.
- **Virtuoso: a file with a relative IRI could not be read, and a zipped file was read as plain text.** A
  relative IRI now resolves against the file, as on the other stores. `LoadGraphs` read `.jsonld`, `.nq`,
  `.json` and `.rj` files as RDF/XML there.
- **In-memory: a TriG file lost its triples without a graph name to the default graph**, kept only one of two
  graphs with the same target, and `Read` returned `null`. The triples now go into the graph you pass.

**Literals:**

- **Editing a value could leave the old one behind** (#79). A commit deleted the old value in the form
  Trinity writes, which is another RDF term if the store holds another datatype or spelling, for example
  `"7"^^xsd:integer` in an `int` property. Both values then remained. A commit now deletes the term the
  store holds.
- **A value that nobody edited could change its datatype** when a commit replaced the whole resource or
  copied it into another model.
- **After `Rollback()`, the next edit left the stored value behind.**
- **A number that was converted when it was added to a property could not be found or removed.** An example
  is a `long` in an `int` property. `HasProperty` returned `false`, and `RemoveProperty` threw.
- **Reading a query result a second time returned resources without their types**, on every store except
  Virtuoso.
- **Virtuoso: a datatype or language that was first used after the connection was opened read back as a
  plain string.**
- **An `xsd:integer` beyond the `Int32` range threw on every read** (#54). It now reads as an `Int64`, or as
  a `decimal` if it is larger still, and lands in a mapped `long` or `decimal`.
  - A value that fits is still an `Int32`, so `int` properties are unaffected.
  - On Oxigraph, a `long` that Trinity wrote above `Int32` can now be read back. Oxigraph stores every
    `xsd:long` as an `xsd:integer`.
- **One literal that its datatype could not read made the whole query throw.** Examples are an integer
  too large for any numeric type, or `"abc"^^xsd:int`. Such a value now reads as a `TypedLiteral`,
  lands among the unmapped values, and the rest of the read succeeds.
- **Virtuoso: an `xsd:date` came back shifted by the machine's UTC offset.** On a UTC+2 machine,
  `2026-09-21` read as `2026-09-20T22:00Z`.
- **A zone-less `xsd:dateTime` read as `Kind=Unspecified` in memory and as `Utc` on Virtuoso.** A caller
  converting it with `ToUniversalTime()` shifted it by the machine's UTC offset. It now reads as UTC on
  every store.
- **Virtuoso: a resource holding an `xsd:time` value could not be read.** `GetResource` threw, because
  Virtuoso handed the value back as its own `VirtuosoTimeSpan`.
- **An `xsd:anyURI` became an IRI when it was written back**, which turned it into a link to a resource.
- **Virtuoso: a computed IRI such as `DATATYPE(?o)` was bound as an OpenLink `SqlExtendedString`**, and
  an unbound variable as `DBNull`.

**Writing documents**, for `IModel.Write` and `IStore.Write`:

- **An IRI was written in its normalized form, which is another resource.** `http://example.org:80/a` came out
  as `http://example.org/a`. The five text formats now write it as spelled. RDF/XML and RDF/JSON still
  normalize it.
- **A decimal without a fraction became an integer** in Turtle, N3 and TriG, and **a blank node that links to
  itself became two** in Turtle and N3.
- **A list that continues into itself ended the process with a stack overflow** in Turtle and N3, or was never
  finished in those two and RDF/XML.
- **A document holding an emoji could not be read back.** `Write` escaped every character outside the Basic
  Multilingual Plane in a form no RDF parser accepts: in N-Triples and N-Quads always, in Turtle and N3 for
  a graph with about one triple per subject, and in their zipped variants.

**Model groups and queries:**

- **`GetResources<T>()` on a model group threw `NotImplementedException`**
  ([#56](https://github.com/semiodesk/trinity-rdf/issues/56)). It now returns every resource of the type that
  one of the group's models holds, as on a single model.
- **`CreateModelGroup(models)` returned an empty group** on a SPARQL endpoint store, and on the in-memory store
  when called through its own type rather than `IStore`
  ([#68](https://github.com/semiodesk/trinity-rdf/issues/68)). An empty group reads nothing and reports no
  error.
- **Virtuoso: a page of a query run with inference, `GetResources<T>(offset, limit)`, always threw**
  ([#73](https://github.com/semiodesk/trinity-rdf/issues/73)). The query for the page's subjects had three
  defects: it named the variable and the dataset clause as one, so it would also have read the whole store;
  it declared a prefix without its namespace; and it kept only the bare variables of the order, so
  `ORDER BY DESC(?s)` became a syntax error. Ordering the page took time quadratic in its size.
- **Virtuoso: a page of an ordered query held the wrong resources, without an error**
  ([#102](https://github.com/semiodesk/trinity-rdf/issues/102)). `GetResources<T>(offset, limit)` without inference
  dropped the query's `ORDER BY`. It now keeps it, so an ordered page takes as long as Virtuoso needs to sort: 108 ms
  at 500,000 triples. The order of the resources within the page is still not guaranteed. Some unordered pages took
  seconds, for example 1.8 s at 5,000 triples, and now take 2 to 5 ms.
  ([ADR-0031](doc/adr/0031-multimodal-query-results.md))
- **`Count()`, and a page on Virtuoso, lost the query's `PREFIX` and `BASE` lines.** Both run a query rebuilt
  from yours, which looked each prefix up among the registered ones. A prefix you declared with another
  namespace than the registered one counted or paged the wrong resources, without an error. A prefix that is not
  registered, the default prefix `:` or a `BASE` made them fail. The count was affected on every store.
- **A resource held in more than one model of a group read each list value several times** on Oxigraph,
  GraphDB and Virtuoso: twice when read by URI, which is also how a link is loaded, and four times when read by
  type. These stores return a triple once for every graph of the query that holds it. A group's reads now ask
  for distinct rows, and a single model's are unchanged. Measured with 10,000 resources, this makes a group's
  read about a fifth slower in memory; on the four servers the difference is within the noise.
- **`Count()` threw `NullReferenceException` on the in-memory store when nothing matched.** It returns 0, as
  the other stores do.
- **A CONSTRUCT written without the optional `WHERE` keyword failed when run against a model.** The model's
  `FROM` clause was put in front of the first group, which in such a query is its template.
- **On Oxigraph, reading one resource read every triple in the graph**
  ([#66](https://github.com/semiodesk/trinity-rdf/issues/66)). This affects `model.GetResource(uri)`, and
  `GetResource` on a model group. With 100,000 resources a read now takes 0.3 ms, from 99 ms, and through a group
  less than 1 ms, from about 100 ms.
- **On Oxigraph and Fuseki, reading a resource through a layered view read the whole baseline**
  ([#65](https://github.com/semiodesk/trinity-rdf/issues/65),
  [#105](https://github.com/semiodesk/trinity-rdf/issues/105)). Reading several resources by URI, and loading a
  linked resource, did the same. With a baseline of 100,000 triples, one resource now takes 0.6 ms on Oxigraph, from
  19 ms, and 3.9 ms on Fuseki, from 42 ms. ([ADR-0041](doc/adr/0041-layered-read-views.md))
- **`ListModels` on Oxigraph read every quad in every named graph.** It now reads the server's list of graphs and
  leaves out the empty ones, so it returns the same models. With 1.2 million quads in two graphs it takes 0.7 ms,
  from 1,830 ms.
- **On Oxigraph, a LINQ `member == "constant"` on a mapped string read every resource of the type**
  ([#64](https://github.com/semiodesk/trinity-rdf/issues/64)). At 100,000 resources a lookup now takes 2.3 ms,
  from 74 ms, and `Any` over a common value 0.8 ms, from 54 ms. Trinity looked for two spellings of the string,
  which only Virtuoso needs, and now asks the in-memory store, Oxigraph, Fuseki and GraphDB for one. A lookup
  through a layered view on Oxigraph or Fuseki still grows with the baseline.
  ([ADR-0051](doc/adr/0051-linq-equality-lookup.md))
- **On Oxigraph, a page of a LINQ query through a layered view read the whole baseline.** `Take(20)` over
  500,000 triples now takes 3.8 ms, from 189 ms, and `Take(1000)` 78 ms, from 182 ms. A page of more than 1,000
  resources is unchanged, and an ordered one gains little, because sorting takes most of its time.
  ([ADR-0041](doc/adr/0041-layered-read-views.md))

### Changed

- **`ISparqlQuery` has a new member, `GetPrologue()`.** The queries Trinity rebuilds from yours start with it,
  so an implementation of your own needs it. `SparqlPreprocessor.GetPrefixDeclarations()` is removed: nothing
  called it, and it left out each prefix's IRI.
- **A graph that holds a triple as the subject or object of another is not written in any format**, but refused
  with an `RdfOutputException`. TriG wrote it as `<< s p o >>`, which has another meaning in RDF 1.2, and
  JSON-LD wrote `null` in its place.
- The Fuseki test suite runs on Fuseki 6.4.0 as well as on 5.1.0. Use Fuseki 6 for a new server: support for
  Fuseki 5 will end in a later release.
- Exports in the five text formats are faster and smaller. Writing 200,000 triples takes half the time in
  Turtle and a quarter of it in N-Triples, and the Turtle file is about a third smaller.
- CI runs the `build` and `stores` jobs with `TZ=Europe/Berlin`, so that time-zone defects show up.
- The duplication check scans files of more than 1000 lines. It used to skip them without a note.

### Known issues

Open in this release:

- **Virtuoso: a large write can store nothing and report no error.** This happens to a `Commit()` of a new resource
  with a few thousand values (#72), and to `UpdateResources` or an update of your own that writes more than 10,000
  triples in one statement (#70). `Read` with `update: true` and a materialized layered view have the same limit, but
  throw.
- **LINQ over a model group returns list values several times** on Oxigraph, GraphDB and Virtuoso, if a resource is
  in more than one of its models (#115). `GetResources<T>()` and `GetResource` on the group are correct.
- **LINQ on a class without `[RdfClass]` returns resources of other types**, or none (#116). This affects only
  mappings written by hand that declare their type in `GetTypes()`.
- **Virtuoso: a LINQ string comparison through a layered view can return a resource with values missing** (#114).
  This is a defect in Virtuoso that depends on the state of the server.
- **A `#` comment in a SPARQL query makes it fail** (#99), except after the end of the query on some stores. Remove
  comments before you pass a query to Trinity.
- **Fuseki: replacing a graph percent-encodes every IRI with a character outside ASCII**, so
  `http://example.org/Müller` is not found afterwards. Reading with `update: true` is not affected. The cause
  is in dotNetRDF's connector. See [`known-test-failures.md`](doc/known-test-failures.md).
- **Oxigraph: a LINQ comparison, ordering, aggregate or projection on a value-type member fails with
  HTTP 400**, as does any caller query using `isLiteral`, `COALESCE` or 11 other builtins (#78).
- **Virtuoso converts datatypes in a commit, and deletes by value** (#92). An `int`, `short` or `byte` is
  stored as an `xsd:integer`. A mapped property reads it correctly; an untyped reader gets an `int`. Removing
  a `7` also removes a `7.0`, or a `7` of another numeric datatype, held by the same subject and predicate.
- **Virtuoso cannot search for an `xsd:time`**, as a query parameter or in LINQ, and an edit of one that is
  staged in a layered view throws.
- **A LINQ comparison on a nullable value-type member throws `NullReferenceException`** (#84).
- **Virtuoso binds a computed boolean as an `Int32`** (#80). It also **changes numbers on the server**:
  integers at or beyond 64 bits, `long.MinValue` included, and `xsd:decimal` precision (#81).
- **In-memory: `xsd:dateTime("…")` casts a zone-less value in the machine's time zone** (#82, dotNetRDF).
- **In-memory: a LINQ `Any()` that compares an element with another member of the same resource finds
  nothing** (#93, dotNetRDF).

### Corrected

- **The rc.4 upgrade note overstated one change.** It said that a `string` property over data that is
  all language-tagged "now reads `null`". On rc.3 it already read nothing, unless `Resource.Language` was
  set. Only code that set `Language` behaves differently.

## [2.0.0-rc.6] - 2026-11-23

A security release: rc.5 with its dependencies fixed. No code changed.
([ADR-0054](doc/adr/0054-vulnerable-dependency-gate.md))

**If you use any rc.5 store adapter on .NET 5 or later, upgrade.** Through
System.Security.Permissions 5.0.0, every adapter brought System.Drawing.Common 5.0.0 into your
application, and that version has a critical remote-code-execution advisory. Your project's restore
showed it; the adapters' own builds did not.

### Security

- **System.Drawing.Common 5.0.0 is gone** from every adapter's dependencies (GHSA-rxg9-xrhp-64gj,
  critical). GraphDB, Fuseki and Oxigraph no longer reference System.Security.Permissions at all.
  Virtuoso needs it for the OpenLink provider it bundles, and now references 10.0.15. From 8.0 on,
  that package's .NET dependencies no longer include System.Drawing.Common.
- **System.Text.RegularExpressions 4.3.0 is gone** from every adapter's dependencies
  (GHSA-cmhx-cq75-c4mj, high). It came from System.Data.Common 4.3.0, which no adapter needs —
  netstandard2.0 provides those types — and which is no longer referenced.
- **The `trinity-vocab` tool bundles AngleSharp 1.7.1**, not 1.4.0 (GHSA-pgww-w46g-26qg, moderate). The
  core package already overrode it; the tool did not.
- **SSH.NET 2023.0.0 is gone from the test projects** (GHSA-q939-rpr3-3284, GHSA-mggc-4xg6-vcxf, high),
  by moving them to Testcontainers 4.17.0. Test-only; no package ever shipped it.

### Changed

- CI fails when any project in the solution resolves a package with a High or Critical advisory.

### Upgrading from rc.5

- **A project that pins System.Security.Permissions below 10.0.15 gets NU1605** (package downgrade) when
  it references the Virtuoso adapter. Raise or remove the pin.
- Nothing else. An application that used System.Data.Common's types only through an adapter still has
  them: they are part of .NET itself.

## [2.0.0-rc.5] - 2026-10-05

Corrects how values are written into SPARQL and SQL text. Every literal, language tag and IRI that
Trinity writes into a query or update now goes through one serializer for its kind, and a value that
cannot be written is refused with an exception naming it, rather than written incorrectly.
([ADR-0052](doc/adr/0052-one-serializer-for-literals-and-iris.md))

The authoring model is unchanged. Three things may need attention when upgrading from rc.4:

- **Generated SPARQL text looks different.** Every literal is now double-quoted (`"Hallo"@de`, not
  `'Hallo'@de`). The queries mean the same; code or tests that compare query text must expect the new
  form.
- **Some values are now refused on every path rather than written.** These are:
  - an IRI holding a character an IRI may not contain in SPARQL (`<>"{}|^` and backtick, backslash,
    space, control characters) — percent-encode it;
  - a blank node label that is not one;
  - a malformed language tag passed to `SparqlSerializer.SerializeTranslatedString`;
  - a `LIMIT`/`OFFSET` parameter bound to anything but a non-negative integer;
  - a `FROM`/`FROM NAMED` parameter bound to anything but a `Uri`, model or resource.

  Identifiers throw `NotSupportedException` and bindings `ArgumentException`. That includes
  `Commit()`, which used to report such an IRI as a type with no serializer.
- **`XsdTypeMapper.SerializeObject` of a string returns the plain value**, without quotes.

### Fixed

- **A string value containing a newline and three apostrophes was not stored as that value.** Any value
  holding a newline was written in the long form `'''…'''`, which escapes no quotes, so `'''` inside the
  value ended the literal early and the rest was read as part of the update. Every literal is now written
  in the short double-quoted form with `\ " LF CR TAB` escaped. This affected every write and every query.
- **A value with a lone carriage return made `Commit()` throw.** **A value of several lines ending in an
  apostrophe was refused by Fuseki, and on Virtuoso was not written while no error was reported** (#50).
- **`SerializeTypedLiteral` stored a string's quotes as part of its lexical form**, and an apostrophe in
  the value ended the literal. The lexical form is now escaped like any other literal.
- **An IRI holding a `>` was not refused on every path.** Several places wrote graph and resource IRIs
  into query text without the check, so the text after the `>` was read as part of the query:
  - `Commit()`, `UpdateResource(s)` and every model read's dataset clause;
  - graph parameters and LINQ IRI terms;
  - the layered view's extension functions;
  - Virtuoso's own statements.

  All of them now write the IRI through `SerializeIriRef`. An IRI written with a `\u` escape in a
  caller's query is checked after it is decoded.
- **Virtuoso: replacing a graph whose IRI held an apostrophe also deleted the data of other graphs.** The
  graph IRI was placed between quotes in SQL; it is a command parameter now.
- **Virtuoso: `ListModels` returned a graph named with `%3E` holding a raw `>`**, because it built each
  model from `Uri.ToString()`. It keeps the `OriginalString` now.
- **Oxigraph: a stored carriage return came back from a `SELECT` as a line feed.** The store was asked
  for XML results, whose parser normalizes a raw CR to LF; it is asked for JSON results first now. The
  stored value was always exact.
- **Oxigraph: `ExecuteQuery(string)` with a query dotNetRDF cannot parse was answered in CSV**, so an
  `ASK` came back as the bare word `true` and failed to parse. It is asked for JSON results first too.
- **A parameter after `FROM NAMED` was bound as a plain value**: a string as a literal, a blank node as a
  bare label. Its graph was not recorded either, so adding the same named graph again wrote a second
  `FROM NAMED` clause, which Fuseki refuses. It is bound as a graph now.
- **Re-binding a `FROM` parameter left the previous graph recorded**, so binding the first graph again
  was refused as already set. A re-binding that is refused, because the graph is already in the
  dataset, now changes nothing, and its message names the graph.
- **A blank node with a label outside ASCII letters could make `Commit()` throw.** Examples are a
  Devanagari label, or one using another script's digits or a character outside the BMP. The label
  check now follows SPARQL's `BLANK_NODE_LABEL` exactly.
- **`SparqlSerializer.SerializeValue(new object())` threw `ArgumentNullException`** rather than
  reporting that the type has no serializer.
- **The Fuseki, GraphDB and Oxigraph packages declared no license.** Every package now declares MIT,
  as the core, Virtuoso and tool packages already did.

### Changed

- **`SparqlSerializer.SerializeTranslatedString` validates and lower-cases its tag**, as every other tag
  path already did, and refuses one that is not a language tag.
- **`SparqlSerializer.SerializeIriRef` and `RequireWritableBlankNodeLabel` are public**, so a store
  adapter can write graph names and blank node ids through the same check.

### Removed

- The uncompiled `Trinity/Stores/Virtuoso/VirtuosoSpecific.cs`, left over from when Virtuoso support
  lived in core. It was never part of a package.

## [2.0.0-rc.4] - 2026-10-01

Everything merged since `2.0.0-rc.3` (2026-08-11). That is more than a release candidate usually
carries:

- **One more change to the authoring model.** Language-tagged text is now declared by property type
  rather than set as a mode on the resource, and `Resource.Language` is gone. Most of the migration
  shows up as compile errors, but three cases do not. Read
  [Upgrading from rc.3](#upgrading-from-rc3) before anything else.
- **Two features:** Oxigraph as a fourth store backend, and layered views. A layered view reads a
  graph with a pending change applied, stages commits into that change, and accepts or discards it.
- **Fixes, most of them for defects that were already in rc.3.** The ones to know about are silent:
  they reported success while losing a write or returning a wrong answer, so nothing in a log would
  show them.
  - `Read(..., update: true)` replaced the graph instead of adding to it, on Fuseki and GraphDB.
  - On every store, a bulk `UpdateResources` that included a resource the store did not have yet
    turned every other replace in the batch into a merge. On Fuseki, a bulk write into an empty
    model wrote nothing.
  - `ModelGroup.ContainsResource` returned `true` for any blank node on any non-empty group.
  - On .NET 10, every `HashSet<Uri>` and `Dictionary<Uri, …>` ignored the fragment of a `UriRef`.
  - `inferenceEnabled: true` on the in-memory store returned results without inference.
  - Virtuoso's `ContainsModel(Uri)` returned `true` for every URI.
- **Scaling.** Reading a resource with thousands of values was quadratic, and so was reading
  thousands of resources. Both are linear now. Mapped collections on Virtuoso are no longer capped
  at a few hundred members.

### Upgrading from rc.3

- **Localized text is declared by type, and `Resource.Language` is removed.**
  ([ADR-0048](doc/adr/0048-localized-literals-typed-containers.md), superseding ADR-0027.) Setting
  `Resource.Language` moved values between the mapping and the unmapped bag. A resource therefore
  showed one language at a time, and two threads reading it in different locales corrupted each
  other's data. Now the declared type decides what a property sees:

  | Declared type | Sees |
  |---|---|
  | `string`, `List<string>` | untagged literals only |
  | `LocalizedString` | every language, one value each |
  | `LocalizedStringCollection` | every language, several values each |
  | `LangString`, `List<LangString>` | tagged literals, as raw values |

  ```csharp
  [RdfProperty(RDFS.label)]
  public partial LocalizedString Title { get; }   // get-only: mutate it, don't assign it

  article.Title["de"] = "Bericht";
  article.Title.Languages;                        // ["de", "en"]
  article.Title.Best("de-AT", "en");              // RFC 4647 lookup
  ```

  The old flag tells you what to declare. A property with `languageInvariant: true` stays `string`.
  Every other `string` property over tagged data becomes `LocalizedString`.

  The following are removed, so each use is a compile error: `Resource.Language`,
  `IResource.Language`, `Language` and `LanguageInvariant` on `IPropertyMapping` and
  `PropertyMapping<T>`, and the `languageInvariant` constructor parameters.

  **Three cases compile and then behave differently:**
  - A property still declared `string` over data that is all language-tagged now reads `null`.
    Nothing is lost. The values stay on the resource, `ListValues(property)` and the new
    `ListLanguages()` still return them, and `Commit()` does not remove them.
  - Filtering values with `.OfType<Tuple<string,string>>()` now returns nothing, because a tagged
    literal is a `LangString`. Search your code for this one.
  - Casting a value to `Tuple<string,string>` throws `InvalidCastException`. A hand-written
    `PropertyMapping<Tuple<string,string>>` is refused when its assembly is registered.
- **A mapped property typed `System.Uri` is refused when its assembly is registered.** Declare it
  `UriRef` instead. ([ADR-0025](doc/adr/0025-resource-identity-uriref-blanknodes.md)) `Uri`
  equality ignores the fragment, but in RDF `…/x#a` and `…/x#b` are different resources. The
  generator warns with **TRIN007** at build time. `MappingDiscovery.RegisterAssembly` then reports
  the property in its `AggregateException`, in Release builds too. `UriRef` derives from `Uri`, so
  the declaration is the only thing to change.
- **`IModelGroup.DefaultModel` is removed.** Nothing ever read it, so setting it had no effect.
- **`IResource` has two new members**, `ListLanguages()` and `ListLanguages(Property)`. You only
  need to add them if you implement `IResource` without deriving from `Resource`.
- **Fuseki needs version 5.x.** ([ADR-0043](doc/adr/0043-fuseki-store-revival.md)) Jena 4.x answers
  HTTP 500 to any query that names a `urn:uuid:` IRI. `CreateResource()` mints those by default, so
  such a resource could be written but never read back.

### Added

- **Oxigraph as a fourth store backend** (`Semiodesk.Trinity.Oxigraph`, `provider=oxigraph`). It
  passes the same shared store suites as Fuseki, GraphDB and Virtuoso. Oxigraph has no reasoner, so
  `inferenceEnabled: true` **throws** rather than being ignored: an answer computed without
  inference looks exactly like a correct one. Because Oxigraph is strict, it exposed three defects
  in dotNetRDF's output that the other stores tolerate: invalid RDF/XML entity declarations, Turtle
  with a byte-order mark, and a catch-all `Accept` header that lets an `ASK` come back as plain
  text. The adapter works around all three. ([ADR-0047](doc/adr/0047-oxigraph-store.md))
- **Layered read views.** `store.CreateLayeredModel(baseline, additions, removals)` reads
  `(baseline − removals) ∪ additions` and leaves the baseline untouched. Where additions and
  removals overlap, additions win. Mapped reads and LINQ apply the overlay natively, and SPARQL you
  pass in is rewritten. A query the rewriter cannot handle faithfully is refused rather than
  answered from unsubtracted data: property paths, `GRAPH`, `SERVICE`, `CONSTRUCT`/`DESCRIBE`,
  `FILTER EXISTS`, a `FROM` of your own, blank nodes and inferencing. All three graphs must be in the
  same store. ([ADR-0041](doc/adr/0041-layered-read-views.md))
- **Staged writes through a layered view.** `Commit()` on a resource read through a view stages the
  change into the additions and removals graphs. `Accept()` applies the change to the baseline, and
  `Discard()` abandons it. `Accept()` refuses a stale change, meaning one that removes a triple the
  baseline no longer holds, because applying it would merge silently. `Accept(force: true)`
  applies it anyway. ([ADR-0042](doc/adr/0042-staged-writes-and-accept.md))
- **Materialized layered views.** Pass a fourth graph and the view keeps its effective triples
  there. Queries then run natively, which lifts the rewriting refusals except graph selection, and
  makes inferencing possible. Staging keeps the graph current in proportion to the change, not the
  baseline: in memory, 0.7 ms per stage against a 31.5 s rebuild at a million triples. `Refresh()`
  rebuilds the graph and **throws** if the store wrote less than it should have. Virtuoso writes
  nothing, and reports success, when a single `INSERT … WHERE` exceeds its transaction log.
  ([ADR-0042](doc/adr/0042-staged-writes-and-accept.md))
- **RDFS inferencing in the in-memory store.** `inferenceEnabled: true` was accepted and then
  ignored. It now reasons over the RDFS schema in the graphs loaded into the store. Entailments go
  into a side graph, so `inferenceEnabled: false` still answers without them.
  ([ADR-0045](doc/adr/0045-in-memory-rdfs-inferencing.md))
- **Localized text types:** `LangString` (one tagged literal), `LocalizedString`,
  `LocalizedStringCollection`, and `ListLanguages()` on resources. LINQ queries one language at a
  time: `Where(d => d.Title["de"] == "Bericht")`. Three things are refused in a query rather than
  approximated: `Best()`, projecting a single language, and `.Count`/`.Any()` on a container.
  ([ADR-0048](doc/adr/0048-localized-literals-typed-containers.md))
- **Diagnostics:**
  - **TRIN007**: a mapped `System.Uri` property.
  - **TRIN008**: the obsolete `languageInvariant` flag.
  - **TRIN009**: a localized-text container that declares a setter.
  - **TRIN010**: an `ILocalizedText` type other than the two the engine supports.
- `Resource.IsPartiallyLoaded` is `true` when loading a mapped property failed partway. A large
  collection now loads in batches, so a store failure mid-read leaves the earlier batches in the
  collection. The exception still reaches the caller, and the next read reloads the collection.
  This property lets a caller that catches the exception tell a truncated collection from a
  complete one.
- `Uri.CanBeQuerySubject()` answers whether an identifier may be named as a query subject. It is
  named for that decision rather than for a property of the node, so a guard that asks the wrong
  question reads wrong at the call site. `IsBlankId()` remains for "is this a blank node".
- **A cross-store benchmark harness** (`benchmarks/Trinity.Benchmarks`, not shipped). Each
  BenchmarkDotNet workload pairs the mapped path with the hand-written SPARQL it stands in for, on
  all five backends, and checks that the work landed before its time counts. CI runs a
  one-iteration in-memory smoke pass, and no timing gates anything.
  ([ADR-0050](doc/adr/0050-benchmark-harness.md))

### Changed

- **A LINQ `member == "constant"` on a mapped string looks the value up instead of filtering on
  it.** The filter cannot use an index, so a point lookup grew with the model: 28.5 ms at 100k
  resources on Virtuoso, and 746 ms in memory. With the lookup, those are 1.6 ms and 0.7 ms. It is a
  trade, though. Because the lookup is evaluated before it is joined, `Any`, `First` and `Count`
  over a value that **many** resources share get slower. On Oxigraph the lookup only adds cost,
  because Oxigraph pushes the binding into neither a sub-select nor a `UNION`. A non-string literal
  with the same lexical form, such as `"5"^^xsd:int` for `== "5"`, no longer matches; a mapped
  `string` never read one anyway. ([ADR-0051](doc/adr/0051-linq-equality-lookup.md))
- **A mapped `string` in LINQ matches untagged literals only**, as it does on read. Before, this was
  true only for `==`: `StartsWith` matched tagged values, and `Select` returned them unwrapped.
- **Language tags are validated and lower-cased** when a `LangString` is constructed, so a store
  returning `de-DE` round-trips as `de-de`. The validation follows the SPARQL/Turtle `LANGTAG`
  grammar and does not check BCP 47 subtag lengths, so a long tag written by another program never
  makes a read throw. The validation also has a security purpose: a tag is written into the query
  as syntax, so an unvalidated tag taken from request data could inject SPARQL into an update.
- **The generator emits exactly the accessors a property declares**, each with its own modifiers.
  Get-only, `init` and `private set` mapped properties now compile. Before, the generator always
  emitted a bare `get` and `set`, so a get-only property was a CS9253 error.
- **`DeleteResources` on Virtuoso** now uses the same per-resource loop as the other stores. A batch
  spanning several models deletes each resource from its own model rather than throwing
  `NotSupportedException`. An empty batch does nothing rather than throwing. A batch costs one round
  trip per resource, about 1.2 s for 1500 resources.
- `Model.GetResources(IEnumerable<Uri>, …)` and the `ModelGroup` equivalent validate their arguments
  **eagerly**, at the call, rather than on the first `MoveNext()`. A caller that builds the
  enumerable and never enumerates it now gets `ArgumentException` for a type that does not
  implement `IResource`.
- `GetResource(Uri, Type, ITransaction)` refuses a blank node with `ArgumentException`, like its
  siblings. Before, the exception was wrapped in a `TargetInvocationException`.
- Without `dataset=`, the Fuseki provider now uses `ds`, Jena's conventional dataset name. Before,
  it used the literal `dataset`, which produced a store that connected, reported ready, and returned
  404 for every query.
- The SPARQL endpoint store uses dotNetRDF's `SparqlQueryClient` in place of the obsolete
  `SparqlRemoteEndpoint`. It now holds an `HttpClient`, so dispose the store when you are done
  with it.

### Deprecated

- The two-argument `RdfPropertyAttribute(string, bool)` constructor. The `languageInvariant` flag
  has no effect any more, and the generator reports it as **TRIN008**. The constructor will be
  removed in 2.1.

### Removed

- `Resource.Language`, `IResource.Language`, and `Language`/`LanguageInvariant` on
  `IPropertyMapping` and `PropertyMapping<T>`. See [Upgrading from rc.3](#upgrading-from-rc3).
- `IModelGroup.DefaultModel`.

### Fixed

#### Writes that reported success and lost data

- **`Read(..., update: true)` replaced the graph instead of adding to it on Fuseki and GraphDB.**
  Both wrote through a Graph Store `PUT`, which replaces the graph by definition, so everything it
  already held was lost. The shared test checked only the value just added, so it passed. Additions
  now go through `UpdateGraph`, as they always did on Virtuoso, and the test checks the value that
  was already there. ([ADR-0047](doc/adr/0047-oxigraph-store.md))
- **On every store, a bulk `UpdateResources` merged instead of replacing whenever the batch held a
  resource the store did not have yet.** The write put every resource's pattern in one `OPTIONAL`
  block. A subject with no triples gave the whole block no solutions, so every `DELETE` was skipped
  while the `INSERT` still ran. Every other resource then kept its old values next to its new ones.
  A single-valued mapped property shows only one of them, so the damage was invisible through the
  mapping. Subjects are now bound with `VALUES`. The same block also cost the product of the
  resources' triple counts rather than their sum: six resources with six triples each took 1374 ms,
  and twenty now take 6 ms.
- **A bulk write into a model that holds no triples was silently lost on Fuseki.**
  `UpdateResources` scoped its updates with `WITH <g>`. On Jena, a graph-scoped modify against a
  graph with no triples matches nothing, applies nothing, and still answers success. So every
  resource in the batch vanished, at any batch size, with HTTP 204 in reply. Every `DELETE`/`INSERT`
  template in `StoreBase` now names its graph with `GRAPH` instead, and the store creates that graph
  as it inserts. `CREATE SILENT GRAPH` is not an alternative, because Jena has no empty named graphs;
  this was measured. The same scoping was in the singular `UpdateResource` and in the shared delta
  builder, so the defect went beyond bulk writes. All of them are fixed together.
- **A whole-resource write duplicated blank-node-valued links** on the in-memory store, Fuseki and
  GraphDB. A SPARQL modify instantiates its `INSERT` template once per solution and mints a fresh
  blank node each time. A resource with six existing triples therefore gained six links, to six
  empty nodes. The insert is now its own `INSERT DATA` operation, which also makes the cost linear:
  1000 resources went from 1870 ms to 66 ms. Virtuoso was not affected.
- **`VirtuosoStore.UpdateResources` is removed rather than fixed.** It was a copy of the base method
  that differed only in clause order, so it silently missed the fixes above. Virtuoso now inherits
  the base method, and its suite passes without the copy.
- **Virtuoso's `DeleteResources` deleted nothing past about 950 resources.** Its override built one
  `FILTER` for the whole batch. Virtuoso refused the statement, and the adapter swallowed the error
  ([#50](https://github.com/semiodesk/trinity-rdf/issues/50)). The override is gone (see Changed).
- **`Read(stream, ..., leaveOpen: true)` closed the caller's stream on every store**, because
  disposing a plain `StreamReader` also closes the stream beneath it.

#### Wrong answers

- **`ModelGroup` accepted blank nodes as query subjects and answered wrongly.** `ContainsResource`,
  `GetResource` and `GetResource<T>` had no guard. `ContainsResource` interpolates the identifier
  into a triple pattern, where a bare `_:b0` is a fresh variable rather than a reference. It
  therefore matched any subject and returned **`true` for any non-empty group**. The other two
  leaked a raw `RdfParseException` out of the query layer. All three now use the same guard as
  `Model`.
- **`UriRef` ignored its fragment on .NET 10.** .NET 10 added `IEquatable<Uri>` to `System.Uri`, and
  `EqualityComparer<T>.Default` prefers that interface. As a result, every `HashSet<Uri>`,
  `Dictionary<Uri, …>`, `Contains` and `Distinct` compared `UriRef`s without their fragment. The core
  library targets netstandard2.0, so a consumer was affected just by running on .NET 10, without
  recompiling. `UriRef` now implements `IEquatable<Uri>` and declares `==`/`!=`. One case cannot be
  fixed: after `Uri a = someUriRef;`, the expression `a == b` binds to `Uri`'s operator at compile
  time. TRIN007 and the registration check exist for that case.
  ([ADR-0025](doc/adr/0025-resource-identity-uriref-blanknodes.md))

  The same change fixed these:
  - `UriRef` can now be a mapped type. Before, `PropertyMapping<UriRef>` threw in Debug builds, and
    writing a `UriRef` value threw "No serialiser available".
  - The LINQ translator could drop an `rdf:type` constraint, which loosened the query.
  - `Resource.Equals` now compares `OriginalString`. It used to disagree with `GetHashCode` on every
    runtime.
  - LINQ now writes IRIs the same way the write path does. Before, it went through `AbsoluteUri`,
    which threw on a blank node.
  - `select x.Uri` no longer throws `Unsupported projection`.
- **`ContainsModel(Uri)` was wrong on two stores.** Virtuoso returned `true` for every URI. It
  counted the rows of an `ASK`, which always has exactly one row, instead of reading the answer.
  Fuseki returned `false` for every URI, because it discarded the result of its check. The
  in-memory store returned `true` for `null`.
- **Fuseki adapter fixes:**
  - `CreateModelGroup(params IModel[])` returned an empty group.
  - `IsReady` stayed `true` after `Dispose`.
  - A connection string with a password but no user name lost its credentials.
- **`GetResource<T>` on GraphDB could return a different resource.** GraphDB's `DESCRIBE` also
  returns the triples that point *at* the subject. For a subject with no triples of its own, the
  answer held only its referrers, and `GetResource<T>` returned the first resource in the answer
  without checking its IRI. It now returns only the resource asked for, and throws
  `ArgumentException` when that resource is not in the answer.
- **`GetResources` with an empty or `null` subject set no longer reads the whole model.** On `Model`
  the constraint was omitted, leaving `SELECT ?s ?p ?o WHERE { ?s ?p ?o. }`, which loaded every
  triple in the model as resources. `ModelGroup` had no guard at all. An empty set produced the
  invalid `FILTER ( )`, and `null` threw `NullReferenceException`. Both now return an empty result
  without issuing a query.
- **Language-tagged values had several defects caused by `Resource.Language`**, which are fixed by
  removing it:
  - `GetValue(Property)` returned a tuple whose value was `null`.
  - `HasProperty(p, v, "DE")` returned `false` after `AddProperty(p, v, "DE")`.
  - A difference in tag case produced spurious `DELETE`/`INSERT` pairs on `Commit()`.
  - LINQ `Select(p => p.Name)` threw `InvalidCastException` whenever another resource had a tagged
    value on the same predicate.
- **An `ASK` query containing a sub-select was misread.** The preprocessor took the query form from
  the inner `SELECT`, and it inserted the model's `FROM` at a position where dotNetRDF refuses it.

#### Errors

- **A percent-encoded subject IRI no longer breaks the query.** The query builder used
  `Uri.ToString()`, which returns the *display* form and unescapes percent-encoding. Where the
  unescaped character is one that SPARQL forbids in an `IRIREF` (`%20` and `%3E` were measured),
  the query became a parse error: `RdfParseException: Illegal white space in URI`. That error took
  every other subject in the query down with it. Subjects are now serialized through
  `SparqlSerializer.SerializeUri`, which uses `OriginalString`. An audit found the same defect in
  three more places, all now fixed:
  - the `?s a <type>` constraint in `Model.GetResources<T>()`;
  - the `PREFIX` line injected into every query that uses a registered prefix;
  - the datatype IRI of every typed literal written.

  This is unrelated to the .NET 10 `Uri` change above. It is in serialization, not identity, and it
  behaves the same on .NET 8 and .NET 10.
- **An IRI that cannot be written verbatim is refused, and the error names it.** Before, it became an
  `RdfParseException` inside an unrelated batch. `SerializeUri` serializes from `OriginalString` and
  deliberately **not** from `AbsoluteUri`. `AbsoluteUri` would normalize host case, ports, dot
  segments and percent-encoding case. Trinity compares and hashes resources on the exact
  `OriginalString`, so normalizing would break de-duplication in mapped collections and drop LINQ
  rows.
- **A blank-node-valued link no longer breaks the read of its whole collection.** No SPARQL query
  can address a blank node by its label: it is not a legal `VALUES` operand, and in a query it is a
  variable rather than a reference. The old code wrote it as the invalid relative IRI `<_:0>`,
  which failed the query for every other subject in it. Blank ids are now skipped, and
  `ResourceCache` materializes them as unresolved resources, so the link still appears in its
  collection with its identity. Removing such a link still fails; see Known issues.
- **Blank-node handling no longer confuses how a node is spelled with whether it is blank.**
  Virtuoso returns blank nodes as `nodeID://b10000`. These are flagged as blank ids, but they are
  absolute IRIs. Deciding *serialization* on the flag wrote them without brackets and broke writing
  them at all; serialization now decides on the spelling. Deciding *whether an identifier may be
  named as a query subject* on the `IsBlankId` property alone missed a caller-built
  `new UriRef("_:0", UriKind.RelativeOrAbsolute)` and let a bare label into a query. That decision
  now goes through `Uri.CanBeQuerySubject()`, which refuses every blank node on every store. The
  refusal is uniform on purpose. Virtuoso's identifiers look addressable, and `ContainsResource`
  finds them. But `GetResource` binds the subject, and a bound IRI never matches a blank-node
  subject. Allowing them would add a capability that half works on one backend and does not exist
  on the others.
- `PREFIX` declarations and datatype IRIs are always written in brackets. They used the term
  serializer, which writes a blank node label without brackets.
- A `null` URI is reported as `null`. For a while, the guards told a caller who passed `null` that
  the identifier was a blank node.
- `Model.GetResources` no longer throws `NullReferenceException` on the `null` entries that a
  missing `rdf:type` can produce. This matches `ModelGroup`.
- **TriG read from a file returned `null` on Fuseki and GraphDB**, after it had written the data.
  Callers took the `null` as a failure.
- **TriG read from a string or stream was not parsed on GraphDB.** Each backend had its own copy of
  the format switch, and GraphDB's copy had no TriG case, so the document went to the RDF/XML
  parser. The switch is now shared as `StoreBase.TryParse`. The same change makes `https` URLs work
  when reading a graph from a URL. GraphDB, Virtuoso and the in-memory store accepted only `http`
  and returned `null` for `https`.
- **GraphDB parsed an `application/xml` query response twice.** After the fallback parser
  succeeded, a second parser ran over the stream it had already consumed.

#### Scaling

- **Mapped collections are no longer capped at a few hundred members on Virtuoso.**
  `IModel.GetResources(IEnumerable<Uri>, Type, ITransaction)` performs the bulk lazy load under
  *every* mapped-property dereference. It constrained its subjects with an equality chain:
  `FILTER(?s = <a>||?s = <b>||…)`. Virtuoso parses that chain as nested pairs, and its SPARQL
  compiler limits the nesting depth. Past that limit, every read of such a collection failed with
  `SP031: The nesting depth of subexpressions exceed limits of SPARQL compiler`. **So did every
  write**, because `Add`, `Remove` and `Link` read the collection before changing it. Subjects are
  now bound with `VALUES`, in batches of 1000.

  On Virtuoso 7.2.12 and 7.2.14, through the real store path, the chain compiled 1024 subjects and
  failed at 1025, while `VALUES` compiles 4094. The limit is a compile-time constant of the server
  build (one consumer hit it at 157), and `ThreadStackSize` does not change it. That is why the
  chain was removed rather than split into chunks. Reads also got faster at every size: 28 ms
  instead of 132 ms at 300 subjects, and 83 ms instead of 957 ms at 1000. `Model`, `ModelGroup` and
  layered views share one implementation of this read (`BulkResourceReader`).
  ([ADR-0046](doc/adr/0046-bulk-subject-binding-with-values.md))
- **`GetResource<T>` was quadratic in the resource's own number of triples.** There were two causes.
  The graph result was read by position, and dotNetRDF's triple collection has no indexer, so each
  lookup enumerated the collection from the start. Separately, the in-memory store described the
  subject once for each triple it had. A resource with 2000 links took 1.5–1.8 s and about 3 GB on
  the in-memory store, Oxigraph and Fuseki, and 26 s and 15.6 GB on GraphDB. It now takes
  60–120 ms and about 40 MB. Virtuoso has its own result reader and was not affected.
- **Reading N resources was quadratic, on every store.** Both result readers searched a `List`
  before emitting each resource. `GetResources<T>()` of 32,000 resources on Virtuoso went from
  14.3 s to 0.91 s.
- **Virtuoso's `DeleteResource` scanned the whole graph.** Its override filtered `?s ?p ?o` instead
  of binding the resource, so each delete grew with the model, to 36 ms at 64k resources. It now
  binds the resource and stays at about 0.8 ms.

### Known issues

Open at release. Several are on Virtuoso and are **silent**: the adapter's direct-query path
swallows the server's error ([#50](https://github.com/semiodesk/trinity-rdf/issues/50)), so a
refused write reports success.

- Virtuoso: a single statement over 10,000 entries is refused. `Read` of more than about 10k triples
  throws, while `Refresh()` of a large materialized view, a large `UpdateResources` batch, and any
  large update write nothing.
  ([#70](https://github.com/semiodesk/trinity-rdf/issues/70))
- Virtuoso: `Commit()` of a new resource with a few thousand values writes nothing.
  ([#72](https://github.com/semiodesk/trinity-rdf/issues/72))
- Virtuoso: some update paths write graph and resource IRIs without `SerializeUri`, so an IRI with a
  space or `>` in it is not updated. ([#75](https://github.com/semiodesk/trinity-rdf/issues/75))
- Virtuoso: an inferenced, paged `GetResources<T>(offset, limit)` always throws.
  ([#73](https://github.com/semiodesk/trinity-rdf/issues/73))
- Virtuoso: `Read(string, …)` cannot parse N-Triples, and it treats JSON-LD, TriG and N-Quads
  content as a file name. ([#55](https://github.com/semiodesk/trinity-rdf/issues/55))
- Virtuoso: an equality lookup does not find a string with an emoji that was loaded through Turtle.
  ([#76](https://github.com/semiodesk/trinity-rdf/issues/76))
- An `xsd:integer` outside the `Int32` range throws `OverflowException` on read, on every store.
  Oxigraph stores every `long` as such an integer.
  ([#54](https://github.com/semiodesk/trinity-rdf/issues/54))
- An upper-case host in an IRI loses its case. On Fuseki, GraphDB and Virtuoso this includes graph
  names, so a `Read` into `http://Example.org/g` appears to vanish.
  ([#53](https://github.com/semiodesk/trinity-rdf/issues/53))
- A singular `Commit()` of a hand-constructed resource merges it into the stored one instead of
  replacing it. ([#49](https://github.com/semiodesk/trinity-rdf/issues/49))
- `JsonResourceConverter` does not round-trip localized containers, so a JSON edit to one is lost.
  JSON-LD is not affected. ([#51](https://github.com/semiodesk/trinity-rdf/issues/51))
- `ModelGroup.GetResources<T>()` throws `NotImplementedException`.
  ([#56](https://github.com/semiodesk/trinity-rdf/issues/56))
- `CreateModelGroup(params IModel[])` returns an empty group on `SparqlEndpointStore`, and on
  `dotNetRDFStore` unless it is called through `IStore`.
  ([#68](https://github.com/semiodesk/trinity-rdf/issues/68))
- Removing a **blank-node-valued** link still fails, because a blank node is not legal in a SPARQL
  `DELETE` template. The read half is fixed and covered. The write half is still quarantined as
  `ResourceWriteSemanticsTest.CanRemoveBlankNodeValuedLink`. See
  [`doc/known-test-failures.md`](doc/known-test-failures.md) and
  [ADR-0039](doc/adr/0039-resource-write-semantics.md).

## [2.0.0] - unreleased

2.0 is a deliberate breaking release. See [`README.md`](README.md) for the full migration notes.

### Changed

- **Breaking: mapped classes and their `[RdfProperty]` properties must now be `partial`**
  (C# 13 / .NET 9+). Mapping is produced by a Roslyn source generator that ships inside the package
  as an analyzer; the `cilg` IL weaver and its MSBuild targets are gone, so builds are cross-platform
  with no post-build tooling. ([ADR-0013](doc/adr/0013-replace-il-weaving-with-source-generator.md))
- **Breaking: the configuration subsystem was removed** — `ontologies.config`/`app.config` loading,
  `InitializeFromConfiguration` and `CreateStoreFromConfiguration`. Seed graphs with `store.Read` or
  `store.LoadGraphs(...)`, register vocabularies via `OntologyDiscovery`, and create stores from a
  connection string. ([ADR-0011](doc/adr/0011-configuration-model.md))
- **Breaking: vocabulary classes are generated author-time and committed**, by the
  `Semiodesk.Trinity.Vocabulary.Tool` dotnet tool (`trinity-vocab`), replacing the net4x
  `Trinity.OntologyGenerator`. ([ADR-0014](doc/adr/0014-ontology-generator-modernization.md))
- Target frameworks are netstandard2.0 (libraries) and net8.0 (tools and tests); dotNetRDF upgraded
  to 3.5.2; the LINQ provider was rebuilt in-house and re-linq retired.
  ([ADR-0015](doc/adr/0015-modernize-target-frameworks-and-ci.md),
  [ADR-0038](doc/adr/0038-upgrade-dotnetrdf-3.md), [ADR-0037](doc/adr/0037-linq-provider-rebuild.md))
- **Breaking: language-tagged text is declared by property type** (`string`, `LocalizedString`,
  `LocalizedStringCollection`, `LangString`), and `Resource.Language` and the `languageInvariant`
  flag are removed. ([ADR-0048](doc/adr/0048-localized-literals-typed-containers.md))
- **Breaking: a mapped `System.Uri` property is refused at registration**; declare it `UriRef`.
  `IModelGroup.DefaultModel` is removed. ([ADR-0025](doc/adr/0025-resource-identity-uriref-blanknodes.md))

### Added

- Layered read views with working-copy semantics — `(baseline − removals) ∪ additions` — including
  staged writes, `Accept`/`Discard`, and optional materialization.
  ([ADR-0041](doc/adr/0041-layered-read-views.md), [ADR-0042](doc/adr/0042-staged-writes-and-accept.md))
- `Commit()` writes a per-value delta instead of rewriting the whole resource, so concurrent writers
  touching different values no longer erase each other.
  ([ADR-0039](doc/adr/0039-resource-write-semantics.md))
- Fuseki is a first-class backend, and Oxigraph a new one. All four store suites run in CI against
  Dockerized servers. ([ADR-0043](doc/adr/0043-fuseki-store-revival.md),
  [ADR-0044](doc/adr/0044-store-suites-green-and-in-ci.md), [ADR-0047](doc/adr/0047-oxigraph-store.md))
- In-memory RDFS inferencing. ([ADR-0045](doc/adr/0045-in-memory-rdfs-inferencing.md))

### Fixed

- `UriRef` identity survives .NET 10, which added `IEquatable<Uri>` to `System.Uri` and thereby made
  every `HashSet<Uri>`/`Dictionary<Uri,…>` fragment-blind without a recompile.
  ([ADR-0025](doc/adr/0025-resource-identity-uriref-blanknodes.md))

[Unreleased]: https://github.com/semiodesk/trinity-rdf/compare/v2.0.0-rc.7...develop
[2.0.0-rc.7]: https://github.com/semiodesk/trinity-rdf/releases/tag/v2.0.0-rc.7
[2.0.0-rc.6]: https://github.com/semiodesk/trinity-rdf/releases/tag/v2.0.0-rc.6
[2.0.0-rc.5]: https://github.com/semiodesk/trinity-rdf/releases/tag/v2.0.0-rc.5
[2.0.0-rc.4]: https://github.com/semiodesk/trinity-rdf/releases/tag/v2.0.0-rc.4
