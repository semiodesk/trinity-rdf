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
using System.Linq;
using NUnit.Framework;
using Semiodesk.Trinity.Tests.Query;

namespace Semiodesk.Trinity.Tests.Store
{
    /// <summary>
    /// Queries and updates written with the punctuation of RDF 1.2, on a store that supports it (ADR-0055).
    /// </summary>
    /// <remarks>
    /// The questions are asked in another form than the one that wrote the data, so that an answer shows what is
    /// stored and not only that the store reads what it was sent.
    /// </remarks>
    public abstract class TripleTermSyntaxTest<T> : StoreTest<T> where T : IStoreTestSetup
    {
        private const string Prefixes =
            "PREFIX ex: <http://example.org/> PREFIX rdf: <http://www.w3.org/1999/02/22-rdf-syntax-ns#> ";

        private static SparqlQuery Query(string text) => new SparqlQuery(Prefixes + text);

        private void Insert(string triples)
        {
            Model1.ExecuteUpdate(new SparqlUpdate(Prefixes + "INSERT DATA { GRAPH @graph { " + triples + " } }").Bind("@graph", Model1.Uri));
        }

        private int CountTriples()
        {
            return Model1.GetBindings(new SparqlQuery("SELECT ?s ?p WHERE { ?s ?p ?o }")).Count();
        }

        /// <summary>
        /// The ways of stating a fact about a triple store the same triples, except that a triple in
        /// <c>&lt;&lt; &gt;&gt;</c> is not stated itself.
        /// </summary>
        [TestCase("ex:a ex:calls ex:b {| ex:evidence 'x' |} .", true)]
        [TestCase("ex:a ex:calls ex:b ~ ex:r {| ex:evidence 'x' |} .", true)]
        [TestCase("ex:a ex:calls ex:b . ex:r rdf:reifies <<( ex:a ex:calls ex:b )>> ; ex:evidence 'x' .", true)]
        [TestCase("<< ex:a ex:calls ex:b >> ex:evidence 'x' .", false)]
        [TestCase("<< ex:a ex:calls ex:b ~ ex:r >> ex:evidence 'x' .", false)]
        public void AFactAboutATripleIsStored(string triples, bool stated)
        {
            Insert(triples);

            Assert.AreEqual(stated ? 3 : 2, CountTriples());
            Assert.AreEqual(stated, Model1.ExecuteQuery(Query("ASK { ex:a ex:calls ex:b }")).GetAnwser());

            var binding = Model1.GetBindings(Query(
                "SELECT (SUBJECT(?t) AS ?s) (PREDICATE(?t) AS ?p) (OBJECT(?t) AS ?o) ?e WHERE { ?r rdf:reifies ?t ; ex:evidence ?e . }")).Single();

            Assert.AreEqual(new UriRef("http://example.org/a"), binding["s"]);
            Assert.AreEqual(new UriRef("http://example.org/calls"), binding["p"]);
            Assert.AreEqual(new UriRef("http://example.org/b"), binding["o"]);
            Assert.AreEqual("x", binding["e"]);
        }

        [TestCase("ex:a ex:calls ?o {| ex:evidence ?e |} .")]
        [TestCase("ex:a ex:calls ?o ~ ?r . ?r ex:evidence ?e .")]
        [TestCase("<< ex:a ex:calls ?o >> ex:evidence ?e .")]
        [TestCase("?r rdf:reifies <<( ex:a ex:calls ?o )>> ; ex:evidence ?e .")]
        public void AFactAboutATripleIsFound(string pattern)
        {
            Insert("ex:a ex:calls ex:b , ex:c . ex:r rdf:reifies <<( ex:a ex:calls ex:b )>> ; ex:evidence 'x' .");

            var select = Query("SELECT ?o ?e WHERE { " + pattern + " }");
            var binding = Model1.GetBindings(select).Single();

            Assert.AreEqual(new UriRef("http://example.org/b"), binding["o"]);
            Assert.AreEqual("x", binding["e"]);
            Assert.AreEqual(1, Model1.ExecuteQuery(select).Count());

            Assert.IsTrue(Model1.ExecuteQuery(Query("ASK { " + pattern + " FILTER(?e = 'x') }")).GetAnwser());
            Assert.IsFalse(Model1.ExecuteQuery(Query("ASK { " + pattern + " FILTER(?e = 'y') }")).GetAnwser());

            var constructed = Model1.ExecuteQuery(Query("CONSTRUCT { ?o ex:because ?e } WHERE { " + pattern + " }")).GetStatements().Single();

            Assert.AreEqual(new UriRef("http://example.org/b"), constructed.Subject);
            Assert.AreEqual("x", constructed.Object);
        }

        /// <summary>
        /// The triples asked for are resources when they are stated and annotated. When they are only named, the
        /// store states nothing about them, and neither may a resource.
        /// </summary>
        [Test]
        public void OnlyAStatedTripleBecomesAResource()
        {
            Insert("ex:a ex:calls ex:b {| ex:evidence 'x' |} . ex:r rdf:reifies <<( ex:n ex:calls ex:m )>> .");

            var resource = Model1.GetResources(Query("SELECT ?s ?p ?o WHERE { ?s ?p ?o {| ex:evidence 'x' |} . }")).Single();

            Assert.AreEqual(new UriRef("http://example.org/a"), resource.Uri);

            Assert.Throws<ArgumentException>(() =>
                Model1.GetResources(Query("SELECT ?s ?p ?o WHERE { ex:r rdf:reifies <<( ?s ?p ?o )>> . }")).ToList());
        }

        /// <summary>
        /// A stated triple becomes part of a resource whatever its annotation asks for. The annotation does not:
        /// its facts are the reifier's, and the resource in front of it does not have them.
        /// </summary>
        [Test]
        public void AFactAboutATripleIsNotOneAboutItsSubject()
        {
            Insert("ex:a ex:calls ex:b {| ex:confidence 0.9 |} , ex:c {| ex:confidence 0.1 |} .");

            foreach (string pattern in new[]
            {
                "?s ?p ?o {| ex:confidence ?c |} . FILTER(?c > 0.5)",
                "?s ?p ?o ~ ?r . ?r ex:confidence ?c . FILTER(?c > 0.5)",
            })
            {
                var resource = Model1.GetResources(Query("SELECT ?s ?p ?o WHERE { " + pattern + " }")).Single();
                var value = resource.ListValues().Single();

                Assert.AreEqual(new UriRef("http://example.org/a"), resource.Uri);
                Assert.AreEqual(new UriRef("http://example.org/calls"), value.Item1.Uri);
                Assert.AreEqual(new UriRef("http://example.org/b"), ((IResource)value.Item2).Uri);
            }

            foreach (string select in new[] { "SELECT ?s ?p ?o", "SELECT *" })
            {
                Assert.Throws<ArgumentException>(() =>
                    Model1.GetResources(Query(select + " WHERE { ?s ex:calls ex:b {| ?p ?o |} . }")).ToList());
            }
        }

        /// <summary>
        /// Values bound inside a triple term and an annotation reach the store as they are, and none ends its
        /// literal early.
        /// </summary>
        [Test]
        public void AHostileValueInsideIsStoredAsItIs()
        {
            var values = HostileLiterals.Values(Model2.Uri);

            for (int i = 0; i < values.Length; i++)
            {
                Model1.ExecuteUpdate(new SparqlUpdate(Prefixes
                        + "INSERT DATA { GRAPH @graph { @s ex:says @value ~ @r {| ex:evidence @value |} } }")
                    .Bind("@graph", Model1.Uri)
                    .Bind("@s", new Uri("http://example.org/s" + i))
                    .Bind("@r", new Uri("http://example.org/r" + i))
                    .Bind("@value", values[i]));
            }

            Assert.AreEqual(3 * values.Length, CountTriples());

            for (int i = 0; i < values.Length; i++)
            {
                var binding = Model1.GetBindings(Query("SELECT (OBJECT(?t) AS ?o) ?e WHERE { @r rdf:reifies ?t ; ex:evidence ?e . }")
                    .Bind("@r", new Uri("http://example.org/r" + i))).Single();

                Assert.AreEqual(values[i], binding["o"]);
                Assert.AreEqual(values[i], binding["e"]);

                Assert.IsTrue(Model1.ExecuteQuery(Query("ASK { @r rdf:reifies <<( ?s ex:says @value )>> }")
                    .Bind("@r", new Uri("http://example.org/r" + i))
                    .Bind("@value", values[i])).GetAnwser(), SparqlLiteralOracle.Display(values[i]));
            }

            HostileLiterals.AssertNothingEscaped(Store, Model1, Model2);
        }

        /// <summary>
        /// <c>ex:a\~</c> is the IRI that ends in a tilde. Without its backslash it is <c>ex:a</c> with a reifier.
        /// </summary>
        [Test]
        public void AnEscapedTildeIsPartOfTheName()
        {
            Insert(@"ex:a ex:calls ex:b\~ .");

            Assert.AreEqual(1, CountTriples());
            Assert.AreEqual(new UriRef("http://example.org/b~"), Model1.GetBindings(Query("SELECT ?o WHERE { ex:a ex:calls ?o . }")).Single()["o"]);
        }

        /// <summary>
        /// A commit replaces what changed on the resource and leaves the facts about its triples alone, those about
        /// the replaced one included: reifiers are not cascaded.
        /// </summary>
        [Test]
        public void ACommitLeavesTheReifiersAlone()
        {
            var calls = new Property(new UriRef("http://example.org/calls"));
            var name = new Property(new UriRef("http://example.org/name"));

            Insert("ex:a ex:name 'before' ; ex:calls ex:b , ex:c . ex:r rdf:reifies <<( ex:a ex:calls ex:b )>> ; ex:evidence 'x' .");

            var resource = Model1.GetResource(new UriRef("http://example.org/a"));

            resource.RemoveProperty(name, "before");
            resource.AddProperty(name, "after");
            resource.RemoveProperty(calls, new Resource(new UriRef("http://example.org/b")));
            resource.Commit();

            Assert.IsTrue(Model1.ExecuteQuery(Query("ASK { ex:a ex:name 'after' ; ex:calls ex:c }")).GetAnwser());
            Assert.IsFalse(Model1.ExecuteQuery(Query("ASK { ex:a ex:calls ex:b }")).GetAnwser());
            Assert.IsTrue(Model1.ExecuteQuery(Query("ASK { ex:r rdf:reifies <<( ex:a ex:calls ex:b )>> ; ex:evidence 'x' }")).GetAnwser());
            Assert.AreEqual(4, CountTriples());
        }

        /// <summary>
        /// A layered view that rewrites a caller's query cannot rewrite these patterns, and says so. dotNetRDF's
        /// parser accepts an annotation, so that one is refused by the rewriter and not by the parser.
        /// </summary>
        [TestCase("ex:a ex:calls ?o {| ex:evidence ?e |} .")]
        [TestCase("ex:a ex:calls ?o ~ ?r .")]
        [TestCase("<< ex:a ex:calls ?o >> ex:evidence ?e .")]
        [TestCase("?r rdf:reifies <<( ex:a ex:calls ?o )>> .")]
        public void ARewrittenLayeredViewRefusesThePattern(string pattern)
        {
            var view = Store.CreateLayeredModel(Model1, Model2, Store.GetModel(BaseUri.GetUriRef("removals")));

            Assert.Throws<NotSupportedException>(() => view.ExecuteQuery(Query("SELECT ?o WHERE { " + pattern + " }")));
        }
    }

    /// <summary>
    /// The same punctuation on a store without triple terms: refused, and nothing is written.
    /// </summary>
    /// <remarks>
    /// Two of them stored a triple as the subject of another, as the RDF-star draft of 2021 meant it, and one
    /// stored nothing and reported success.
    /// </remarks>
    public abstract class TripleTermSyntaxRefusalTest<T> : StoreTest<T> where T : IStoreTestSetup
    {
        private static readonly string[] Forms =
        {
            "<urn:a> <urn:calls> <urn:b> {| <urn:evidence> 'x' |} .",
            "<urn:a> <urn:calls> <urn:b> ~ <urn:r> .",
            "<< <urn:a> <urn:calls> <urn:b> >> <urn:evidence> 'x' .",
            "<urn:r> <http://www.w3.org/1999/02/22-rdf-syntax-ns#reifies> <<( <urn:a> <urn:calls> <urn:b> )>> .",
        };

        [TestCaseSource(nameof(Forms))]
        public void AnUpdateIsRefused(string triples)
        {
            var update = new SparqlUpdate("INSERT DATA { GRAPH @graph { " + triples + " } }").Bind("@graph", Model1.Uri);

            var thrown = Assert.Throws<NotSupportedException>(() => Model1.ExecuteUpdate(update));

            StringAssert.Contains("RDF 1.2", thrown.Message);
            Assert.IsTrue(Model1.IsEmpty);
        }

        [TestCaseSource(nameof(Forms))]
        public void AQueryIsRefused(string pattern)
        {
            var thrown = Assert.Throws<NotSupportedException>(() => Model1.ExecuteQuery(new SparqlQuery("ASK { " + pattern + " }")));

            StringAssert.Contains("RDF 1.2", thrown.Message);
        }
    }
}
