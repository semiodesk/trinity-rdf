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
    /// What a literal's datatype reads into, without a store (ADR-0053).
    /// </summary>
    [TestFixture]
    public class XsdTypeMapperTest
    {
        private const string Xsd = "http://www.w3.org/2001/XMLSchema#";

        private static object Read(string lexical, string datatype)
        {
            return XsdTypeMapper.DeserializeString(lexical, new Uri(Xsd + datatype));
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
        /// A lexical form its datatype cannot read comes back as the string, so one such literal cannot
        /// fail a whole query.
        /// </summary>
        [TestCase("123456789012345678901234567890", "integer")]
        [TestCase("4294967296", "int")]
        [TestCase("abc", "int")]
        [TestCase("abc", "dateTime")]
        [TestCase("2026-13-01", "date")]
        public void AnUnreadableLexicalFormReadsAsTheString(string lexical, string datatype)
        {
            Assert.AreEqual(lexical, Read(lexical, datatype));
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
            Assert.AreEqual("true", Read("true", "boolean_"));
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
        public void ADateOutsideDateOnlyReadsAsTheString(string lexical)
        {
            Assert.AreEqual(lexical, Read(lexical, "date"));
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
