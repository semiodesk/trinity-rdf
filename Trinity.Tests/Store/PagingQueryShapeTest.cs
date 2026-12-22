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
using Semiodesk.Trinity.Ontologies;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Semiodesk.Trinity.Tests.Store
{
    /// <summary>
    /// Pins the SPARQL a page of a caller's query is read with, <see cref="SparqlSerializer.SerializeOffsetLimit"/>
    /// (#102).
    /// </summary>
    /// <remarks>
    /// <para>
    /// The page read <c>?s ?p ?o</c> before the sub-select that picks the page's subjects. Every answer was right,
    /// and Virtuoso, the one store that pages a query result, answered it fast, so nothing caught it. An engine
    /// that evaluates in written order reads the whole dataset first: 219 ms against 2.7 ms on Fuseki at 400k
    /// triples. Only the query text shows the order, so this pins it, as <see cref="BulkResourceQueryShapeTest"/>
    /// does for the bulk read.
    /// </para>
    /// <para>
    /// The sub-select also dropped the caller's <c>ORDER BY</c>, so a page held arbitrary subjects. That one is a
    /// wrong answer, and each case here also runs its page in memory and checks the subjects.
    /// </para>
    /// <para>
    /// Each query is the one the store is handed for the caller's: Virtuoso's result pages the query object it was
    /// given, with the model that query names. Through a rewriting view that is the overlay's rewrite, which only a
    /// store sees, so this captures it.
    /// </para>
    /// </remarks>
    [TestFixture]
    public class PagingQueryShapeTest
    {
        private CapturingStore _store;

        private ISparqlQuery _captured;

        private static readonly Uri Model1Uri = new Uri("http://example.org/paging/model1");
        private static readonly Uri Model2Uri = new Uri("http://example.org/paging/model2");
        private static readonly Uri BaseUri = new Uri("http://example.org/paging/base");
        private static readonly Uri AddUri = new Uri("http://example.org/paging/add");
        private static readonly Uri RemUri = new Uri("http://example.org/paging/rem");

        private static readonly Uri Thing = new Uri("http://example.org/paging/Thing");

        private static readonly Property Value = new Property(new Uri("http://example.org/paging/value"));

        /// <summary>
        /// The caller's query: every thing with its triples, last subject first.
        /// </summary>
        private static readonly string CallerQuery =
            "SELECT ?s ?p ?o WHERE { ?s a " + SparqlSerializer.SerializeIriRef(Thing) + " . ?s ?p ?o . } ORDER BY DESC(?s)";

        public enum Variant
        {
            Model,
            Group,
            View
        }

        [SetUp]
        public void SetUp()
        {
            _store = new CapturingStore(StoreFactory.CreateStore("provider=dotnetrdf"));

            foreach (Uri graph in new[] { Model1Uri, Model2Uri, BaseUri, AddUri, RemUri })
            {
                _store.GetModel(graph).Clear();
            }

            // Things 0 to 4 in both members of the group, so the group holds each value twice, and in the view's
            // baseline. The view removes the value of thing 3 and adds thing 5.
            foreach (Uri graph in new[] { Model1Uri, Model2Uri, BaseUri })
            {
                for (int i = 0; i < 5; i++)
                {
                    AddThing(graph, i);
                }
            }

            AddThing(AddUri, 5);

            IResource removed = new Model(_store, RemUri.ToUriRef()).CreateResource(ThingUri(3));
            removed.AddProperty(Value, "3");
            removed.Commit();

            _captured = null;

            // Returning null hands the query on to the inner store; this only records the object.
            _store.Answer = query =>
            {
                _captured = _captured ?? query;

                return null;
            };
        }

        [TearDown]
        public void TearDown()
        {
            _store.Dispose();
        }

        private void AddThing(Uri graph, int i)
        {
            IResource thing = new Model(_store, graph.ToUriRef()).CreateResource(ThingUri(i));
            thing.AddProperty(rdf.type, Thing);
            thing.AddProperty(Value, i.ToString());
            thing.Commit();
        }

        private static UriRef ThingUri(int i)
        {
            return new UriRef("http://example.org/paging/thing-" + i);
        }

        /// <summary>
        /// Constructed against the capturing store directly. <c>store.GetModel(uri)</c> would not do: the inner
        /// store builds the model with <i>itself</i>, so the decorator never sees the query.
        /// </summary>
        private IModel Of(Variant variant)
        {
            switch (variant)
            {
                case Variant.Group:
                    return new ModelGroup(_store, new Model(_store, Model1Uri.ToUriRef()), new Model(_store, Model2Uri.ToUriRef()));
                case Variant.View:
                    return _store.CreateLayeredModel(BaseUri, AddUri, RemUri);
                default:
                    return new Model(_store, Model1Uri.ToUriRef());
            }
        }

        /// <summary>
        /// The second and third subject in descending order, through each kind of model.
        /// </summary>
        private static IEnumerable<TestCaseData> Pages()
        {
            yield return new TestCaseData(Variant.Model, new[] { 3, 2 }).SetArgDisplayNames("model");
            yield return new TestCaseData(Variant.Group, new[] { 3, 2 }).SetArgDisplayNames("group");
            yield return new TestCaseData(Variant.View, new[] { 4, 3 }).SetArgDisplayNames("layered view");
        }

        /// <summary>
        /// The page's sub-select comes first, carries the caller's ordering, and is followed by the read of its
        /// subjects' triples, in the text sent to the store, not only in the serializer's.
        /// </summary>
        [TestCaseSource(nameof(Pages))]
        public void ThePageSelectsItsSubjectsBeforeReadingTheirTriples(Variant variant, int[] expected)
        {
            IModel model = Of(variant);
            string text = Page(model);

            foreach (string sent in new[] { text, new SparqlQuery(text).ToString() })
            {
                Match where = Regex.Match(sent, @"\bWHERE\b");

                Assert.IsTrue(where.Success, sent);

                string body = sent.Substring(where.Index + where.Length);

                Assert.IsTrue(Regex.IsMatch(body, @"^\s*\{\s*\{\s*SELECT\s+DISTINCT\s+\?s\s+WHERE\b", RegexOptions.IgnoreCase),
                    "the page's subjects are selected before anything else is read:\n" + sent);

                Match slice = Regex.Match(body, @"ORDER\s+BY\s+DESC\s*\(\s*\?s\s*\)\s*OFFSET\s+1\s+LIMIT\s+2\b", RegexOptions.IgnoreCase);

                Assert.IsTrue(slice.Success, "the sub-select is sliced in the caller's order:\n" + sent);

                string read = body.Substring(slice.Index + slice.Length);
                string triples = variant == Variant.View
                    ? @"GRAPH\s+" + Regex.Escape(SparqlSerializer.SerializeIriRef(BaseUri)) + @"\s*\{\s*\?s\s+\?p\s+\?o\s*\}"
                    : @"\?s\s+\?p\s+\?o\b";

                Assert.IsTrue(Regex.IsMatch(read, triples), "the subjects' triples are read after the slice:\n" + sent);
                Assert.IsTrue(Regex.IsMatch(sent, variant == Variant.Group ? @"SELECT\s+DISTINCT\s+\?s\s+\?p\s+\?o" : @"SELECT\s+\?s\s+\?p\s+\?o"),
                    "a group's page reads each triple once, and only a group's needs to:\n" + sent);
            }

            Assert.IsTrue(new SparqlQuery(text).ProvidesStatements(), "a page is read as statements:\n" + text);
        }

        /// <summary>
        /// The page holds the subjects the caller's ordering puts there, each with the values the model reads.
        /// </summary>
        [TestCaseSource(nameof(Pages))]
        public void ThePageHoldsTheSubjectsInTheCallersOrder(Variant variant, int[] expected)
        {
            IModel model = Of(variant);

            List<Resource> page = _store.Inner.ExecuteQuery(new SparqlQuery(Page(model))).GetResources().ToList();

            CollectionAssert.AreEquivalent(expected.Select(ThingUri), page.Select(r => r.Uri));

            foreach (Resource thing in page)
            {
                string[] values = thing.ListValues(Value).Select(v => v.ToString()).ToArray();
                bool removed = variant == Variant.View && thing.Uri == ThingUri(3);

                CollectionAssert.AreEqual(removed ? new string[0] : new[] { thing.Uri.OriginalString.Split('-').Last() }, values,
                    removed ? "the view removes this value" : "each value once");
            }
        }

        /// <summary>
        /// The page of the query the store is handed for the caller's, as Virtuoso's result builds it.
        /// </summary>
        private string Page(IModel model)
        {
            // Creating a view runs queries of its own.
            _captured = null;

            model.ExecuteQuery(new SparqlQuery(CallerQuery));

            Assert.IsNotNull(_captured, "the caller's query reached the store");

            return SparqlSerializer.SerializeOffsetLimit(_captured.Model, _captured, 1, 2);
        }
    }
}
