// LICENSE:
//
// Permission is hereby granted, free of charge, to any person obtaining a copy
// of this software and associated documentation files (the "Software"), to deal
// in the Software without restriction, including without limitation the rights
// to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
// copies of the Software, and to permit persons to whom the Software is
// furnished to do so, subject to the following conditions:
//
// The above copyright notice and this permission notice shall be included in
// all copies or substantial portions of the Software.
//
// THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
// IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
// FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
// AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
// LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
// OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN
// THE SOFTWARE.
//
// AUTHORS:
//
//  Moritz Eberl <moritz@semiodesk.com>
//
// Copyright (c) Semiodesk GmbH 2026

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using OpenLink.Data.Virtuoso;

namespace Semiodesk.Trinity.Store.Virtuoso
{
    /// <summary>
    /// Turns what the Virtuoso driver returns for a result cell into the RDF term the server holds.
    /// </summary>
    /// <remarks>
    /// Static and internal so the branches can be tested with constructed provider values: no query reaches
    /// some of them on a 7.2 server, and a branch nothing reaches is one nobody notices breaking.
    /// </remarks>
    internal static class VirtuosoCell
    {
        #region Members

        private const string Xsd = "http://www.w3.org/2001/XMLSchema#";

        private static readonly UriRef XsdInteger = new UriRef(Xsd + "integer");

        private static readonly UriRef XsdDate = new UriRef(Xsd + "date");

        private static readonly UriRef XsdDateTime = new UriRef(Xsd + "dateTime");

        private static readonly UriRef XsdTime = new UriRef(Xsd + "time");

        /// <summary>
        /// The part of a date each of these datatypes has, as a .NET format string.
        /// </summary>
        /// <remarks>
        /// The driver returns a whole date for them, padded with the first month or day. Its own
        /// <c>SqlRdfBox.ToString()</c> knows the first two only.
        /// </remarks>
        private static readonly Dictionary<string, string> PartialDates = new Dictionary<string, string>
        {
            [Xsd + "gYear"] = "yyyy",
            [Xsd + "gYearMonth"] = "yyyy-MM",
            [Xsd + "gMonthDay"] = "--MM-dd",
            [Xsd + "gMonth"] = "--MM",
            [Xsd + "gDay"] = "---dd"
        };

        #endregion

        #region Methods

        /// <summary>
        /// The RDF term of a result cell: a <see cref="UriRef"/>, <see cref="string"/>,
        /// <see cref="LangString"/> or <see cref="TypedLiteral"/>.
        /// </summary>
        /// <param name="cell">A cell value from a Virtuoso results datatable.</param>
        /// <param name="alternate">Receives a second term the server might hold instead, or <c>null</c>. The
        /// driver reports an offset of zero both for <c>Z</c> and for no time zone at all, which are two
        /// different terms (measured on 7.2).</param>
        /// <returns>The term.</returns>
        public static object ParseTerm(object cell, out object alternate)
        {
            alternate = null;

            switch (cell)
            {
                case SqlExtendedString extendedString when extendedString.IsString():
                    return extendedString.ToString();

                case SqlExtendedString extendedString:
                    // Every other extended string is an identifier: a blank node, or an IRI, stored or
                    // computed. A computed one such as DATATYPE(?o) carries a StrType of 65, matching neither
                    // IRI nor BNODE (measured on 7.2), so testing StrType == IRI let it through as an OpenLink
                    // SqlExtendedString. NOTE: a UriRef, for equality that respects the fragment.
                    return new UriRef(extendedString.ToString(), extendedString.IsBlankId());

                case SqlRdfBox box:
                    return ParseBox(box, out alternate);

                case string text:
                    return text;

                case int _:
                case long _:
                    // An xsd:integer. TODO: a computed boolean arrives as one, too (#80).
                    return new TypedLiteral(XsdTypeMapper.SerializeObject(cell), XsdInteger);

                case VirtuosoDateTime date:
                    // An xsd:date. Read from its parts, not with ToUniversalTime(), which took the date for a
                    // local midnight and shifted it by the client's UTC offset. A 7.2 server was not seen to
                    // send one with a time, but the type can hold it.
                    return date.ToXSD_String().IndexOf('T') < 0
                        ? Zoned(Format(date, "yyyy-MM-dd"), date.Offset, XsdDate, out alternate)
                        : Instant(date.Value, date.Era, date.Offset, out alternate);

                case VirtuosoDateTimeOffset dateTime:
                    return Instant(dateTime.DateTime, dateTime.Era, dateTime.Offset, out alternate);

                case DateTime dateTime:
                    return Instant(dateTime, Era.AD, TimeSpan.Zero, out alternate);

                case VirtuosoTimeSpan time:
                    return Zoned(Format(time), time.Offset, XsdTime, out alternate);

                default:
                    // The numbers the server has a native type for.
                    return cell != null && XsdTypeMapper.HasXsdTypeUri(cell.GetType())
                        ? new TypedLiteral(XsdTypeMapper.SerializeObject(cell), XsdTypeMapper.GetXsdTypeUri(cell.GetType()))
                        : cell;
            }
        }

        private static object ParseBox(SqlRdfBox box, out object alternate)
        {
            alternate = null;

            // The language is checked before the datatype, matching the core read path: under RDF 1.1 a
            // language-tagged literal also carries rdf:langString, so a datatype-first test can misread one as
            // a plain typed literal. Virtuoso happens to leave StrType null for tagged literals, which is why
            // the old datatype-first order worked - but it was the inverse of the documented rule and would
            // break the moment that changed (ADR-0048).
            string language = DriverNames.GetLanguage(box);

            if (!string.IsNullOrEmpty(language))
            {
                return new LangString(box.Value.ToString(), language);
            }

            string datatype = DriverNames.GetDatatype(box);

            if (datatype == null)
            {
                return box.Value?.ToString() ?? (object)box;
            }

            if (box.Value is VirtuosoDateTime date && PartialDates.TryGetValue(datatype, out string format))
            {
                return Zoned(Format(date, format), date.Offset, new UriRef(datatype), out alternate);
            }

            return new TypedLiteral(GetText(box.Value, datatype), new UriRef(datatype));
        }

        /// <summary>
        /// The text of a typed literal the driver returns as a string or a number.
        /// </summary>
        private static string GetText(object value, string datatype)
        {
            if (datatype == Xsd + "boolean" && value is int boolean)
            {
                return boolean != 0 ? "true" : "false";
            }

            // Through the mapper, not ToString(): a decimal point is a comma in some cultures.
            return !(value is string) && XsdTypeMapper.HasXsdTypeUri(value.GetType())
                ? XsdTypeMapper.SerializeObject(value)
                : value.ToString();
        }

        private static string Format(VirtuosoDateTime date, string format)
        {
            return (date.Era == Era.BC && format[0] == 'y' ? "-" : "")
                + date.Value.ToString(format, CultureInfo.InvariantCulture);
        }

        /// <remarks>
        /// <para>
        /// Neither of the driver's two forms is the lexical one (measured on 7.2). <c>ToString()</c> pads a
        /// fraction to seven digits and drops the zone; <c>ToXSD_String()</c> always writes milliseconds.
        /// </para>
        /// <para>
        /// The driver adds the offset to the time in UTC and does not wrap the sum, so it reports
        /// <c>20:00:00-05:00</c> as minus four hours and <c>01:00:00+02:00</c> as 25.
        /// </para>
        /// </remarks>
        private static string Format(VirtuosoTimeSpan time)
        {
            long ticks = time.Value.Ticks % TimeSpan.TicksPerDay;

            string text = TimeSpan.FromTicks(ticks < 0 ? ticks + TimeSpan.TicksPerDay : ticks).ToString("c", CultureInfo.InvariantCulture);

            return text.IndexOf('.') < 0 ? text : text.TrimEnd('0');
        }

        /// <summary>
        /// An <c>xsd:dateTime</c>. With an offset of zero it is taken for one with <c>Z</c>, which Trinity
        /// writes.
        /// </summary>
        private static TypedLiteral Instant(DateTime value, Era era, TimeSpan offset, out object alternate)
        {
            string text = (era == Era.BC ? "-" : "")
                + value.ToString("yyyy-MM-ddTHH:mm:ss.FFFFFFF", CultureInfo.InvariantCulture);

            alternate = offset == TimeSpan.Zero ? new TypedLiteral(text, XsdDateTime) : null;

            return new TypedLiteral(text + (offset == TimeSpan.Zero ? "Z" : FormatOffset(offset)), XsdDateTime);
        }

        /// <summary>
        /// A date, a part of one, or a time. With an offset of zero it is taken for one without a zone, which is
        /// the usual spelling.
        /// </summary>
        private static TypedLiteral Zoned(string text, TimeSpan offset, UriRef datatype, out object alternate)
        {
            alternate = offset == TimeSpan.Zero ? new TypedLiteral(text + "Z", datatype) : null;

            return new TypedLiteral(offset == TimeSpan.Zero ? text : text + FormatOffset(offset), datatype);
        }

        private static string FormatOffset(TimeSpan offset)
        {
            return (offset < TimeSpan.Zero ? "-" : "+") + offset.ToString(@"hh\:mm", CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// Reads an IRI or a blank node.
        /// </summary>
        /// <remarks>
        /// A result table and JSON name a blank node <c>nodeID://b1</c>, and N-Triples names the same one
        /// <c>_:vb1</c> (measured on 7.2). Only the first can be used in an update.
        /// </remarks>
        public static UriRef CreateIdentifier(string identifier)
        {
            if (identifier.StartsWith("_:v", StringComparison.Ordinal))
            {
                identifier = "nodeID://" + identifier.Substring(3);
            }

            return new UriRef(identifier, identifier.StartsWith("nodeID://", StringComparison.Ordinal));
        }

        /// <summary>
        /// Creates a typed literal from a text result.
        /// </summary>
        /// <param name="text">The text the server wrote for it.</param>
        /// <param name="datatype">Its datatype.</param>
        public static TypedLiteral CreateLiteral(string text, string datatype)
        {
            return new TypedLiteral(ReadText(text, datatype), new UriRef(datatype));
        }

        /// <remarks>
        /// The server holds a boolean and a floating-point number as a binary value, so there is no stored text
        /// to preserve, and it writes the number with twenty digits. This gives it the text the driver's result
        /// cells get.
        /// </remarks>
        private static string ReadText(string value, string datatype)
        {
            switch (datatype)
            {
                case Xsd + "boolean":
                    return value == "1" ? "true" : value == "0" ? "false" : value;

                case Xsd + "double":
                    return TryReadDouble(value, out double number) ? XsdTypeMapper.SerializeObject(number) : value;

                case Xsd + "float":
                    return TryReadDouble(value, out double single) ? XsdTypeMapper.SerializeObject((float)single) : value;

                default:
                    return value;
            }
        }

        private static bool TryReadDouble(string value, out double number)
        {
            switch (value.ToUpperInvariant())
            {
                case "INF":
                    number = double.PositiveInfinity;
                    return true;

                case "-INF":
                    number = double.NegativeInfinity;
                    return true;

                case "NAN":
                    number = double.NaN;
                    return true;

                default:
                    return double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out number);
            }
        }

        #endregion

        /// <summary>
        /// Reads the datatype and language of a literal, asking the server again for one the driver does not
        /// know yet.
        /// </summary>
        /// <remarks>
        /// <para>
        /// The server sends a number for either, and the driver loads the names once per connection. A datatype
        /// or language first used after that has no name, and the driver then reports <c>null</c>, the same as
        /// for a plain string: a literal Trinity had just written read back without its datatype (ADR-0056).
        /// </para>
        /// <para>
        /// The number and the cache are not public, hence the reflection. The driver is a vendored binary, so
        /// they change only when someone replaces it, and
        /// <c>VirtuosoLiteralRoundTripTest.ADatatypeFirstUsedOnThisConnectionKeepsItsName</c> covers them.
        /// </para>
        /// </remarks>
        private static class DriverNames
        {
            /// <summary>The number the server sends for "none", for datatypes and languages alike.</summary>
            private const short None = 257;

            private const BindingFlags Fields = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

            private static readonly FieldInfo Connection = typeof(SqlRdfBox).GetField("connection", Fields);

            private static readonly FieldInfo DatatypeKey = typeof(SqlRdfBox).GetField("rb_type", Fields);

            private static readonly FieldInfo LanguageKey = typeof(SqlRdfBox).GetField("rb_lang", Fields);

            private static readonly FieldInfo Datatypes = Connection.FieldType.GetField("rdf_type_hash", Fields);

            private static readonly FieldInfo Languages = Connection.FieldType.GetField("rdf_lang_hash", Fields);

            public static string GetDatatype(SqlRdfBox box)
            {
                return box.StrType ?? (Forget(box, DatatypeKey, Datatypes) ? box.StrType : null);
            }

            public static string GetLanguage(SqlRdfBox box)
            {
                return box.StrLang ?? (Forget(box, LanguageKey, Languages) ? box.StrLang : null);
            }

            /// <summary>
            /// Empties the driver's names if the box has one that is missing, which makes it load them again.
            /// </summary>
            private static bool Forget(SqlRdfBox box, FieldInfo key, FieldInfo names)
            {
                short number = (short)key.GetValue(box);

                if (number == None)
                {
                    return false;
                }

                var cache = (Dictionary<int, string>)names.GetValue(Connection.GetValue(box));

                if (cache.ContainsKey(number))
                {
                    return false;
                }

                cache.Clear();

                return true;
            }
        }
    }
}
