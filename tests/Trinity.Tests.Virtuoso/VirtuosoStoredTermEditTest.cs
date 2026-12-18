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
    /// Runs the stored-literal edit suite against Virtuoso (ADR-0056).
    /// </summary>
    [TestFixture]
    public class VirtuosoStoredTermEditTest : StoredTermEditTest<VirtuosoTestSetup>
    {
        /// <summary>
        /// Virtuoso takes an <c>xsd:time</c> in a <c>DATA</c> block only, and staging needs patterns.
        /// </summary>
        /// <remarks>
        /// Measured on 7.2: <c>DT011: Cannot convert T10:15:00 to time</c>. The commit has to say so, because the
        /// store swallows most server errors (#50) and the edit would be lost.
        /// </remarks>
        [TestCaseSource(nameof(Edits))]
        public override void AStagedEditReplacesTheStoredTerm(string property, string term, Action<StoredTermThing> edit, string expected)
        {
            if (property != "time")
            {
                base.AStagedEditReplacesTheStoredTerm(property, term, edit, expected);

                return;
            }

            var e = Assert.Throws<InvalidQueryException>(() => base.AStagedEditReplacesTheStoredTerm(property, term, edit, expected));

            StringAssert.Contains("DT011", e.Message);
        }

        /// <summary>
        /// Virtuoso writes every integer datatype as an <c>xsd:integer</c> in a commit.
        /// </summary>
        /// <remarks>
        /// Measured on 7.2: the <c>INSERT</c> template a commit uses converts <c>xsd:int</c>, <c>xsd:long</c> and
        /// the other integer datatypes; an <c>INSERT DATA</c> block keeps them. A decimal stays an
        /// <c>xsd:decimal</c>. Deleting matches by value, in a template and in <c>DELETE DATA</c>, so it takes
        /// these and <c>"7.0"^^xsd:decimal</c> for one.
        /// </remarks>
        [TestCase("007", "int", "7", "int")]
        [TestCase("7", "int", "7", "integer")]
        [TestCase("7", "integer", "7", "int")]
        [TestCase("7", "integer", "7.0", "decimal")]
        [TestCase("2026-09-21T10:15:00", "dateTime", "2026-09-21T10:15:00Z", "dateTime")]
        [TestCase("a", "string", "a", "token")]
        [TestCase("a", "token", "a", "string")]
        public override void ALiteralOfAnotherDatatypeReplacesTheStoredTerm(string text, string datatype, string newText, string newDatatype)
        {
            if (datatype == "integer" || newDatatype == "integer")
            {
                Assert.Inconclusive("Virtuoso turns every integer datatype into xsd:integer in a commit.");
            }

            base.ALiteralOfAnotherDatatypeReplacesTheStoredTerm(text, datatype, newText, newDatatype);
        }

        /// <summary>
        /// A time whose text is not one is stored as it is, and so is the rest of the commit.
        /// </summary>
        /// <remarks>
        /// The times go into an operation of their own, after the delete. A server refusing this one would leave
        /// the resource without the old value and without the new one.
        /// </remarks>
        [Test]
        public void ATimeWithTextThatIsNotOneIsStored()
        {
            var uri = BaseUri.GetUriRef("malformed-time");
            var xsd = "http://www.w3.org/2001/XMLSchema#";

            var thing = Model1.CreateResource<StoredTermThing>(uri);
            thing.Literal = new TypedLiteral("a", new UriRef(xsd + "token"));
            thing.Note = "old";
            thing.Commit();

            var time = new TypedLiteral("25:99:00", new UriRef(xsd + "time"));

            thing = Model1.GetResource<StoredTermThing>(uri);
            thing.Literal = time;
            thing.Note = "new";
            thing.Commit();

            var stored = Model1.GetResource<StoredTermThing>(uri);

            Assert.AreEqual("new", stored.Note);
            Assert.AreEqual(time, stored.Literal);
        }

        [Test]
        public override void AddingToAnotherModelKeepsBothTermsOfAValue()
        {
            Assert.Inconclusive("Virtuoso turns every integer datatype into xsd:integer in a commit, so one term is left.");
        }
    }
}
