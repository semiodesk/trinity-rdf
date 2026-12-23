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
using System.IO;
using System.Linq;
using NUnit.Framework;
using Semiodesk.Trinity.Store;
using VDS.RDF.Parsing;
using VDS.RDF.Query;

namespace Semiodesk.Trinity.Tests.Store
{
    /// <summary>
    /// A result row whose subject is itself a triple belongs to no resource (ADR-0055).
    /// </summary>
    /// <remarks>
    /// The answer is a result document, not a store's, so that the order of the rows is fixed: the row was
    /// added to the resource before it, and threw a <see cref="NullReferenceException"/> as the first. Fuseki 5
    /// and GraphDB answer with such rows; no store Trinity tests lets it write one.
    /// </remarks>
    [TestFixture]
    public class TripleAsSubjectTest
    {
        private const string Triple =
            "{\"type\":\"triple\",\"value\":{\"subject\":{\"type\":\"uri\",\"value\":\"urn:a\"}," +
            "\"predicate\":{\"type\":\"uri\",\"value\":\"urn:calls\"},\"object\":{\"type\":\"uri\",\"value\":\"urn:b\"}}}";

        private static string Row(string subject, string value)
        {
            return $"{{\"s\":{subject},\"p\":{{\"type\":\"uri\",\"value\":\"urn:p\"}},\"o\":{{\"type\":\"literal\",\"value\":\"{value}\"}}}}";
        }

        private static string Iri(string iri)
        {
            return $"{{\"type\":\"uri\",\"value\":\"{iri}\"}}";
        }

        private static Resource[] Read(params string[] rows)
        {
            var set = new SparqlResultSet();

            new SparqlJsonParser().Load(set, new StringReader(
                "{\"head\":{\"vars\":[\"s\",\"p\",\"o\"]},\"results\":{\"bindings\":[" + string.Join(",", rows) + "]}}"));

            using (var store = (StoreBase)StoreFactory.CreateStore("provider=dotnetrdf"))
            {
                var query = new SparqlQuery("SELECT ?s ?p ?o WHERE { ?s ?p ?o . }");

                return new dotNetRDFQueryResult(store, query, set).GetResources().ToArray();
            }
        }

        [Test]
        public void ItsValueIsNotGivenToTheResourceBeforeIt()
        {
            Resource[] resources = Read(Row(Iri("urn:a"), "a"), Row(Triple, "about the triple"), Row(Iri("urn:b"), "b"));

            CollectionAssert.AreEqual(new[] { "urn:a", "urn:b" }, resources.Select(r => r.Uri.OriginalString));
            CollectionAssert.AreEqual(new[] { "a" }, resources[0].ListValues(new Property(new Uri("urn:p"))));
            CollectionAssert.AreEqual(new[] { "b" }, resources[1].ListValues(new Property(new Uri("urn:p"))));
        }

        [Test]
        public void ItCanBeTheFirstRow()
        {
            Resource[] resources = Read(Row(Triple, "about the triple"), Row(Iri("urn:a"), "a"));

            Assert.AreEqual("urn:a", resources.Single().Uri.OriginalString);
        }
    }
}
