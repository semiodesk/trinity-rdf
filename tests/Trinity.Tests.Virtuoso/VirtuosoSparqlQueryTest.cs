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

using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Semiodesk.Trinity.Ontologies;
using Semiodesk.Trinity.Tests.Store;

namespace Semiodesk.Trinity.Tests.Virtuoso
{
    [TestFixture]
    public class VirtuosoSparqlQueryTest : SparqlQueryTest<VirtuosoTestSetup>
    {
        /// <summary>
        /// A page of an inferenced query holds the resources inference finds, in the query's order, and none from
        /// another model (#73).
        /// </summary>
        /// <remarks>
        /// Only Virtuoso pages a query result; the other stores throw <c>NotImplementedException</c>. The rule set
        /// makes every <c>nco:PersonContact</c> an <c>nco:Contact</c>, so without inference nothing matches. The
        /// query declares the prefix it uses, as a caller may.
        /// </remarks>
        [Test]
        public void AnInferencedQueryResultIsPagedInOrder()
        {
            var contacts = new List<UriRef>();

            for (int i = 0; i < 5; i++)
            {
                IResource contact = Model1.CreateResource(BaseUri.GetUriRef("contact-" + i));
                contact.AddProperty(rdf.type, nco.PersonContact);
                contact.Commit();

                contacts.Add(contact.Uri);
            }

            // Sorts first, so including it would move the page.
            IResource outside = Model2.CreateResource(BaseUri.GetUriRef("contact-outside"));
            outside.AddProperty(rdf.type, nco.PersonContact);
            outside.Commit();

            var query = new SparqlQuery("PREFIX nco: <http://www.semanticdesktop.org/ontologies/2007/03/22/nco#> "
                + "SELECT ?s ?p ?o WHERE { ?s ?p ?o . ?s a nco:Contact . } ORDER BY DESC(?s)");

            Assert.IsEmpty(Model1.ExecuteQuery(query).GetResources<Resource>(0, 10).ToList(), "without inference");

            List<UriRef> page = Model1.ExecuteQuery(query, true).GetResources<Resource>(1, 3).Select(r => r.Uri).ToList();

            CollectionAssert.AreEqual(new[] { contacts[3], contacts[2], contacts[1] }, page);
        }

        /// <summary>
        /// A page of a query without inference holds the subjects the query's order puts there (#102).
        /// </summary>
        /// <remarks>
        /// The page's sub-select dropped the caller's <c>ORDER BY</c>, so it held arbitrary subjects. Their order
        /// within the page is not guaranteed: SPARQL does not require the join that reads their triples to keep it.
        /// </remarks>
        [Test]
        public void APageWithoutInferenceHoldsTheSubjectsInTheQuerysOrder()
        {
            var contacts = new List<UriRef>();

            for (int i = 0; i < 5; i++)
            {
                IResource contact = Model1.CreateResource(BaseUri.GetUriRef("ordered-contact-" + i));
                contact.AddProperty(rdf.type, nco.PersonContact);
                contact.Commit();

                contacts.Add(contact.Uri);
            }

            var query = new SparqlQuery("SELECT ?s ?p ?o WHERE { ?s ?p ?o . ?s a @type . } ORDER BY DESC(?s)")
                .Bind("@type", nco.PersonContact);

            List<UriRef> page = Model1.ExecuteQuery(query).GetResources<Resource>(1, 3).Select(r => r.Uri).ToList();

            CollectionAssert.AreEquivalent(new[] { contacts[3], contacts[2], contacts[1] }, page);
        }

        /// <summary>
        /// A page is a query rebuilt from the caller's, with or without inference, and it lost the caller's
        /// prologue. The redeclared <c>dc</c> paged the Dublin Core element without an error, and the other three
        /// declarations made the page fail.
        /// </summary>
        [TestCaseSource(nameof(PrologueQueries))]
        public void APageKeepsTheQuerysPrologue(string text)
        {
            UriRef[] titled = AddTitles();

            foreach (bool inference in new[] { false, true })
            {
                List<UriRef> page = Model1.ExecuteQuery(new SparqlQuery(text), inference)
                    .GetResources<Resource>(0, 10).Select(r => r.Uri).ToList();

                CollectionAssert.AreEquivalent(titled, page, inference ? "with inference" : "without");
            }
        }
    }
}
