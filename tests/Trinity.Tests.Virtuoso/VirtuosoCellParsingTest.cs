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
using OpenLink.Data.Virtuoso;
using Semiodesk.Trinity.Store.Virtuoso;
using System;

namespace Semiodesk.Trinity.Tests.Virtuoso
{
    /// <summary>
    /// What a Virtuoso result cell becomes, for each provider type, with no server (ADR-0053).
    /// </summary>
    /// <remarks>
    /// The store suite reaches most branches, but a 7.2 server was not seen to produce every shape - a
    /// <c>VirtuosoDateTime</c> carrying a time, an extended string flagged as a string - so each is
    /// constructed here. The contract is the dotNetRDF parser's: no provider type reaches the caller.
    /// </remarks>
    [TestFixture]
    public class VirtuosoCellParsingTest
    {
        [TestCase(1, "IRI")]
        [TestCase(65, "a computed IRI, such as DATATYPE(?o)")]
        [TestCase(0, "an IRI with no StrType")]
        public void AnIdentifierIsAUriRef(int strType, string what)
        {
            object value = VirtuosoSparqlQueryResult.ParseCellValue(new SqlExtendedString("http://example.org/a#f", strType));

            Assert.IsInstanceOf<UriRef>(value, what);
            Assert.AreEqual(new UriRef("http://example.org/a#f"), value);
            Assert.IsFalse(((UriRef)value).IsBlankId());
        }

        [Test]
        public void AnExtendedStringFlaggedAsAStringIsAString()
        {
            Assert.AreEqual("text", VirtuosoSparqlQueryResult.ParseCellValue(new SqlExtendedString("text", 2)));
        }

        /// <summary>
        /// A dateTime reads as UTC whatever kind the provider gives it, as every other store reads it.
        /// </summary>
        [TestCase(DateTimeKind.Unspecified)]
        [TestCase(DateTimeKind.Utc)]
        public void ADateTimeReadsAsUtc(DateTimeKind kind)
        {
            object value = VirtuosoSparqlQueryResult.ParseCellValue(new VirtuosoDateTime(2026, 9, 21, 10, 15, 0, kind));

            Assert.AreEqual(new DateTime(2026, 9, 21, 10, 15, 0, DateTimeKind.Utc), value);
            Assert.AreEqual(DateTimeKind.Utc, ((DateTime)value).Kind);
        }

        /// <summary>
        /// An xsd:time binds as its lexical form, as on the other stores (#83), not as the provider type.
        /// </summary>
        [Test]
        public void ATimeIsItsLexicalForm()
        {
            Assert.AreEqual("10:15:00", VirtuosoSparqlQueryResult.ParseCellValue(new VirtuosoTimeSpan(10, 15, 0)));
        }

        [Test]
        public void ANumberPassesThrough()
        {
            Assert.AreEqual(42, VirtuosoSparqlQueryResult.ParseCellValue(42));
            Assert.AreEqual(42L, VirtuosoSparqlQueryResult.ParseCellValue(42L));
        }
    }
}
