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
//  Sebastian Faubel <sebastian@semiodesk.com>
//
// Copyright (c) Semiodesk GmbH 2026

using System.Linq;
using NUnit.Framework;
using Semiodesk.Trinity.Tests.Store;

namespace Semiodesk.Trinity.Tests.Virtuoso
{
    /// <summary>
    /// Runs the store-independent layered-model suite against Virtuoso.
    /// </summary>
    [TestFixture]
    public class VirtuosoLayeredModelTest : LayeredModelTest<VirtuosoTestSetup>
    {
        /// <summary>
        /// A page of a caller's query reads the view: the subjects the caller's ordering puts there, a value staged
        /// for removal absent and a staged addition present (#102).
        /// </summary>
        /// <remarks>
        /// Here, not in the shared suite: only Virtuoso pages a query result (#103). ADR-0041 lists the paged read
        /// among those a view honours, and nothing ran it.
        /// </remarks>
        [Test]
        public void APageOfACallersQueryReadsTheView()
        {
            UriRef r3 = BaseUri.GetUriRef("lr3");

            GivenBaselineResource(R1, "kept");
            GivenBaselineResource(R2, "removed");
            StageRemoval(R2, to.uniqueStringTest);

            var added = Additions.CreateResource<MappingTestClass>(r3);
            added.uniqueStringTest = "added";
            added.Commit();

            ISparqlQuery Query() => new SparqlQuery("SELECT ?s ?p ?o WHERE { ?s ?p ?o . ?s a @type . } ORDER BY ?s")
                .Bind("@type", to.TestClass);

            var page = View.ExecuteQuery(Query()).GetResources<MappingTestClass>(0, 10).ToDictionary(r => r.Uri);

            CollectionAssert.AreEquivalent(new[] { R1, R2, r3 }, page.Keys);
            Assert.AreEqual("kept", page[R1].uniqueStringTest);
            Assert.IsNull(page[R2].uniqueStringTest, "the value staged for removal");
            Assert.AreEqual("added", page[r3].uniqueStringTest);

            CollectionAssert.AreEqual(new[] { R2 }, View.ExecuteQuery(Query()).GetResources<MappingTestClass>(1, 1).Select(r => r.Uri),
                "the second subject in the caller's order");
        }
    }
}
