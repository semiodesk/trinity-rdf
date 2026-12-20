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
using Semiodesk.Trinity.Tests.Store;

namespace Semiodesk.Trinity.Tests.Oxigraph
{
    /// <summary>
    /// Runs the literal round-trip suite against Oxigraph (ADR-0053).
    /// </summary>
    [TestFixture]
    public class OxigraphLiteralRoundTripTest : LiteralRoundTripTest<OxigraphTestSetup>
    {
        /// <summary>
        /// The translator compares a value-type member through <c>COALESCE</c>, and the preprocessor writes it
        /// as <c>COALESCE (</c>, which Oxigraph cannot parse, 0.5.5 and 0.5.14 alike (#78).
        /// </summary>
        [Test]
        public override void ADateTimePropertyOverADateCanBeProjected()
        {
            Assert.Inconclusive("Oxigraph cannot parse \"COALESCE (\" (#78).");
        }

        /// <summary>
        /// The translator compares a value-type member through <c>COALESCE</c>, and the preprocessor writes it
        /// as <c>COALESCE (</c>, which Oxigraph cannot parse, 0.5.5 and 0.5.14 alike (#78).
        /// </summary>
        [Test]
        public override void ADateFindsItsResourceInLinq()
        {
            Assert.Inconclusive("Oxigraph cannot parse \"COALESCE (\" (#78).");
        }

        /// <summary>
        /// The translator compares a value-type member through <c>COALESCE</c>, and the preprocessor writes it
        /// as <c>COALESCE (</c>, which Oxigraph cannot parse, 0.5.5 and 0.5.14 alike (#78).
        /// </summary>
        [Test]
        public override void ADateTimeFindsItsResourceInLinq()
        {
            Assert.Inconclusive("Oxigraph cannot parse \"COALESCE (\" (#78).");
        }

        /// <summary>
        /// The translator compares a value-type member through <c>COALESCE</c>, and the preprocessor writes it
        /// as <c>COALESCE (</c>, which Oxigraph cannot parse, 0.5.5 and 0.5.14 alike (#78).
        /// </summary>
        [Test]
        public override void ATimeFindsItsResourceInLinq()
        {
            Assert.Inconclusive("Oxigraph cannot parse \"COALESCE (\" (#78).");
        }

        [Test]
        public override void TimesCompareInLinqAsInDotNet()
        {
            Assert.Inconclusive("Oxigraph cannot parse \"COALESCE (\" (#78).");
        }
    }
}
