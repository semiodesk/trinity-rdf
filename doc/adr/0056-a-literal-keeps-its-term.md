# 0056. A literal Trinity cannot hold keeps its term

Date: 2026-12-17

## Status
Accepted (2.0). Replaces two rules of [0053](0053-literal-datatypes-that-round-trip.md): how text its
datatype cannot read comes back, and how `xsd:time` reads.

(0055 is reserved for the RDF 1.2 proposal, which is on a branch of its own.)

## Context
Three issues had one cause. **Reading turned a stored literal into a .NET value and discarded the
literal**, that is, its exact text and datatype.

- **An edit left the old value behind** (#79). `Commit()` deletes the triples whose value is gone
  (ADR-0039), and it deleted what Trinity *would write* for the old value. An `int?` property over
  `"7"^^xsd:integer` was deleted as `"7"^^xsd:int`. That is another RDF term, so nothing was deleted, and
  7 and 8 both remained. The same happened for a `xsd:dateTime` without a zone, a date read into a
  `DateTime`, `"007"^^xsd:integer`, and an `xsd:anyURI` in a `UriRef` property.
- **A datatype without a .NET type became `xsd:string`** (#85). Only its text survived reading, and a
  string is written as a string. This covered `xsd:gYear`, `xsd:token`, every datatype of one's own, and
  any text its datatype does not allow.
- **A result could not be read without the conversion** (#88). An application that records a history has
  to delete the term the store holds and copy that same term into another graph. One that sends a
  constructed graph to a client has to keep its datatypes. Neither was possible through Trinity.

## Decision
**The literal is kept. Where no .NET type holds it, it is the value the caller sees. Everywhere else, the
resource remembers it for deleting and rewriting.**

### `TypedLiteral`, a value type for any literal
It holds the text and the datatype, verbatim, and compares both ordinally. It is written back as the same
term, and works as a property type, an unmapped value, a query parameter and a LINQ constant. It has no
conversion to or from `string`, for the reason `AnyUri` and `LangString` have none.

A literal reads as a `TypedLiteral` in three cases:

- Its datatype has no .NET type here.
- Its text is not valid for its datatype, or exceeds the .NET type. ADR-0053 returned a string here.
- It is an `xsd:duration` with years or months. A `TimeSpan` counted them as 365 and 30 days.

A property declared `TypedLiteral` receives every literal of its predicate that has no language tag, also
one with a .NET type. That is the mapped way to write a datatype Trinity does not choose, such as
`xsd:integer`.

**A property declared `string` keeps reading the text**, as it always did. A model written before 2.0 over
`xsd:token` or `xsd:time` data works as before. If the value is edited, the new one is an `xsd:string`.

### The resource remembers how a literal is stored
The result reader passes a resource the term and not the value (`Resource.AddStoredValue`). The resource
converts it, and records the term if Trinity would write the value it now holds differently. A resource
Trinity wrote itself has no records, so it costs no memory. An IRI can be the second term of a value: a
`UriRef` property reads `<http://a/b>` and `"http://a/b"^^xsd:anyURI` as one, and replacing it deletes both.

- **Deleting** a value deletes the terms the store held for it. A store can hold `7` as both `xsd:int` and
  `xsd:integer`. The mapping shows one value for them, and deleting it deletes both.
- **Writing** a value nobody changed writes the same terms. A commit that replaces a whole resource, or
  copies it into another model, no longer changes datatypes.
- **A `TypedLiteral` is written exactly as it is**, never as a recorded term. Replacing an `int` read from
  `"7"^^xsd:integer` with `"7"^^xsd:int` is how a caller corrects a datatype. So the commit compares more
  than the text of the two: they are the same in Trinity's own form, and a commit that compared only that
  wrote nothing.
- **A term that another value still writes is not deleted.**

`HasProperty` and `RemoveProperty` find a value by the term the store holds for it, too. A `TypedLiteral`
for an `xsd:token` finds the text in a `string` property.

This sits in the shared serializer, so single commits, bulk updates and layered staging use it on all five
stores.

**Rejected: deleting with a filter on the value** (`FILTER(?o = 7)`), which the issue suggested as an
alternative. SPARQL cannot decide whether a time with a zone equals one without, and the filter would also
delete a separate `7.0`.

### Further .NET types
| Datatype | .NET type | Was |
|---|---|---|
| `xsd:time` (#83) | `TimeOnly`, in the `net8.0` build | `string` |
| `xsd:unsignedByte` | `byte` | Could not be written; read as `string` |
| `xsd:byte` | `sbyte` | Could not be written; read as `string` |

A zone offset of a time is accepted and dropped, as for a date, and the stored term still has it. The
`netstandard2.0` build reads a time as a `TypedLiteral`. A `TimeSpan` property does not receive an
`xsd:time`: a length of time is not a time of day.

### Comparing in LINQ
A query answers what the same comparison answers in .NET.

- **A `TypedLiteral` is compared by its text and datatype.** SPARQL's `=` compares by value. It found `7.0`
  for `"7"^^xsd:integer`, and `!=` dropped every row with a datatype the store does not know. A double is
  compared by its value, because Virtuoso's `STR` rounds one that needs 17 digits.
- **A `TimeOnly` is compared by its text**, with the zone and trailing zeros cut off. SPARQL defines no
  comparison of two `xsd:time`. The in-memory store found nothing for `!=`, `<` and `>`, the others
  disagree about the zone, and Virtuoso refuses the constant. As text it works on all of them. On Oxigraph
  LINQ on a value type still fails, for another reason (#78).
- **A `TypedLiteral` member binds no link and no tagged literal**, as the property reads none. They were
  dropped on the client before, so a `Take(10)` could return fewer rows than there are.

### Reading exact terms
Three members on `ISparqlQueryResult`:

- `GetBindings(exactTerms: true)` returns each term as a `UriRef`, `string`, `LangString` or
  `TypedLiteral`.
- `GetStatements()` returns the triples of a CONSTRUCT or DESCRIBE, or of a SELECT that projects triples.
- `Write(stream, format)` writes those triples. The literals are exact in every format. dotNetRDF's writers
  normalize IRIs, for example to a lower-case host and without a default port. Only JSON-LD keeps those of
  resources and properties, and not those of datatypes. Since [0057](0057-per-resource-rdf-serialization.md),
  Turtle, N3, TriG, N-Triples and N-Quads are written by Trinity's own writer and keep an IRI as the store
  returned it. The in-memory store and Fuseki return it normalized.

Binding such a term as a parameter writes the same term. A blank node is the exception: its label is a
variable in a pattern, and a `DELETE DATA` refuses it. There is still no way to add or remove a single
triple on a model (ADR-0016). `Statement` is a query result, not a way to write.

They are interface members and not extension methods, because each store has to fetch the result in its own
way. That breaks custom implementations, which is acceptable in a release candidate.

## Virtuoso
All of this was measured on 7.2.

- **The driver does not report a missing zone.** `10:15:00` and `10:15:00Z` arrive alike. Deleting such a
  value therefore names both terms. Exact terms do not go through the driver's cells at all: a SELECT is
  fetched as JSON and a CONSTRUCT as N-Triples, and both have the zone.
- **RDF/JSON, its other format for a CONSTRUCT, is not exact.** It writes a double with 16 digits, so one
  that needs 17 comes back as another number. JSON and N-Triples write 20.
- **The driver does not wrap a time at midnight.** It reported `01:00:00+02:00` as 25 hours and
  `20:00:00-05:00` as minus four, and the resource had no time. The reader now wraps it.
- **The driver loads the names of datatypes and languages once per connection.** One first used later had
  no name, and the literal read as a plain string. The reader now asks the driver to load them again.
- **The server cannot convert an `xsd:time` in a template or a pattern** (`DT011`), only in a `DATA`
  block, and not even there if the block has a blank node label. A commit sends its times in a block of
  their own, and those of a new blank node once the server has named it. A layered view stages with a
  pattern, so staging an edit of a time **throws** there. It looked like a commit that worked, because
  that error was swallowed (#50).
- **A template turns every integer datatype into `xsd:integer`**, among them `xsd:int`, `xsd:long`,
  `xsd:short`, `xsd:byte`, `xsd:unsignedInt` and `xsd:nonNegativeInteger`. `INSERT DATA` keeps them. A
  decimal stays an `xsd:decimal`, though `"7.0"` comes back as `"7"`. Trinity commits through templates, so
  an `int` is stored as `xsd:integer`, also one the caller gives as a `TypedLiteral`. Sending every value in
  a `DATA` block would keep the datatypes, but a commit would then store `xsd:int` where every earlier one
  stored `xsd:integer`, a change for every existing user. So only the times go into one.
- **Deleting matches by value**, in a template and in `DELETE DATA` alike. Naming `"7"^^xsd:integer` also
  deletes a separate `"7"^^xsd:int` or `"7.0"^^xsd:decimal` of the same subject and predicate. That is the
  effect of the filter rejected above, and on this store a commit has it in either form.
- **An `xsd:duration` cannot be stored**, as before.

## Consequences
- **Untyped readers get new types.** `ListValues` and bindings return `TypedLiteral`, `TimeOnly`, `byte` and
  `sbyte` where they returned `string`. `TimeSpan` properties no longer receive a duration with years or
  months; it is among the unmapped values. The changelog lists these.
- **A converted value still writes back as the type it was converted into, once it is edited** (ADR-0053).
  An `int` over `xsd:integer` becomes an `xsd:int`. Only the old value is gone now.
- **What a store normalizes is gone before Trinity reads it.** Oxigraph and Virtuoso keep the value of a
  number and not its text, so `007` comes back as `7`, also as an exact term.
- **An IRI in an exact term has the host the store's connector returns.** dotNetRDF lower-cases it on some
  paths (`doc/known-test-failures.md`).
- **A projection of an `xsd:time` into a `string` in LINQ loses the zone**, because it reads the binding.
  Reading the property does not.
- Reading costs the same as before within the noise of the benchmarks, and allocates 2 to 3 % more.
- The shared store suites pin this on all five backends:
  - `StoredTermEditTest` edits, clears, rolls back, copies and stages each kind of stored literal, and
    checks that no other value remains.
  - `LiteralRoundTripTest` reads and writes each datatype on every path.
  - `ExactTermsTest` reads exact terms, deletes and copies them, and writes constructed graphs in five
    formats.
  - `StoredTermsTest`, `VirtuosoCellParsingTest`, `VirtuosoJsonTest` and `VirtuosoNTriplesTest` need no
    store.

## Also fixed
- **`Rollback()` took the commit snapshot before it restored the mapped values.** The next edit was then
  compared with the abandoned one, and left the stored value behind.
- **A number converted when it was added could not be found or removed.** Adding a `long` to an `int`
  property converted it, while looking it up compared the types, and removing it threw. One conversion
  (`IPropertyMapping.ConvertValue`) now decides for all three.
- **A result read a second time returned untyped resources** on every store except Virtuoso.

## Related
- [0016](0016-resource-centric-not-triple-centric.md), [0026](0026-xsd-dotnet-datatype-mapping.md),
  [0031](0031-multimodal-query-results.md), [0039](0039-resource-write-semantics.md),
  [0040](0040-numeric-conversion-on-read.md), [0052](0052-one-serializer-for-literals-and-iris.md),
  [0053](0053-literal-datatypes-that-round-trip.md)
