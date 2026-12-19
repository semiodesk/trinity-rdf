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
// Copyright (c) Semiodesk GmbH 2015-2019

using NUnit.Framework;
using Semiodesk.Trinity.Tests.Store;
using System.Linq;

namespace Semiodesk.Trinity.Tests.Virtuoso
{
    [TestFixture]
    public class VirtuosoModelGroupTest : ModelGroupTest<VirtuosoTestSetup>
    {
        /// <summary>
        /// A page of a group's query holds each value of a resource in both models once, with or without
        /// inference. Only Virtuoso pages a query result.
        /// </summary>
        /// <remarks>
        /// Without inference the page reads the resources' triples itself, and read each value twice, as the
        /// group's own reads did. With inference it reads them with <c>DESCRIBE</c>, whose answer is a graph.
        /// </remarks>
        [Test]
        public void APageOfAGroupsQueryHoldsEachValueOnce()
        {
            UriRef uri = AddToBothModels();

            var group = Store.CreateModelGroup(Model1, Model2);

            foreach (bool inference in new[] { false, true })
            {
                var query = new SparqlQuery("SELECT ?s ?p ?o WHERE { ?s ?p ?o . ?s a @type . }").Bind("@type", to.TestClass);

                MappingTestClass resource = group.ExecuteQuery(query, inference).GetResources<MappingTestClass>(0, 10).Single();

                CollectionAssert.AreEquivalent(new[] { 1, 2 }, resource.intTest, inference ? "with inference" : "without");
            }
        }
    }
}
