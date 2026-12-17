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

using NUnit.Framework;
using System;

namespace Semiodesk.Trinity.Tests
{
    /// <summary>
    /// What a literal's datatype reads into, without a store (ADR-0053, ADR-0056).
    /// </summary>
    [TestFixture]
    public class XsdTypeMapperTest
    {
        private const string Xsd = "http://www.w3.org/2001/XMLSchema#";

        private static object Read(string lexical, string datatype)
        {
            return XsdTypeMapper.DeserializeString(lexical, new Uri(Xsd + datatype));
        }

        private static TypedLiteral Literal(string lexical, string datatype)
        {
            return new TypedLiteral(lexical, new Uri(Xsd + datatype));
        }

        #region xsd:integer

        [TestCase("42", typeof(int))]
        [TestCase("-2147483648", typeof(int))]
        [TestCase("2147483648", typeof(long))]
        [TestCase("-9223372036854775808", typeof(long))]
        [TestCase("9223372036854775808", typeof(decimal))]
        public void AnIntegerReadsIntoTheNarrowestTypeThatHoldsIt(string lexical, Type expected)
        {
            object value = Read(lexical, "integer");

            Assert.IsInstanceOf(expected, value);
            Assert.AreEqual(lexical, Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture));
        }

        #endregion

        #region Unreadable lexical forms

        /// <summary>
        /// A lexical form its datatype cannot read comes back as it is, so one such literal cannot fail a
        /// whole query, and is written back unchanged (ADR-0056).
        /// </summary>
        [TestCase("123456789012345678901234567890", "integer")]
        [TestCase("4294967296", "int")]
        [TestCase("abc", "int")]
        [TestCase("abc", "dateTime")]
        [TestCase("2026-13-01", "date")]
        [TestCase("24:00:00", "time")]
        [TestCase("10:15", "time")]
        [TestCase("10:15:00+2:00", "time")]
        [TestCase("10:15:00.12345678", "time")]
        [TestCase("P1", "duration")]
        public void AnUnreadableLexicalFormReadsAsATypedLiteral(string lexical, string datatype)
        {
            Assert.AreEqual(Literal(lexical, datatype), Read(lexical, datatype));
        }

        /// <summary>
        /// The legacy <c>xsd:boolean_</c> is an unknown datatype like any other.
        /// </summary>
        /// <remarks>
        /// Trinity wrote booleans with this made-up datatype until November 2017. It was read as a
        /// <c>bool</c> until 2.0, which drops it: every listed release since 1.0.0-rc001 (June 2018) writes
        /// <c>xsd:boolean</c> (#80).
        /// </remarks>
        [Test]
        public void TheLegacyBooleanDatatypeIsNoLongerRead()
        {
            Assert.AreEqual(Literal("true", "boolean_"), Read("true", "boolean_"));
            Assert.AreEqual(true, Read("true", "boolean"));
        }

        #endregion

        #region xsd:date and xsd:dateTime

        [TestCase("2026-09-21")]
        [TestCase("2026-09-21Z")]
        [TestCase("2026-09-21+02:00")]
        [TestCase("2026-09-21-11:30")]
        public void ADateReadsAsItsCalendarDate(string lexical)
        {
            Assert.AreEqual(new DateOnly(2026, 9, 21), Read(lexical, "date"));
        }

        [TestCase("0000-01-01")]
        [TestCase("-0001-01-01")]
        [TestCase("10000-01-01")]
        [TestCase("2026-09-21+2:00")]
        [TestCase("2026-09-21T00:00:00")]
        public void ADateOutsideDateOnlyReadsAsATypedLiteral(string lexical)
        {
            Assert.AreEqual(Literal(lexical, "date"), Read(lexical, "date"));
        }

        [Test]
        public void ADateWritesBackAsADate()
        {
            Assert.AreEqual("\"2026-09-21\"^^<" + Xsd + "date>", SparqlSerializer.SerializeValue(new DateOnly(2026, 9, 21)));
        }

        /// <summary>
        /// A zone-less dateTime reads as UTC, so writing it back keeps its clock reading on any machine.
        /// </summary>
        [TestCase("2026-09-21T10:15:00", 10)]
        [TestCase("2026-09-21T10:15:00Z", 10)]
        [TestCase("2026-09-21T10:15:00+02:00", 8)]
        public void ADateTimeReadsAsUtc(string lexical, int hour)
        {
            var value = (DateTime)Read(lexical, "dateTime");

            Assert.AreEqual(DateTimeKind.Utc, value.Kind);
            Assert.AreEqual(new DateTime(2026, 9, 21, hour, 15, 0, DateTimeKind.Utc), value);
            Assert.AreEqual("\"2026-09-21T" + hour.ToString("00") + ":15:00Z\"^^<" + Xsd + "dateTime>", SparqlSerializer.SerializeValue(value));
        }

        #endregion

        #region xsd:time and xsd:duration

        [TestCase("10:15:00", "10:15:00")]
        [TestCase("10:15:00Z", "10:15:00")]
        [TestCase("10:15:00.2500+02:00", "10:15:00.25")]
        [TestCase("00:00:00-11:30", "00:00:00")]
        [TestCase("23:59:59.9999999", "23:59:59.9999999")]
        public void ATimeReadsAsItsTimeOfDay(string lexical, string written)
        {
            var value = (TimeOnly)Read(lexical, "time");

            Assert.AreEqual(TimeOnly.Parse(written, System.Globalization.CultureInfo.InvariantCulture), value);
            Assert.AreEqual("\"" + written + "\"^^<" + Xsd + "time>", SparqlSerializer.SerializeValue(value));
        }

        /// <summary>
        /// A duration of years or months has no fixed length, so it is no <c>TimeSpan</c>.
        /// </summary>
        /// <remarks>
        /// .NET reads <c>P1Y</c> as 365 days, and it was written back as <c>P365D</c>.
        /// </remarks>
        [TestCase("P1Y")]
        [TestCase("-P1Y")]
        [TestCase("P10M")]
        [TestCase("P0Y1M3DT2H")]
        public void ADurationOfYearsOrMonthsReadsAsATypedLiteral(string lexical)
        {
            Assert.AreEqual(Literal(lexical, "duration"), Read(lexical, "duration"));
        }

        [TestCase("PT36H", 36 * 60)]
        [TestCase("P1DT12H", 36 * 60)]
        [TestCase("PT5M", 5)]
        [TestCase("-PT5M", -5)]
        [TestCase("P0Y0M0DT1H", 60)]
        public void AnyOtherDurationReadsAsATimeSpan(string lexical, int minutes)
        {
            Assert.AreEqual(TimeSpan.FromMinutes(minutes), Read(lexical, "duration"));
        }

        #endregion

        #region xsd:byte, xsd:unsignedByte and xsd:string

        [Test]
        public void ABytesSignDecidesItsDatatype()
        {
            Assert.AreEqual("\"200\"^^<" + Xsd + "unsignedByte>", SparqlSerializer.SerializeValue((byte)200));
            Assert.AreEqual("\"-5\"^^<" + Xsd + "byte>", SparqlSerializer.SerializeValue((sbyte)-5));
            Assert.AreEqual((byte)200, Read("200", "unsignedByte"));
            Assert.AreEqual((sbyte)-5, Read("-5", "byte"));
            Assert.AreEqual(Literal("200", "byte"), Read("200", "byte"), "Out of range.");
        }

        [Test]
        public void AStringReadsAsAString()
        {
            Assert.AreEqual("a", Read("a", "string"));
        }

        #endregion

        #region TypedLiteral

        [TestCase("token")]
        [TestCase("gYear")]
        [TestCase("hexBinary")]
        [TestCase("dayTimeDuration")]
        [TestCase("positiveInteger")]
        public void ADatatypeWithNoNetTypeReadsAsATypedLiteral(string datatype)
        {
            Assert.AreEqual(Literal("1", datatype), Read("1", datatype));
            Assert.AreEqual("\"1\"^^<" + Xsd + datatype + ">", SparqlSerializer.SerializeValue(Read("1", datatype)));
        }

        /// <summary>
        /// A datatype that cannot be written must not make its resource unreadable: the commit snapshot
        /// serializes every value on read.
        /// </summary>
        [Test]
        public void ADatatypeThatCannotBeWrittenReadsAsAString()
        {
            Assert.AreEqual("a", XsdTypeMapper.DeserializeString("a", new Uri("http://example.org/a b")));
        }

        [Test]
        public void ATypedLiteralComparesByTextAndDatatype()
        {
            Assert.IsTrue(Literal("7", "integer") == Literal("7", "integer"));
            Assert.AreEqual(Literal("7", "integer").GetHashCode(), Literal("7", "integer").GetHashCode());
            Assert.IsTrue(Literal("7", "integer") != Literal("007", "integer"));
            Assert.IsTrue(Literal("7", "integer") != Literal("7", "int"), "The datatypes differ in the fragment only.");
            Assert.IsFalse(Literal("7", "integer").Equals("7"));
            Assert.IsFalse(Literal("7", "integer") == null);
            Assert.AreEqual("7", Literal("7", "integer").ToString());
            Assert.Throws<ArgumentNullException>(() => new TypedLiteral(null, new Uri(Xsd + "int")));
            Assert.Throws<ArgumentNullException>(() => new TypedLiteral("7", null));
        }

        #endregion

        #region xsd:anyURI

        [TestCase("https://example.org/ds.pdf")]
        [TestCase("ds.pdf")]
        [TestCase("HTTPS://Example.org/a%20b")]
        public void AnAnyUriReadsAsItsLexicalForm(string lexical)
        {
            var value = Read(lexical, "anyURI");

            Assert.IsInstanceOf<AnyUri>(value);
            Assert.AreEqual(lexical, ((AnyUri)value).Value, "Kept verbatim, never normalized through Uri.");
        }

        [Test]
        public void AnAnyUriWritesBackAsALiteralAndAUriAsAnIri()
        {
            Assert.AreEqual("\"https://x/a\"^^<" + Xsd + "anyURI>", SparqlSerializer.SerializeValue(new AnyUri("https://x/a")));
            Assert.AreEqual("<https://x/a>", SparqlSerializer.SerializeValue(new Uri("https://x/a")));
        }

        [Test]
        public void AnAnyUriComparesByItsLexicalForm()
        {
            Assert.IsTrue(new AnyUri("https://x/a#f") == new AnyUri("https://x/a#f"));
            Assert.IsTrue(new AnyUri("https://x/a#f") != new AnyUri("https://x/a#g"));
            Assert.IsTrue(new AnyUri("https://x/a") != new AnyUri("HTTPS://X/a"));
            Assert.IsFalse(new AnyUri("https://x/a").Equals(new Uri("https://x/a")));
            Assert.AreEqual(new AnyUri("a").GetHashCode(), new AnyUri("a").GetHashCode());
            Assert.Throws<ArgumentNullException>(() => new AnyUri(null));
        }

        [Test]
        public void AnAnyUriPrintsAndSerializesAsItsLexicalForm()
        {
            Assert.AreEqual("ds.pdf", new AnyUri("ds.pdf").ToString());
            Assert.AreEqual("ds.pdf", XsdTypeMapper.SerializeAnyUri(new AnyUri("ds.pdf")));
            Assert.Throws<ArgumentException>(() => XsdTypeMapper.SerializeAnyUri("ds.pdf"), "A string is not an anyURI.");
        }

        #endregion
    }
}
