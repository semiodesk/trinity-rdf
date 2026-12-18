# 0053. A literal reads into a type that holds it and writes it back unchanged

Date: 2026-10-05

## Status
Accepted (2.0). Two rules are replaced by [0056](0056-a-literal-keeps-its-term.md): text its datatype
cannot read now comes back as a `TypedLiteral`, and `xsd:time` reads as a `TimeOnly`. Both are marked below.

## Context
While moving ElectrixOS to 2.0, its developers measured four datatype defects on rc.4 and again on rc.5,
on the in-memory store and Virtuoso 7 on a UTC+2 host. ElectrixOS worked around each of them:

- It refused to write `xsd:date` and `xsd:anyURI` at all.
- It capped `xsd:integer` at the `Int32` range.
- It read stored datatypes back through `STR(DATATYPE(?o))`, tolerating a `DBNull` from Virtuoso.

The four defects:

| Datatype | Read as | What went wrong |
|---|---|---|
| `xsd:integer` | `Int32` | A value beyond `Int32` threw `OverflowException` on every read path (#54). On Oxigraph, which turns every `xsd:long` into `xsd:integer`, this included a `long` that Trinity wrote itself |
| `xsd:date` | `DateTime`, `Kind=Unspecified` | Virtuoso converted it with `ToUniversalTime()`, so `2026-09-21` came back as `2026-09-20T22:00Z` on a UTC+2 machine. Every store wrote it back as an `xsd:dateTime` |
| `xsd:dateTime` without a zone | `DateTime`, `Kind=Unspecified` | Virtuoso returned the same value as `Kind=Utc`, so the stores disagreed. A caller that converted it with `ToUniversalTime()`, as ElectrixOS does, took it for local time and shifted it by the machine's offset. Trinity's own serializer did not: `XmlConvert` writes an `Unspecified` value as it stands |
| `xsd:anyURI` | `System.Uri` | A `Uri` is written as an IRI, so a URL that was read and written back became a link to a resource |

The bindings had no single contract either. The dotNetRDF parser, which in-memory, Fuseki, GraphDB,
Oxigraph and the SPARQL endpoint share, returned an IRI as a fragment-blind `System.Uri` (ADR-0025).
Virtuoso differed in three ways:
- It returned a `UriRef` for a stored IRI.
- It returned its own `SqlExtendedString` for a computed IRI such as `DATATYPE(?o)`, which carries
  `StrType` 65 and so matches neither IRI nor BNODE.
- It returned `DBNull` for an unbound variable, where the dotNetRDF stores leave the key out.

A caller written against one store either threw `KeyNotFoundException` on the other, or read a provider
object as a value.

One out-of-range or malformed literal also failed **the whole read**. Every value passes through
`XsdTypeMapper.DeserializeString`, so one overflow failed every row of a `GetBindings` call, and every
resource of a `GetResources` call.

## Decision
**The read path picks a type that can hold the value, and that type writes back as the same datatype.**

- **`xsd:integer` reads as the narrowest of `Int32`, `Int64` and `decimal` that holds the value.** A value
  that fits `Int32` still reads as one, so an `int` property receives exactly what it did before. That
  was the worry that kept this out of ADR-0040. ADR-0040's conversion then narrows the value into the
  declared type, or widens it.
- **A lexical form that its datatype's deserializer cannot read comes back as the lexical string.**
  (Since [0056](0056-a-literal-keeps-its-term.md): as a `TypedLiteral`, so it keeps its datatype.) This
  covers out-of-range and malformed values. As a string, it fails the mapping gate, so it lands among
  the unmapped values and can still be reached through `ListValues`. That is where a refused numeric
  conversion already goes (ADR-0040). It never throws, and it never fails the read around it.
- **`xsd:date` reads as `DateOnly` and writes back as `xsd:date`.**
  - **The core multi-targets `netstandard2.0;net8.0` to get `DateOnly`.** This answers the question
    [0015](0015-modernize-target-frameworks-and-ci.md) left open. Every 2.0 consumer is on .NET 9,
    because `partial` properties need C# 13.
  - The adapters stay netstandard2.0. Virtuoso hands the lexical form to the core, which picks the type.
  - A zone offset is accepted and dropped, because `DateOnly` cannot hold it, so a zoned date writes back
    without its zone.
  - A year outside 1..9999 falls back to the lexical string, as above.
  - A `DateTime` property over `xsd:date` data still reads the date, as midnight UTC.
  - **The netstandard2.0 build reads a date as a `DateTime` at midnight UTC.** It is no longer shifted,
    but it still writes back as `xsd:dateTime`. No test runs this build: every test project is net8.0
    and loads the net8.0 asset. The branch is one line for that reason.
- **Every `xsd:dateTime` reads as `Kind=Utc`.** A value with no zone is taken to be UTC. Virtuoso
  already returns it that way, and `SerializeDateTime` already writes an `Unspecified` value that way, so
  the read now agrees with both. Values Trinity wrote always carry `Z` (ADR-0026), so they read back
  unchanged. (The first draft of this ADR said the serializer shifted an `Unspecified` value on
  write-back. It doesn't; `ADateTimeRoundTripsAsTheSameInstant` pins what it does.)
- **An `xsd:time` binds as its lexical string on every store** until a type maps it (#83). (Since
  [0056](0056-a-literal-keeps-its-term.md): as a `TimeOnly`.) Virtuoso
  handed out its own `VirtuosoTimeSpan`, for which the commit snapshot found no serializer, so any
  resource holding one threw on read. One form does not survive there: the provider reports a time
  stored with `Z` and one stored with no zone alike, so the `Z` is lost. Fractions and offsets are kept.
- **One conversion decides when a date becomes a `DateTime`** (`DateConversion`), as `NumericConversion`
  does for numbers. The mapping had it alone at first. A LINQ projection reads the binding and not the
  mapping, so it threw, and a `DateOnly` added to a `DateTime` property could not be found or removed.
- **`AddProperty` and `RemoveProperty` take an `AnyUri` or a `DateOnly`**, so both can be written to a
  resource without a mapping.
  - The `DateOnly` overloads are on `Resource` only. A member declared on `IResource` in the net8.0
    build alone would fail to load for an implementer built against netstandard2.0.
  - `GetResource` returns an `IResource`, so a caller adding a `DateOnly` without a mapping casts the
    result to `Resource`.
- **`xsd:anyURI` reads as `AnyUri`**, a new type that holds the lexical form verbatim.
  - It compares ordinally and writes back as `"…"^^xsd:anyURI`.
  - It is never parsed through `Uri`, which would normalize the value and refuse a relative reference.
  - `Uri` and `UriRef` keep meaning IRI. The unreachable `Uri` → `xsd:anyURI` mapping is gone.
  - **A property declared `UriRef` still receives an `xsd:anyURI` read from the store**, as a `DateTime`
    property receives an `xsd:date`. Without this, a model written for rc.6 read `null` after the upgrade,
    with no error.
    - Only an absolute IRI that can be written is taken. A relative reference names no resource, and an
      IRI with a forbidden character would fail the commit snapshot and make the whole resource
      unreadable. Both stay among the unmapped values as `AnyUri`.
    - Only on reading, unlike a date. A date in a `DateTime` is still a literal, but an anyURI in a
      `UriRef` is written as a link. So an `AnyUri` the caller adds is never converted, and
      `AddProperty` with one writes a literal whatever the property is declared as.
- **The legacy `xsd:boolean_` is no longer read as a `bool`.** Trinity wrote booleans with that made-up
  datatype until November 2017, apparently to keep Virtuoso from turning them into integers (#80). Every
  listed release since 1.0.0-rc001 (June 2018) writes `xsd:boolean`, so a pre-2018 build is the only
  thing that could have written it. Such a literal now reads as its lexical string, like any other
  unknown datatype (#85).
- **A binding follows one contract on every store.**
  - An IRI, stored or computed, is a `UriRef`.
  - An unbound variable is absent.
  - No provider type reaches the caller.

**The type offers no conversions to or from `string` or `Uri`**, for the same reason `LangString` has none
(ADR-0048). With an implicit conversion, an anyURI could compare equal to an IRI or to an `xsd:string`,
or be written as one of them, without a word. That is exactly the confusion this type removes.

## Consequences
- An untyped reader gets new types: `ListValues` and bindings now return `DateOnly`, `AnyUri` and
  `UriRef` where they returned `DateTime`, `Uri` and `Uri`. Virtuoso bindings no longer contain `DBNull`
  keys. These are breaking changes for the release candidate, and they are listed in the changelog.
- **A converted value writes back as the type it was converted into.** A `DateTime` property over
  `xsd:date` writes `xsd:dateTime`, the same trade-off ADR-0040 accepts for a widened number. Declare
  `DateOnly` to keep the datatype. A `UriRef` property over `xsd:anyURI` writes an IRI once the value is
  edited; declare `AnyUri` to keep the literal.
- **Editing a value whose stored term is not Trinity's own serialization leaves the old one behind**
  (#79). Two causes:
  - **A different datatype.** An `int?` property over `xsd:integer` data is deleted as `xsd:int`.
  - **A different lexical form.** `"2026-09-21T10:15:00"` is deleted as `"…T10:15:00Z"`.

  Either way the term is a different one, so the original stays beside the new value. The commit delta
  (ADR-0039) deletes what Trinity would write, not what the store holds. Oxigraph and Virtuoso
  canonicalize integers on the server, so they escape the first case. This is not new, and this ADR does
  not change it. **Fixed by [0056](0056-a-literal-keeps-its-term.md)**, which deletes the stored term.
- CI runs the `build` and `stores` jobs with `TZ=Europe/Berlin`. On a UTC runner the Virtuoso date shift
  read correctly, which is how it stayed invisible.
- The shared store suites pin each case on all five backends:
  - `LiteralRoundTripTest` covers `xsd:date`, `xsd:dateTime`, `xsd:time` and `xsd:anyURI`, on every
    path. That is mapped and unmapped reads and writes, edits, clears, bound parameters and LINQ.
  - `NumericRoundTripTest` covers the `Int32` and `Int64` bounds, integers beyond them, malformed
    literals, and the query paths.
  - `SparqlQueryTest.BindingsFollowOneContractOnEveryStore` covers the binding contract.
  - `VirtuosoCellParsingTest` tests the Virtuoso cell parser's branches with constructed provider
    values, because a 7.2 server was not seen to produce every shape.

## Not fixed here
- **No mapped property writes `xsd:integer`:** `int` writes `xsd:int` and `long` writes `xsd:long`. To
  write one, call `SparqlSerializer.SerializeTypedLiteral(lexical, xsd:integer)`. Since rc.5 (ADR-0052)
  it writes the lexical form correctly.
- Found while measuring this ADR, filed, and pinned by the suites where a test can show it:

| Issue | Defect | How the suites pin it |
|---|---|---|
| #78 | The preprocessor writes `name (`, and Oxigraph 0.5.5 cannot parse 13 builtins that way, `COALESCE` and `isLiteral` among them. So any LINQ comparison, ordering, aggregate or projection on a value-type member fails on Oxigraph | Oxigraph `Assert.Inconclusive` on the value-type LINQ cases |
| #79 | Editing a value whose stored term differs from Trinity's serialization leaves the old value | Fixed by [0056](0056-a-literal-keeps-its-term.md) |
| #80 | Virtuoso binds a computed boolean as an `Int32` | The anyURI test filters with `DATATYPE` instead |
| #81 | Virtuoso wraps integers at or beyond 64 bits, `long.MinValue` included, stores `xsd:decimal` as a double and lower-cases `INF` | Virtuoso `Assert.Inconclusive` on those cases |
| #82 | The in-memory engine casts a zone-less `xsd:dateTime("…")` in the machine's time zone, and cannot cast `xsd:date` (dotNetRDF) | Not yet |
| #83 | `xsd:time` has no mapping; it reads as a string and writes back as `xsd:string` | Fixed by [0056](0056-a-literal-keeps-its-term.md) |
| #84 | A LINQ comparison on a nullable value-type member throws `NullReferenceException` | The LINQ cases use non-nullable members |
| #85 | XSD coverage. Unmapped datatypes (`time`, `gYear`, `byte`, `hexBinary`, the string subtypes, …) read as `string` and write back as `xsd:string`, and `xsd:duration` years and months become days. A typed-literal fallback is proposed | Fixed by [0056](0056-a-literal-keeps-its-term.md) |

## Related
- [0025](0025-resource-identity-uriref-blanknodes.md), [0026](0026-xsd-dotnet-datatype-mapping.md),
  [0039](0039-resource-write-semantics.md), [0040](0040-numeric-conversion-on-read.md),
  [0048](0048-localized-literals-typed-containers.md), [0052](0052-one-serializer-for-literals-and-iris.md),
  [0015](0015-modernize-target-frameworks-and-ci.md)
