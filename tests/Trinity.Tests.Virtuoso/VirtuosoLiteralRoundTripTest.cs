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
using NUnit.Framework;
using Semiodesk.Trinity.Tests.Store;

namespace Semiodesk.Trinity.Tests.Virtuoso
{
    /// <summary>
    /// Runs the literal round-trip suite against Virtuoso (ADR-0053).
    /// </summary>
    [TestFixture]
    public class VirtuosoLiteralRoundTripTest : LiteralRoundTripTest<VirtuosoTestSetup>
    {
        /// <summary>
        /// Virtuoso turns every integer datatype into <c>xsd:integer</c> in the <c>INSERT</c> template a commit uses.
        /// </summary>
        /// <remarks>
        /// Measured on 7.2; <c>INSERT DATA</c> keeps them. Reading one and editing it works, which
        /// <c>StoredTermEditTest</c> covers.
        /// </remarks>
        [TestCaseSource(nameof(Literals))]
        public override void ALiteralKeepsItsTextAndDatatype(string lexical, UriRef datatype)
        {
            if (datatype.Fragment.EndsWith("eInteger"))
            {
                Assert.Inconclusive("Virtuoso writes every integer datatype as xsd:integer.");
            }

            base.ALiteralKeepsItsTextAndDatatype(lexical, datatype);
        }

        [Test]
        public override void ADurationOfYearsOrMonthsKeepsItsLiteral()
        {
            Assert.Inconclusive("Virtuoso cannot store an xsd:duration.");
        }

        [Test]
        public override void ATimeFindsItsResourceAsAParameter()
        {
            Assert.Inconclusive("Virtuoso cannot parse an xsd:time in a filter: DT011.");
        }

        [Test]
        public override void ATimeFindsItsResourceInLinq()
        {
            Assert.Inconclusive("Virtuoso cannot parse an xsd:time in a filter: DT011.");
        }

        /// <summary>
        /// A datatype and a language are read with their names when they are first used after the connection
        /// loaded the names it knows.
        /// </summary>
        /// <remarks>
        /// The driver loads both lists once per connection and reports an unknown number as none, so the literal
        /// read back as a plain string.
        /// </remarks>
        [Test]
        public void ADatatypeFirstUsedOnThisConnectionKeepsItsName()
        {
            var subject = BaseUri.GetUriRef("driver-names");

            // Distinct per run: the server keeps a datatype for good once it has seen it.
            for (int i = 0; i < 2; i++)
            {
                var literal = new TypedLiteral("a", new Uri("http://example.org/datatype#" + Guid.NewGuid().ToString("N")));
                var tagged = new LangString("a", "x-" + Guid.NewGuid().ToString("N").Substring(0, 8));

                var resource = Model1.CreateResource(subject) as Resource;
                resource.AddProperty(new Property(new Uri("semio:test:own")), literal);
                resource.AddProperty(new Property(new Uri("semio:test:tagged")), tagged.Value, tagged.Language);
                resource.Commit();

                var reloaded = Model1.GetResource(subject);

                CollectionAssert.AreEqual(new object[] { literal }, reloaded.ListValues(new Property(new Uri("semio:test:own"))));
                CollectionAssert.AreEqual(new object[] { tagged }, reloaded.ListValues(new Property(new Uri("semio:test:tagged"))));

                Model1.DeleteResource(subject);
            }
        }
    }
}
