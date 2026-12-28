# RDF 1.2 support in Trinity — research report

Date: 2026-11-23. Measured against `develop` at `57a6101`, dotNetRDF 3.5.2, Apache Jena Fuseki 6.3.0.
The decision that follows from this report is [ADR-0055](adr/0055-rdf-1.2-triple-terms.md).

## Measured again on 2026-12-22

`develop` had moved on by 85 commits and rewritten the result reader, the RDF writer and the document reader
(ADR-0056 to ADR-0060), so the probes were run again on `110827b`. **Every finding held.** The rest of this
report is as it was written in November: its line numbers are those of `57a6101`, and S4, S5 and S6 have been
fixed since, by work item 2 of the ADR. L4 and L5 were fixed on 2026-12-28, by work item 3.

| What | Result (**M**) |
|---|---|
| Fuseki 6.4.0, released 2026-12-16 | Answers the requests of `wire1.sh` and `wire2.sh` exactly as 6.3.0 does, in memory and in TDB2. |
| A published image | `secoresearch/fuseki` has 6.3.0 and 6.4.0 now, with the endpoint layout Trinity needs. It ships a read-only dataset named `ds`, so a fixture has to use another name. This replaces §2.1's "no usable image". |
| The store suite, larger by now | 822 passed, 1 skipped, 0 failed on 5.1.0, 6.3.0 and 6.4.0 alike. |
| dotNetRDF | Still 3.5.2. |
| Oxigraph 0.5.14 | Accepts and writes the same RDF 1.2 text as Fuseki 6: `<<( … )>>` in Turtle, TriG, N-Triples and N-Quads, `parseType="Triple"` in RDF/XML. `<<(` is one token there too. `DESCRIBE` leaves reifiers out as well. Uploads of the annotation syntax keep one reifier per block. **Asked for JSON-LD, it answers HTTP 200 with an error sentence as the body** (`oxigraph-wire.out`). This closes the open point in §8. |

New since November, in the interfaces added since:

| # | Operation | What happens |
|---|---|---|
| S10 | `resource.Write(…)` of a reifier | The document leaves out `rdf:reifies`, without an error. `GetBindings(exactTerms: true)` answers `null` for a triple term, like S1. |
| L10 | `GetStatements()` and `Write(…)` on the result of a SELECT that holds a triple term | `ArgumentNullException` with the parameter name `obj`, which says nothing about the cause. |

Two defects in Jena to know about, both **R**. TDB2 since 5.1 does not delete an `xsd:decimal` that was stored
in a non-canonical form (<https://github.com/apache/jena/issues/4459>). That was fixed on 2026-12-06, so
presumably in 6.4.0 (**A**). And 6.2.0 to 6.4.0, with the issue still open, can return
wrong rows for a `FILTER(?a = ?b)` over a `UNION` whose branches each bind one of the two variables
(<https://github.com/apache/jena/issues/4499>). The store suite does not show it; whether a LINQ query or a
layered view can produce that shape was not examined.

## Summary

| Level | Verdict |
|---|---|
| 1. Compatibility: existing behaviour against Fuseki 6, RDF 1.1 data | **Holds today.** The Fuseki store suite passes unchanged against 6.3.0: 372 passed, 1 skipped, 0 failed, the same as against the pinned 5.1.0. Only the test fixture needs work: no usable image exists and the admin API is closed by default. |
| 2. Low-level RDF 1.2: triple terms, reifiers and annotations through raw SPARQL, bindings, import and export | **Not available today, and reachable without upstream changes** for SPARQL and N-Triples. Turtle and TriG *import* in RDF 1.2 syntax cannot be bridged inside Trinity at reasonable cost. |
| 3. Mapping | Proposal only; two designs are in the ADR. |

The owner's assumption, *a lower-level abstraction first, mapping later*, holds, with three corrections:

1. **The mapping layer cannot stay ignorant of this data, because it already reads and writes it, and
   today it does so wrongly without reporting anything.** A triple term is dropped from a resource, arrives
   as `null` in a binding, is deleted by a whole-resource write, and an imported annotation block is split
   into unrelated reifiers. Level 2 has to include those fixes. They are in the shared read and write
   paths, not in the mapping attributes.
2. **Nothing ties an annotation to the lifetime of its edge.** Removing a mapped edge, deleting a
   resource, or staging either through a layered view leaves the reifier and its facts behind. RDF 1.2
   specifies it that way, so level 2 cannot fix it; the pilot has to manage it until level 3.
3. **Reifiers have to be named with IRIs.** The annotation syntax creates a blank-node reifier unless told
   otherwise, and editing a blank-node reifier through Trinity creates a second, unrelated node.

## How to read this report

Every finding is marked:

- **M** measured: a probe was run. The probe and its captured output are named.
- **R** read: from a file and line, or a URL.
- **A** assumed: with what would confirm it.

The probes are in [`tests/probes/rdf12/`](../tests/probes/rdf12/README.md), outside the solution, the
suites and CI. They are under `tests/` and not `doc/` because the duplication and coverage gates count
every `.cs` file that `.jscpd.json` does not ignore as product code (`.github/scripts/changed_lines.py:88-99`),
and `tests/**` is ignored. Captured output is in `tests/probes/rdf12/results/`, referred to below by file
name only.

## 1. Specifications

All **R**, fetched 2026-11-23. `TR/x` is `https://www.w3.org/TR/x/`.

**Nothing is a Recommendation.** RDF 1.2 Concepts and Semantics are Candidate Recommendation Drafts
(16 Nov 2026 and 24 Sep 2026; CR snapshot 7 Apr 2026). Every concrete syntax (Turtle, N-Triples, N-Quads,
TriG, RDF/XML) and all of SPARQL 1.2 (Query, Update, Protocol, results JSON, XML and CSV/TSV, Graph Store
Protocol) are Working Drafts dated between 25 Oct and 22 Nov 2026. The working group charter ends
30 Apr 2027 and its own timeline has already slipped. The N-Triples transition to CR has been blocked
since March 2026 on a TAG review of versioning and error handling
(<https://github.com/w3c/transitions/issues/787>). No feature is marked at risk. JSON-LD has no draft for
triple terms; its charter plans a Recommendation for the end of 2027.

What a client library has to know:

| Topic | RDF 1.2 | Community-group RDF-star (2021) |
|---|---|---|
| Where a triple may be a term | Object position only (TR/rdf12-concepts §3.1). | Subject or object. |
| `<<( s p o )>>` | A **triple term**. | Does not exist. |
| `<< s p o >>` | A **reified triple**: sugar for a reifier `r` with `r rdf:reifies <<( s p o )>>`. It does not assert `s p o`. A fresh blank node is the reifier unless `~ id` names one (TR/rdf12-turtle §6.5). | A quoted-triple term. |
| `s p o {| q z |}` | Asserts `s p o`, and states `q z` about a **reifier** of it. | Asserts `s p o`, and states `q z` about the quoted triple as a subject. |
| `~ id` | Names the reifier. Several are allowed after one triple. | Does not exist. |
| Reifier to triple | Many to many. One reifier may reify several triples and one triple may have several reifiers. | Not applicable. |
| Functions | `TRIPLE`, `SUBJECT`, `PREDICATE`, `OBJECT`, `isTRIPLE`, and new `LANGDIR`, `hasLANG`, `hasLANGDIR`, `STRLANGDIR`. | The first five. |
| SELECT results | JSON `{"type":"triple","value":{"subject":…,"predicate":…,"object":…}}`. XML `<triple><subject/><predicate/><object/></triple>`. | The same encoding. |
| Version announcement | `VERSION "1.2"` or `@version "1.2" .` in Turtle, TriG and SPARQL; `VERSION` in N-Triples; a `version` media-type parameter. "The version announcement is a hint; parsers are not required to reject features that are outside the announced version." | None. |

Other points that reach a client:

- **Nothing cascades.** "Inserting a triple containing a triple term does not automatically assert the
  triple represented by that term", and the same in both directions for deletion (TR/sparql12-update).
- **Blank nodes are not allowed in `DELETE` templates, `DELETE WHERE` or `DELETE DATA`**, so an anonymous
  `<< s p o >>` or a bare `{| |}` cannot be deleted by name. "DELETE DATA cannot delete a reifying triple
  whose subject is a blank node" (TR/sparql12-update §3.1.2).
- **`DESCRIBE` says nothing about reifiers.** Whether reifying triples come back is implementation-defined
  (TR/sparql12-query §16.4, informative).
- **Base direction.** A literal may carry a direction: `"abc"@en--ltr`, datatype `rdf:dirLangString`. The
  token after a literal is now `LANG_DIR ::= '@' [a-zA-Z]+ ('-' [a-zA-Z0-9]+)* ('--' [a-zA-Z]+)?`. The
  language tag itself is unchanged; the direction is a second part. In results it is the key `its:dir`
  (JSON) or the attribute `its:dir` (XML).
- **A pattern with a triple term as its subject is legal SPARQL and matches nothing.**
- The documents disagree in places: the working group's publications page still describes N-Triples as
  allowing quoted triples as subject, and SPARQL Query §15.1 calls `<< … >>` "triple terms".

Stable enough to build on: the abstract model (in CR), `rdf:reifies`, the punctuation, and the
JSON and XML result encodings, which have not changed since 2021. Still moving: version directives and
error handling.

## 2. Jena 6

### 2.1 What changed between 5.1.0 and 6.3.0

| Change | Evidence | Effect on Trinity |
|---|---|---|
| Latest release is 6.3.0, announced 22 Nov 2026. Jena 6 needs Java 21. | **R** <https://jena.apache.org/download/> | Fixture image only. |
| No image for 6.3.0. `stain/jena-fuseki` stops at 5.1.0 (2024-07-31, dormant). `secoresearch/fuseki` has 6.0.0 to 6.2.0, with a preconfigured dataset and its own endpoint layout. There is no `apache/jena-fuseki`. | **M** Docker Hub tag API, 2026-11-23 | The fixture has to build an image. `fuseki6/build.sh` does it from the official tarball. |
| The admin API is restricted to localhost by default. `ADMIN_PASSWORD` was a feature of stain's image, not of Jena. | **M** `POST /$/datasets` answers 403 "only localhost access allowed" on a stock server. **R** default `shiro.ini` | The fixture needs its own `shiro.ini`, or has to create the dataset on the command line. |
| `POST /$/datasets` no longer accepts an assembler file. The form `dbType=mem&dbName=…` still works. | **M** 200 for the form, 400 "Service configuration from an upload file not supported" for a file (`shacl.out`). **R** removed in 5.5.0, <https://github.com/apache/jena/issues/3346> | The existing fixture uses the form, so it is unaffected. A SHACL endpoint cannot be added over HTTP (§2.4). |
| Endpoints of an admin-created dataset: `query`, `sparql`, `update`, `data`, `get`, plus `upload`. | **M** `GET /$/datasets` | None. |
| Default formats: SELECT and ASK answer JSON, CONSTRUCT and DESCRIBE answer Turtle, a Graph Store GET answers Turtle. | **M** `wire1-mem.out` (requests without `Accept`). **R** unchanged in source since 5.1.0 | None. |
| The WAR, `jena-fuseki-webapp` and `jena-permissions` are retired; TDB1 is deprecated. The tarball no longer has `webapp/`, `bin/s-*` or the `fuseki` init script. | **R** 6.0.0 announcement, <https://lists.apache.org/thread/8kd5zptnp1c1kb098djwgz1hhqd77z52> | None. Trinity uses none of them. |
| The IRI parser is now `jena-iri3986`. Scheme-specific violations, `urn:uuid:` included, are warnings. | **R** 5.3.0 and 6.0.0 announcements. **M** the suite, which mints `urn:uuid:` IRIs, passes | None found. |
| Since 6.2.0 a surrogate pair written as `\u` escapes is refused in Turtle and SPARQL. | **R** 6.2.0 announcement | None. Trinity never writes `\u` (ADR-0052). |
| Open defect in 6.3.0: a SPARQL update whose body cannot be read completely can commit the operations parsed so far and report success. | **R** <https://github.com/apache/jena/issues/4428> | Worth knowing for the pilot. Not specific to Trinity. |

**The suite, measured.** `tests/probes/rdf12/fuseki6-suite.sh`, removed since, copied `tests/Trinity.Tests.Fuseki` to a
temporary directory, replaced the one line naming the image, and ran it. Result against
`trinity-probe/fuseki:6.3.0`: **372 passed, 1 skipped, 0 failed** (`fuseki6-suite.out`). The pinned suite,
run the same day against `stain/jena-fuseki:5.1.0`: 372 passed, 1 skipped, 0 failed. Nothing Trinity sends
in that suite is rejected by Jena 6. The suite runs against an in-memory dataset, as it does today; TDB2
was measured separately with raw requests (§2.2).

### 2.2 RDF 1.2 in Jena 6.3.0, measured

Jena switched from the community-group model to RDF 1.2 in 5.4.0, experimentally, and called it complete
in 6.1.0: "This version of Jena has support for RDF 1.2 syntax, input and output … SPARQL 1.2 query, update
and result set formats are up-to-date" (**R**
<https://lists.apache.org/thread/73m3r8tk42hky9tkc5tfwpgyt0opq399>). The old page is archived and opens
with "This is not RDF 1.2" (**R** <https://jena.apache.org/documentation/archive/rdf-star-cg.html>). No
documentation says whether TDB2 stores triple terms. The measurements below settle it.

All **M**, `wire1.sh` and `wire2.sh`, run against an in-memory dataset and a TDB2 dataset.

| Question | Result |
|---|---|
| Do triple terms and reifiers survive a round trip? | Yes, in both datasets. The two outputs differ only in blank node labels and row order (16 lines of `wire1`, none of `wire2`, after normalising). |
| Does TDB2 persist them? | Yes. After `docker restart` the graph is intact, including a nested triple term, a blank node and a literal inside a triple term, and base-direction literals (`tdb2-restart.out`). |
| Is the reified triple asserted? | Only by the annotation form. `:a :calls :b {| … |}` asserts `:a :calls :b`. `<< :a :knows :c ~ :r1 >> :confidence 0.9` does not assert `:a :knows :c`. |
| SELECT, JSON | `{"type":"triple","value":{"subject":{…},"predicate":{…},"object":{…}}}`. The response's content type carries no `version` parameter. |
| SELECT, XML | `<triple><subject>…</subject><predicate>…</predicate><object>…</object></triple>` |
| SELECT, TSV and CSV | `<<( <http://ex/a> <http://ex/calls> <http://ex/b> )>>`; in CSV the outer IRIs are bare. |
| CONSTRUCT and Graph Store GET, Turtle and TriG | Always the explicit form: `rdf:reifies <<( … )>>`. Jena never writes `<< >>`, `{| |}` or `~`, writes no `VERSION` line and no prefixes. |
| N-Triples and N-Quads | `<<( … )>>` in object position. |
| RDF/XML | `<rdf:reifies rdf:parseType="Triple">` around an `rdf:Description`. |
| JSON-LD | **Fails.** CONSTRUCT answers 500, a Graph Store GET answers 406: "Exception while writing JSON-LD 1.1". |
| `DESCRIBE <subject>` | The subject's own triples. **Its reifiers are not included.** `DESCRIBE <reifier>` returns the reifier with its `rdf:reifies` triple. |
| `Accept: text/turtle; version=1.1` | Ignored. The answer still holds triple terms. |
| Uploads | Turtle 1.2 (annotation, `~`, `VERSION "1.2"`, the `version=1.2` parameter), N-Triples 1.2 and RDF/XML with `parseType="Triple"` are all accepted. A triple term as subject is refused in N-Triples. A document announcing `VERSION "1.1"` and using 1.2 syntax is accepted. |
| SPARQL 1.2 | `TRIPLE`, `SUBJECT`, `PREDICATE`, `OBJECT`, `isTRIPLE`, `LANGDIR`, `hasLANGDIR` work. A triple term works in a pattern, in `VALUES` and through `BIND(TRIPLE(…))`. For a triple term `isIRI`, `isBLANK` and `isLITERAL` are all false, and `DATATYPE` is unbound. A triple term as the subject of a pattern is accepted and matches nothing. |
| Update | `INSERT DATA`, `DELETE DATA`, `DELETE/INSERT … WHERE` and `COPY` carry triple terms. |
| Does deleting the base triple remove its reifiers? | **No.** `DELETE DATA { :a :calls :b }` leaves both reifiers and their facts. |
| Tokens | `<<(`, `)>>`, `{|`, `|}`, `<<` and `>>` are single tokens. `<< (`, `) >>` and `{ |` are parse errors (`token-spacing.out`). |
| `rdf:` prefix | Not predeclared. `rdf:reifies` without a `PREFIX` line is a parse error. |
| Base direction | `"abc"@en--ltr` is stored and returned. JSON carries `"its:dir":"ltr"`, XML the attribute `its:dir`. `LANG()` returns `en`, so a filter on the language also matches the directional literal. |

### 2.3 What Jena 6 reinterprets

**M**, `wire2-mem.out`. The community-group syntax is still accepted, with the RDF 1.2 meaning:

| Sent | Stored by Jena 6.3.0 | Stored by Jena 5.1.0 |
|---|---|---|
| `<< :a :calls :b >> :evidence "x" .` | `_:r rdf:reifies <<( :a :calls :b )>> . _:r :evidence "x" .` | a quoted triple as subject |
| `:x :says << :a :calls :b >> .` | `:x :says _:r . _:r rdf:reifies <<( :a :calls :b )>> .` | a quoted triple as object |
| `:a :calls :b {| :evidence "x" |} .` | the triple, plus a blank reifier with the fact | the triple, plus the fact on the quoted triple |

So the same text means two different graphs on the two versions, and neither server reports it. This
matters because dotNetRDF writes `<< s p o >>` for a triple node (§3).

### 2.4 The SHACL endpoint

**M**, `shacl.sh`. A dataset created through the admin API has no SHACL endpoint (405). It needs a
configuration file naming `fuseki:operation fuseki:shacl`, present when the server starts. With one,
`POST /sh/shacl?graph=<named graph>` validates a graph that holds reifiers and answers a validation report
in Turtle with HTTP 200. A plain SHACL Core shape reaches reifiers through `sh:targetSubjectsOf rdf:reifies`.

**R**: `graph` may be an IRI, `default` or `union`, and must be given. Since 6.3.0 a shapes graph with
`owl:imports`, or with SPARQL using `SERVICE`, is refused (<https://github.com/apache/jena/issues/4150>).
A Jena maintainer wrote in October 2025 that "jena-shacl does not support the validation of RDF 1.2 yet"
(<https://github.com/apache/jena/issues/3503>). The measurement shows that ordinary shapes over reifier
nodes work. Constraints *on a triple term itself* were not tested.

## 3. dotNetRDF 3.5.2

dotNetRDF implements the community-group model and nothing of RDF 1.2. All **M** by
`DotNetRdfProbe` (`dotnetrdf-probe.out`) unless marked. Source references are to the `v3.5.2` tag.

**Term model.** `ITripleNode` and `NodeType.Triple` exist (**R** `Core/ITripleNode.cs:32`,
`Core/NodeType.cs:55`). A triple node is allowed as subject. There is no notion of a reifier, and
`ILiteralNode` has no base direction. A graph can hold a triple node as an object, so the in-memory term
model can carry RDF 1.2 data even though no parser produces it.

| Path | Community-group forms | RDF 1.2 forms |
|---|---|---|
| Turtle, TriG, N-Triples parsers. The default constructors, which Trinity uses, are in star mode. | `<< s p o >>` becomes a triple node, as subject or object. `{| |}` puts each fact on the **triple node as subject**. No reifier is created. | `<<( )>>`, `~`, `VERSION`, `@version` and `@en--ltr` all throw `RdfParseException`. |
| N-Quads parser | Throws. Its default is not star mode. | Throws. |
| RDF/XML parser | Not applicable. | **Silent.** `rdf:parseType="Triple"` is read as an `rdf:XMLLiteral` holding the markup. |
| SPARQL results, JSON | Parsed into a triple node. | The same encoding, so **Fuseki 6's triple terms parse.** A literal with `its:dir` throws `RdfParseException` for the whole result set. |
| SPARQL results, XML | Parsed into a triple node. | Triple terms parse. **Silent:** `its:dir` is dropped and the literal becomes `"abc"@en`. |
| SPARQL results, TSV and CSV | | TSV throws. **Silent:** CSV returns the triple term as a string literal. |
| Turtle and N-Triples writers, default syntax | Throw `RdfOutputException`. | No 1.2 output exists. |
| The same writers in star mode, and `TriGWriter` by default | Write `<< s p o >>`. | **That text means a reifier to an RDF 1.2 reader.** |
| `RdfXmlWriter` | Throws. | |
| `PrettyRdfXmlWriter`, `JsonLdWriter` | **Silent.** They write an empty element and `null` for a triple node in object position. | |
| `SparqlFormatter`, used by `FusekiConnector.UpdateGraph` (**R** `FusekiConnector.cs:233-283`) | Writes `<< s p o >>`. | |
| SPARQL query and update parsers, default `Sparql_1_1` | `<<` throws. `{| |}` parses in every mode. | `<<( )>>`, `~`, `LANGDIR` and `VERSION` throw in every mode, `Sparql_Star_1_1` included. |
| SPARQL tokeniser in `Extended` mode, which Trinity's preprocessor is built on | `<<` throws. `{|` and `|}` become tokens with an empty value. | `~` and `@en--ltr` throw. |
| Leviathan, the in-memory engine | Evaluates quoted-triple patterns and the five functions in star mode. | Not applicable. |

**Upstream (R).** There is no release after 3.5.2 (released 2026-07-03). `main` is 4.0.0 in progress, last
commit 2026-11-15, and holds nothing for RDF 1.2: a search of `origin/main` for `reifie`, `tripleterm`,
`rdf12`, `dirLangString` finds nothing. No issue, pull request, discussion, milestone or branch plans it.
The only mentions are issue 584 (2023, open, about reshaping the API around "perhaps RDF 1.2/RDF-Star",
deferred to 4.0, no comments: <https://github.com/dotnetrdf/dotnetrdf/issues/584>) and issue 896 on
SHACL 1.2 (<https://github.com/dotnetrdf/dotnetrdf/issues/896>). The project is active and has in effect
one maintainer. **No release changes the answer, and none is announced.**

**Bridging.**

| Gap | Where it can be closed |
|---|---|
| Triple terms in SELECT results | Nothing to bridge. dotNetRDF already parses them. |
| Triple terms in graph answers (CONSTRUCT, DESCRIBE, Graph Store GET) | Inside Trinity: request N-Triples and read it with an owned reader. The N-Triples 1.2 grammar is about fifteen productions. |
| Writing a graph that holds triple terms | Inside Trinity: an owned N-Triples and N-Quads 1.2 writer. |
| RDF 1.2 punctuation in caller SPARQL | Inside Trinity: the preprocessor already intercepts characters before the base tokeniser, for `@parameter` (`Trinity/Query/SparqlPreprocessor.cs:241-306`). |
| Parsing Turtle 1.2 and TriG 1.2 locally | Upstream, or bypass: let the server parse the document. |
| The in-memory store as an RDF 1.2 store | Upstream only. Leviathan evaluates the community-group model. |
| Base direction | Upstream, or an owned results parser. The literal node has nowhere to hold it. |
| RDF/XML 1.2, JSON-LD | Upstream. JSON-LD has no specification for triple terms yet. |

## 4. Trinity today

### 4.1 What happens, measured

**M** by `TrinityProbe` against Fuseki 6.3.0 (`trinity-probe.out`). Data is seeded and inspected over raw
HTTP, so Trinity is the only thing under test. "Pilot shape" means mapped resources joined by annotated
edges, where no mapped resource has a triple term as a direct value: `:a :calls :b {| :evidence "…" |}`.

**Silent failures.** These matter most.

| # | Operation | What happens |
|---|---|---|
| S1 | `GetBindings()` over a result holding a triple term | The variable is present with the value **`null`**. An unbound variable is absent, so the two can be told apart, but nothing says a term was there. |
| S2 | `GetResource(uri)`, `GetResources(SELECT ?s ?p ?o)`, the bulk reader, a layered view | A triple-term value is **dropped** from the resource. A reifier read this way shows its facts and not what it reifies. |
| S3 | Writing a resource that has no snapshot (the whole-resource path) | `DELETE WHERE { <r> ?p ?o }` removes the `rdf:reifies` triple, and the insert cannot put it back because it was never read. **The reifier loses its link.** |
| S4 | `store.Read(…, update: true)` of Turtle with `:c :calls :d {| :evidence "i" ; :confidence 0.9 |}` | Stored as **two unrelated blank reifiers**, one per fact. Fuseki, given the same document directly, stores one reifier with both facts. |
| S5 | In-memory store, `GetResources(SELECT ?s ?p ?o)` over data read from Turtle with an annotation | The annotation is **attached to another resource**: `:a` comes back with `:evidence "line 42"`. |
| S6 | In-memory store, `Write` as TriG | Writes `<< :a :calls :b >> :evidence "line 42"`, which an RDF 1.2 reader takes for a reifier, not for the model the store holds. |
| S7 | Removing an annotated edge (`a.Calls.Remove(b); a.Commit()`) | The edge goes. Its reifiers and their facts stay. |
| S8 | `DeleteResource(:b)` | Triples with `:b` as subject or object go (ADR-0030). A reifier whose triple term *mentions* `:b` stays. |
| S9 | Editing a blank-node reifier and committing | Trinity sends `INSERT { _:b0 … }`, which creates a **second blank node** carrying a copy of the facts. The original is unchanged. |

S7 and S8 follow the specification. They are listed because the pilot will meet them. S9 is the existing
blank-node write limitation (ADR-0039, ADR-0046). The annotation syntax makes it common, since an unnamed
reifier is a blank node.

**Loud failures.**

| # | Operation | What happens |
|---|---|---|
| L1 | `GetResource<T>(uri)` where the resource has a triple-term value, a reifier for example | `RdfStorageException` wrapping `RdfParseException`. The read is a `DESCRIBE`, Fuseki answers Turtle, and the parser stops at `<<(`. |
| L2 | `GetResources` over any `DESCRIBE` or `CONSTRUCT` whose answer holds a triple term | The same. |
| L3 | `Write` of a graph holding a triple term, in any format | The same. The graph is loaded over the Graph Store Protocol as Turtle first. |
| L4 | `new SparqlQuery` or `new SparqlUpdate` with `<<(`, `<<` or `~` | `RdfParseException` from the tokeniser, in the constructor. |
| L5 | A query or update using `{| … |}` | The punctuation is dropped when the preprocessor writes the text back, and Fuseki answers 400 with a parse error that points at the predicate. Loud, and misleading. |
| L6 | `store.Read(…, update: false)` of Turtle or TriG with `<< >>` or `{| |}` | `RdfStorageException`: "Unknown Node Types cannot be serialized as RDF/XML". |
| L7 | `store.Read` of `<<( )>>`, `~`, `VERSION "1.2"` or `@en--ltr` | `RdfParseException`. |
| L8 | A query using `isTRIPLE` through a layered view, in either mode | `NotSupportedException`: the strict parser used to check the query cannot read it. The punctuation forms never get that far (L4). |
| L9 | A base-direction literal anywhere in a SELECT result or a graph answer | `RdfParseException` for the **whole answer**. One such literal on a mapped resource makes `GetResource<T>`, `GetBindings` and LINQ throw for it. |

**What works.**

- The pilot shape. `GetResource<Method>(:a)`, `GetResources<Method>()`, LINQ including `Calls.Any(…)`, and
  `Commit()` of a changed property all behave as they do without annotations. The delta touches only the
  changed value and leaves the reifiers alone.
- A delta `Commit()` on a resource whose triple-term value was dropped. The value is in neither side of the
  delta, so it stays in the store.
- `isTRIPLE`, `SUBJECT`, `PREDICATE` and `OBJECT` in a caller's query on a plain model. They are keywords
  the tokeniser already knows.
- Explicit SPARQL 1.1 syntax over reifier data, `?r rdf:reifies ?t`, on a plain model and through a
  layered view. The row comes back, with `?t` as `null` (S1).
- `DeleteResource` of a reifier with an IRI.

### 4.2 Where the three-kinds assumption lives

**R**. Every site below was read; the ones marked **M** are also the cause of a measured row in §4.1.

| Area | Site | Behaviour for a term that is not an IRI, blank node or literal |
|---|---|---|
| Binding conversion | `Trinity/Stores/dotNetRDF/dotNetRDFQueryResult.cs:360-394` `ParseCellValue` | Returns `null`. One converter serves the in-memory, SPARQL-endpoint, Fuseki, GraphDB and Oxigraph stores. **M** S1 |
| | `dotNetRDFQueryResult.cs:136-141` `GetBindings` | Adds the key with that `null`. **M** S1 |
| Resource materialization | `dotNetRDFQueryResult.cs:257` | `if (s is IUriNode \|\| s is BlankNode)` has no `else`. A row with any other subject is added to the previous row's resource, or throws `NullReferenceException` if it is the first row. **M** S5 |
| | `dotNetRDFQueryResult.cs:349` and `Trinity/Resources/Resource.cs:460-463` | The object becomes `null`, and `AddPropertyToMapping` returns on `null`. **M** S2 |
| | `Trinity/Model/Model.cs:428` (SELECT) and `:469` (DESCRIBE) | The two `GetResource` overloads take different paths, which is why one drops (S2) and the other throws (L1). |
| | `Trinity/Model/BulkResourceReader.cs:68-82` | `SELECT ?s ?p ?o` with `VALUES`. Carries the term; the conversion above drops it. |
| LINQ | `Trinity/Query/Sparql/SparqlQueryProvider.cs:169-180`, `:223-236`, `:189-212` | A `null` binding becomes a `null` element, a default value in a row, or `0` for an aggregate. |
| | `Trinity/Query/Sparql/SparqlQueryWriter.cs:279-297`, `SparqlQueryTranslator.cs:3087-3116` | Closed term set. Anything else throws. |
| Serializer (ADR-0052) | `Trinity/Query/SparqlSerializer.cs:161-200` `SerializeValue` | A whitelist; an unknown type throws `ArgumentException`. Trinity has no way to write a triple term. |
| | `Trinity/Resources/Resource.cs:211-227` `CapturePersistedValues` | Serializes every value when a resource becomes synchronized. A value kind the serializer does not know would make the **read** throw, so the value type and its serializer have to land together. |
| Delta write (ADR-0039) | `SparqlSerializer.cs:662-684`, `Trinity/Stores/StoreBase.cs:335-372` | Untouched values are in neither side of the delta. Safe. |
| Whole-resource write | `StoreBase.cs:302-307`, `:565-568`, `Trinity.Fuseki/FusekiStore.cs:194-199`, `Trinity.GraphDB/GraphDBStore.cs:207-212`, `Trinity.Oxigraph/OxigraphStore.cs:182-187` | `DELETE WHERE { <r> ?p ?o }`, then an insert of what the resource holds. **M** S3 |
| Delete (ADR-0030) | `StoreBase.cs:718-720`, `Trinity/Model/LayeredModel.cs:1284-1293` | Subject and object positions only. **M** S8 |
| Preprocessor | `Trinity/Query/SparqlQuery.cs:157`, `SparqlUpdate.cs:75` | `SparqlTokeniser` in `Extended` mode. **M** L4 |
| | `Trinity/Query/SparqlPreprocessor.cs:648-656` | Any token it does not handle is written back as its value and a space. The annotation tokens have an empty value. **M** L5 |
| | `Trinity/Query/SparqlQueryPreprocessor.cs:106-293` `ProvidesStatements` | Counts the variables in scope. A variable inside a triple-term pattern would be counted like any other. Not measured. |
| Import | `StoreBase.cs:857-886` `TryParse` | Every parser is default-constructed, so Turtle, TriG and N-Triples parse in star mode. **M** S4, L6 |
| | `FusekiStore.cs` `Read` | `SaveGraph` writes RDF/XML (L6). `UpdateGraph` writes `INSERT DATA` through `SparqlFormatter` (S4). |
| | `Trinity.Oxigraph/OxigraphConnector.cs:404-416` | `new CompressingTurtleWriter()`, default syntax, which refuses a triple node (§3), so an import should fail loudly. **A**: running the probe's import cases against Oxigraph would confirm it. |
| Export | `StoreBase.cs:581-686` `Write` | Default-constructed writers. Per format the outcome is one of §3: throw, community-group text, or `null`. **M** S6 for TriG |
| Layered model | `Trinity/Query/OverlayQueryRewriter.cs:271-287` | `new SparqlQueryParser()`, strict SPARQL 1.1. **M** L8 |
| | `OverlayQueryRewriter.cs:924-945` `Term` | A whitelist of pattern items; anything else throws. Not reachable today, because the parse fails first. |
| | `LayeredModel.cs:869-872` (`Refresh`), `:1089-1095` (`Accept`), `:1113-1115` (`Discard`) | Whole `?s ?p ?o` triples, evaluated by the server. They carry triple terms. **M** §5 |
| Emitted SPARQL | everywhere | Product code emits no `isIRI`, `isBlank`, `isLiteral` or `DATATYPE`. The LINQ translator emits `LANG` and `STR`; applied to a triple term they are evaluation errors, so the row is filtered out, which is the right answer for a mapped string. |
| Virtuoso | `Trinity.Virtuoso/VirtuosoSparqlQueryResult.cs`, `VirtuosoManager.cs` | Its own cell parser. Not reachable: Virtuoso 7.2 has no triple terms (§6). |

No product or test code names RDF-star, a triple node or the star syntax modes (**M**: `grep` for
`Rdf11Star`, `TripleNode`, `Sparql_Star`, `<< ` and `{|` over the product and test projects finds nothing).
Everything above is behaviour nobody chose.

## 5. The layered model

**M**, `trinity-probe.out` sections 6 and 7, on Fuseki 6.3.0, for a rewritten overlay and for a
materialized view. The baseline holds two annotated edges; one reifier is blank and one is named.

| Question | Result |
|---|---|
| How does the overlay rewriter treat a pattern over a triple term or a reified triple? | It never sees one. `new SparqlQuery(…)` refuses `<<` first (L4). A query with only `isTRIPLE` gets past the tokeniser and is refused by the rewriter's strict parser (L8). Both modes refuse, loudly. |
| Mapped reads through a view over annotated data | Work: `GetResource<Method>` and LINQ return the edges. |
| Explicit `?r rdf:reifies ?t` through a view | Returns the rows in both modes, with `?t` as `null` (S1). |
| Does materialization carry reifiers into the fourth graph? | **Yes.** After `Refresh()` the materialized graph holds every `rdf:reifies` triple with its triple term, and the blank reifier keeps its identity. The copy is `INSERT … WHERE` evaluated by the server, so no client parser is involved. |
| A staged change that removes the base triple | The removal is staged for the edge only. The reifier stays visible in the effective view and, after `Accept()`, in the baseline: evidence for an edge that is gone (S7). |
| `view.DeleteResource(:c)` | Stages the removal of `:c`'s triples and of `:a :calls :c`. The reifier of `:a :calls :c` is not staged (S8). |
| A staged edit of a named reifier | Works. The new fact goes to the additions graph and `Accept()` applies it. |
| `Accept()` and `Discard()` | Correct at the level of triples. After `Accept()` the baseline is the effective view and both staging graphs are gone. After staging and `Discard()` the baseline is unchanged and the materialized graph equals it. |

Three consequences for the pilot:

- **A SHACL run against the materialized graph sees reifiers**, including those of removed edges. A shape
  can catch that case, for example by requiring each reifier's triple to be asserted.
- **A staged change cannot yet mention a triple term**, because Trinity cannot write one (§4.2). Once it
  can, a staged removal is written into a `DELETE` template, where a blank node inside a triple term is
  illegal. This is one more reason to name reifiers.
- **The divergence check** behind `Accept()` compares removals with the baseline triple by triple on the
  server. A triple with a triple-term object takes part like any other. Not measured: no such triple could
  be staged.

## 6. The other backends

**M**, `backends.sh` (`backends.out`), raw SPARQL against the images the store suites pin.

| Backend | `<<( s p o )>>` | `{| |}` | `~ id` | `<< s p o >> p o` | A triple in SELECT JSON | `isTRIPLE` | `@en--ltr` | Model |
|---|---|---|---|---|---|---|---|---|
| Fuseki 6.3.0 | accepted | accepted | accepted | reifier | `"type":"triple"` | yes | accepted | **RDF 1.2** |
| Oxigraph 0.5.5 | accepted | accepted | accepted | reifier | `"type":"triple"` | yes | accepted | **RDF 1.2** |
| Fuseki 5.1.0 (pinned) | 400 | accepted | 400 | quoted triple as subject | `"type":"triple"`, in subject position | yes | 400 | community group |
| GraphDB 10.8.0 | 400 | 400 | 400 | quoted triple as subject | **an IRI**, `urn:rdf4j:triple:<base64>` | 400 | 400 | community group, partial |
| Virtuoso 7.2.14 | 400 | 400 | 400 | 400 | none | 400 | 400 | none |
| In-memory (dotNetRDF 3.5.2) | throws | parsed, community-group meaning | throws | quoted triple as subject | not applicable | star mode only, which Trinity does not enable | throws | community group |

Oxigraph 0.5.5 stores the same triples as Fuseki 6.3.0 for the same five updates. Its graph serializations
and Trinity's adapter against it were not measured (§8).

GraphDB is a silent case of its own. Asked for standard JSON results, it returns a quoted triple as an
ordinary IRI, which Trinity would turn into a `Uri` binding and a `Resource` link. **A**: read from the
JSON row in `backends.out`; not run through Trinity.

**Expressing the differences under ADR-0022.** That ADR decided against a capability model: a store
honours a request or does not, and the Oxigraph adapter set the tone by refusing what it cannot do
(ADR-0047). The same rule works here, and the table shows it mostly enforces itself. The four servers that
do not speak RDF 1.2 reject its distinguishing syntax with an error, which the adapter already surfaces.
No flag such as `SupportsTripleTerms` is needed. Two things are not covered by that:

- **Fuseki 5 accepts `<< >>` and `{| |}` and stores the community-group model.** The Fuseki adapter cannot
  tell a 5.x server from a 6.x one. This is a question of the supported version, not of capability: the
  adapter should state a minimum of Fuseki 6.1 once the pin moves.
- **The in-memory store accepts the same two forms through its Turtle parser.** Trinity owns that path and
  can refuse there.

## 7. Level by level

**Level 1.** Done, apart from the fixture. It needs a Fuseki 6 image, an admin API reachable from the test
host, and a place in CI.

**Level 2.** Each requirement, against what was found:

| Requirement | Today | What closes it |
|---|---|---|
| Triple terms in result bindings | `null` (S1) | A value type and one branch in `ParseCellValue`. dotNetRDF already delivers the node. |
| Raw SPARQL 1.2 query and update | Refused or mangled (L4, L5) | The preprocessor passes the seven punctuation tokens through. |
| Writing a triple term from the object model | Impossible | The value type's serializer. A reifier is then an ordinary resource with an `rdf:reifies` value. |
| Mapped reads and writes not broken or corrupted | S2, S3, S5, L1, L2 | The value type, the subject guard, and graph answers read as N-Triples. |
| Export of Turtle and TriG | Throws (L3), or community-group text (S6) | An owned N-Triples and N-Quads 1.2 writer. Every N-Triples document is a Turtle document, and wrapped in a graph block it is TriG, so the output is valid but not pretty. |
| Import of N-Triples and N-Quads 1.2 | Throws (L7) | An owned reader. |
| Import of Turtle 1.2 and TriG 1.2 | Throws, or corrupts (S4) | **Not bridgeable in Trinity.** Refuse now. Later, upstream or server-side parsing. |

**Level 3.** See the ADR. The measurements shape it in two ways: the reifier is already an ordinary
resource once level 2 lands, and the lifetime problem (S7, S8) is the one thing only a mapping can solve.

## 8. Not determined

- **The store suite on `fix/elxos-datatypes`.** That branch is not merged. It holds ADR-0053 and more
  round-trip suites; its CLAUDE.md reports 417 of 418 for Fuseki. Everything here was measured on
  `develop`. The branch's suites were not run against 6.3.0.
- **The store suite against TDB2.** The suite uses an in-memory dataset, as it does today. TDB2 was
  measured with raw requests only.
- **Trinity's Oxigraph adapter with RDF 1.2 data.** The server stores RDF 1.2. The adapter was read, not
  run. Its JSON-first `Accept` header suggests the same behaviour as S1 and S2. Its Turtle writer would
  make imports fail loudly, where Fuseki's update path corrupts.
- **GraphDB through Trinity** with quoted triples (the `urn:rdf4j:triple:` IRIs).
- **Whether the preprocessor can see `<<` before the base tokeniser does.** `Peek()` looks one character
  ahead, and `<<` has to be told from `<iri>` and from `<`. The ADR names a fallback and asks for a spike.
- **`ProvidesStatements`** when a pattern holds a triple term.
- **SHACL constraints on a triple term itself**, and SHACL 1.2 features.
- **Whether the result encodings will change before Recommendation.** They have not since 2021, and the
  documents are Working Drafts.
- **Fuseki 6.0 to 6.2.** Only 6.3.0 was run. Jena fixed three triple-term defects in 6.3.0 (issues 4174,
  4129 and 4141), so earlier 6.x releases are a weaker base.
- **Performance** of any of this. Nothing was timed.

## 9. Probes

See [`tests/probes/rdf12/README.md`](../tests/probes/rdf12/README.md). None of them is part of the
solution, a suite or CI, and deleting the folder affects nothing.

| Probe | Answers | Output |
|---|---|---|
| `fuseki6/build.sh` | Builds `trinity-probe/fuseki:6.3.0` from the official tarball. | |
| (removed) | Level 1: the existing suite against Fuseki 6. `tests/Trinity.Tests.Fuseki` runs on Fuseki 6 now. | `fuseki6-suite.out` |
| `oxigraph-wire.sh` | What Oxigraph sends and accepts, in every format. | `oxigraph-wire.out` |
| `wire1.sh`, `wire2.sh` | §2.2 and §2.3: what Fuseki 6 sends and accepts. | `wire*-mem.out`, `wire*-tdb.out`, `tdb2-restart.out`, `token-spacing.out` |
| `shacl.sh` | §2.4. | `shacl.out` |
| `DotNetRdfProbe/` | §3. | `dotnetrdf-probe.out` |
| `TrinityProbe/` | §4 and §5. | `trinity-probe.out` |
| `backends.sh` | §6. | `backends.out` |
