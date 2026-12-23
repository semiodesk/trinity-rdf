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
using Semiodesk.Trinity.Store;
using Semiodesk.Trinity.Tests.Linq;
using System;
using System.Linq;
using System.Text.RegularExpressions;

namespace Semiodesk.Trinity.Tests.Store
{
    /// <summary>
    /// Pins which overlay of a page through a layered view looks its removals up with <c>FILTER NOT EXISTS</c>, and
    /// that only a store that asks for it gets one (<see cref="StoreBase.MaxPageForRemovalLookup"/>).
    /// </summary>
    /// <remarks>
    /// Both forms return the same rows, so only the text shows a change here. Oxigraph read the whole baseline for
    /// every page with a <c>MINUS</c>; Fuseki is almost three times slower without one.
    /// </remarks>
    [TestFixture]
    public class PageRemovalLookupTest
    {
        /// <summary>
        /// An in-memory store that asks for lookups in pages of up to three resources.
        /// </summary>
        private sealed class LookupStore : dotNetRDFStore
        {
            public LookupStore() : base(new string[0]) { }

            protected internal override int MaxPageForRemovalLookup => 3;
        }

        private static readonly Uri BaselineUri = new Uri("http://example.org/lookup/baseline");
        private static readonly Uri AdditionsUri = new Uri("http://example.org/lookup/additions");
        private static readonly Uri RemovalsUri = new Uri("http://example.org/lookup/removals");

        private string _sent;

        private ILayeredModel ViewOf(StoreBase store)
        {
            ILayeredModel view = store.CreateLayeredModel(BaselineUri, AdditionsUri, RemovalsUri);

            store.Log = query => _sent = query;

            return view;
        }

        [TestCase(1, true)]
        [TestCase(3, true)]
        [TestCase(4, false)]
        public void ALinqPageUsesTheLookupUpToTheStoresLimit(int limit, bool lookedUp)
        {
            using (var store = new LookupStore())
            {
                ViewOf(store).AsQueryable<Agent>().Take(limit).ToList();

                AssertForms(_sent, lookedUp);
            }
        }

        [TestCase(1, true)]
        [TestCase(3, true)]
        [TestCase(4, false)]
        [TestCase(-1, false)]
        public void APageOfACallersQueryUsesTheLookupUpToTheStoresLimit(int limit, bool lookedUp)
        {
            using (var store = new LookupStore())
            {
                AssertForms(PageOfACallersQuery(ViewOf(store), limit), lookedUp);
            }
        }

        /// <summary>
        /// Without a limit nothing bounds the resources, although <c>Distinct</c> also reads them from a sub-select.
        /// </summary>
        [Test]
        public void AReadWithoutALimitSubtracts()
        {
            using (var store = new LookupStore())
            {
                ILayeredModel view = ViewOf(store);

                view.AsQueryable<Agent>().ToList();
                AssertForms(_sent, false);

                view.AsQueryable<Agent>().Distinct().ToList();
                AssertForms(_sent, false);
            }
        }

        [Test]
        public void AStoreThatDoesNotAskSubtracts()
        {
            using (var store = new dotNetRDFStore(new string[0]))
            {
                ILayeredModel view = ViewOf(store);

                view.AsQueryable<Agent>().Take(1).ToList();
                AssertForms(_sent, false);
                AssertForms(PageOfACallersQuery(view, 1), false);
            }
        }

        /// <summary>
        /// The page of a query selecting every agent, as Virtuoso's result builds it. The rewritten query is the
        /// one the store was sent.
        /// </summary>
        private string PageOfACallersQuery(ILayeredModel view, int limit)
        {
            view.ExecuteQuery(new SparqlQuery("SELECT ?s WHERE { ?s a <http://xmlns.com/foaf/0.1/Agent> . }"));

            return SparqlSerializer.SerializeOffsetLimit(view, new SparqlQuery(_sent), 0, limit);
        }

        /// <summary>
        /// The overlay of <c>?s ?p ?o</c> guards its baseline branch with the expected form. The selection of the
        /// resources always subtracts: nothing in front of it bounds them.
        /// </summary>
        private static void AssertForms(string sent, bool lookedUp)
        {
            string graph = @"\s*\{\s*GRAPH\s+" + Regex.Escape(SparqlSerializer.SerializeIriRef(RemovalsUri)) + @"\s*\{\s*\?s\d*\s+";
            string triples = graph + @"\?p\s+\?o\b";
            string type = graph + @"(a|<http://www\.w3\.org/1999/02/22-rdf-syntax-ns#type>)\s";

            // The additions branch always looks the removals up: one more than the baseline branch's guard.
            Assert.AreEqual(lookedUp ? 0 : 1, Regex.Matches(sent, "MINUS" + triples).Count, "removals subtracted from the triples:\n" + sent);
            Assert.AreEqual(lookedUp ? 2 : 1, Regex.Matches(sent, @"NOT\s+EXISTS" + triples).Count, "removals looked up for the triples:\n" + sent);
            Assert.AreEqual(1, Regex.Matches(sent, "MINUS" + type).Count, "removals subtracted from the selection:\n" + sent);
        }
    }
}
