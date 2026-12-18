# 0026. XSD ↔ .NET datatype mapping with culture-invariant literals

Date: 2026-07-13 (grounding decision, original to the design)

## Status
Accepted

## Context
RDF literals carry XSD datatypes; .NET has its own primitive types. The mapping between them
must be lossless and **culture-independent** — a `decimal`, `double`, or `dateTime` must
serialize identically regardless of the machine's locale.

## Decision
`XsdTypeMapper` (`Trinity/XsdTypeMapper.cs`) holds bidirectional dictionaries (`NativeToXsd`,
`XsdToNative`) for a fixed set of primitives — integer family, `decimal`/`double`/`float`,
`bool`, `DateTime`→`xsd:dateTime`, `TimeSpan`→`xsd:duration`, `byte[]`→`xsd:base64Binary`,
`Uri`→`xsd:anyURI` — plus per-type serialize/deserialize delegates built on
`System.Xml.XmlConvert`, which uses the **invariant** XSD lexical forms. `PropertyMapping<T>`
restricts `T` to these supported types (plus `IResource`/`Uri`/tuple/lists).

## Consequences
- Stable, locale-independent round-tripping of typed literals.
- The supported type set is **fixed and hardcoded**; ~~unknown datatypes fall back to `string`~~.
  There is no extension point for custom datatypes. Since [0056](0056-a-literal-keeps-its-term.md) an
  unknown datatype reads as a `TypedLiteral`, which keeps the text and the datatype.
- ~~Minor inconsistencies to tidy (`boolean_` alias; `xsd:integer`→`Int32` vs
  `xsd:nonNegativeInteger`→`UInt64`).~~ Both settled by
  [0053](0053-literal-datatypes-that-round-trip.md):
  - `xsd:integer` reads into the narrowest of `Int32`, `Int64` and `decimal`.
  - The `xsd:boolean_` read alias was dropped in 2.0. Trinity wrote booleans with that made-up datatype
    until November 2017 (`0a9d539`). Every listed release since 1.0.0-rc001 writes `xsd:boolean`
    (#80).

## `DateTime` round-trip bug — fixed (2.0)
A stored UTC `DateTime` came back **one hour off** in a UTC+1 zone, quarantining
`LinqTestBase.CanSelectDateTimeWithBinaryExpression`. Cause: `DeserializeDateTime` tried
`DateTime.TryParse(str, out …)` first, and with default styles that **converts a value carrying an
explicit UTC designator (`…Z`) into the local time zone**, returning `Kind = Local`. So
`1948-02-04T00:00:00Z` read back as `1948-02-04 01:00`. It also parsed under the ambient culture,
contradicting this ADR's culture-invariance.

Fixed by parsing with `DateTimeStyles.RoundtripKind` and `CultureInfo.InvariantCulture`, which keeps a
`Z` value at its UTC reading (and preserves an explicit offset). This was **not** caused by net8 (the
earlier suspicion) nor by dotNetRDF 3.x — it reproduced identically on 2.7 and 3.5.2.

Note the resulting contract: serialization normalizes through
`XmlDateTimeSerializationMode.Utc`, so **a `DateTime` round-trips as the same instant, not
necessarily the same clock reading or `Kind`** — a `Local`/`Unspecified` value comes back as `Utc`.
Trinity's tests compare instants (`ToUniversalTime()`) accordingly.

## Revival notes
Consider an extensible datatype registry, add missing common XSD types, and unify with the
localized-literal path ([0027](0027-localized-literals.md)).

The localized half is answered by [0048](0048-localized-literals-typed-containers.md), which removes
this mapper's `Tuple<string,CultureInfo>` serializer (it dropped the culture) and its `string[]`
parse output in favour of a single `LangString`. The extensible datatype registry remains open.

## Related
- [0027](0027-localized-literals.md), [0002](0002-attribute-based-object-mapping.md)
- [0048](0048-localized-literals-typed-containers.md) — unifies the localized-literal path
- [0053](0053-literal-datatypes-that-round-trip.md) — `xsd:date` as `DateOnly`, every `xsd:dateTime`
  read as UTC, `xsd:anyURI` as `AnyUri`, `xsd:integer` beyond `Int32`
- [0056](0056-a-literal-keeps-its-term.md) — `TypedLiteral` for every other datatype, `xsd:time` as
  `TimeOnly`, `xsd:unsignedByte` as `byte`, `xsd:byte` as `sbyte`
