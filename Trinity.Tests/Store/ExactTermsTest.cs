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
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Semiodesk.Trinity.Tests.Query;
using VDS.RDF;
using VDS.RDF.JsonLd;
using VDS.RDF.Parsing;

namespace Semiodesk.Trinity.Tests.Store
{
    /// <summary>
    /// Reads query results as the exact RDF terms the store holds, on every store (ADR-0056).
    /// </summary>
    [TestFixture]
    public abstract class ExactTermsTest<T> : StoreTest<T> where T : IStoreTestSetup
    {
        #region Members

        private const string Xsd = "http://www.w3.org/2001/XMLSchema#";

        private const string P = "http://example.org/exact/p";

        private UriRef _subject;

        #endregion

        #region Methods

        [SetUp]
        public override void SetUp()
        {
            base.SetUp();

            _subject = BaseUri.GetUriRef("exact#1");
        }

        /// <summary>
        /// Literals whose .NET value does not say how they are written, and the text a store that keeps the
        /// value rather than the text gives back, if that is another.
        /// </summary>
        protected static IEnumerable<TestCaseData> Literals()
        {
            foreach (string literal in new[]
            {
                "042^^integer", "42^^int", "42^^short", "1.50^^decimal", "true^^boolean", "1^^boolean",
                "2026-09-23^^date", "2026-09-23+02:00^^date", "2026-09-23T10:15:00^^dateTime",
                "2026-09-23T10:15:00Z^^dateTime", "2026-09-23T10:15:00+02:00^^dateTime", "10:15:00^^time",
                "10:15:00Z^^time", "P14D^^duration", "P1M^^duration", "2026^^gYear", "a^^token", "a^^urn:dt:custom",
                "1.5E0^^double", "INF^^double", "0.30000000000000004^^double", "http://example.org/a^^anyURI"
            })
            {
                string[] parts = literal.Split("^^");
                string datatype = parts[1].Contains(':') ? parts[1] : Xsd + parts[1];

                yield return new TestCaseData(new TypedLiteral(parts[0], new Uri(datatype))).SetArgDisplayNames(literal);
            }
        }

        /// <summary>
        /// A term keeps its text and datatype, as a binding and in a constructed graph alike.
        /// </summary>
        [TestCaseSource(nameof(Literals))]
        public virtual void ALiteralIsReadAsItIsStored(TypedLiteral literal)
        {
            Insert(Model1, _subject, literal);

            TypedLiteral expected = GetStoredForm(literal);

            Assert.AreEqual(expected, SelectTerms(Model1).Single(), "binding");
            Assert.AreEqual(expected, Construct().GetStatements().Single().Object, "constructed");
        }

        /// <summary>
        /// The term a store holds after it was given <paramref name="literal"/>. Overridden for a store that
        /// keeps some values in a form of its own.
        /// </summary>
        protected virtual TypedLiteral GetStoredForm(TypedLiteral literal)
        {
            return literal;
        }

        /// <summary>
        /// The use case: a value is copied into a history graph and deleted from its own, both as it is stored.
        /// </summary>
        [TestCaseSource(nameof(Literals))]
        public virtual void AnExactTermCanBeCopiedAndDeleted(TypedLiteral literal)
        {
            Insert(Model1, _subject, literal);

            object term = SelectTerms(Model1).Single();

            Insert(Model2, _subject, term);

            Assert.AreEqual(term, SelectTerms(Model2).Single(), "copied");

            Model1.ExecuteUpdate(new SparqlUpdate("DELETE DATA { GRAPH @g { @s @p @o } }")
                .Bind("@g", Model1).Bind("@s", _subject).Bind("@p", new Uri(P)).Bind("@o", term));

            CollectionAssert.IsEmpty(SelectTerms(Model1), "deleted");
        }

        /// <summary>
        /// Each kind of term has a type of its own, and a variable without a value is absent.
        /// </summary>
        [Test]
        public virtual void EachKindOfTermHasItsType()
        {
            var iri = new UriRef("http://example.org/a#fragment");

            Insert(Model1, _subject, iri);
            Insert(Model1, _subject, "plain");
            Insert(Model1, _subject, new LangString("Hallo", "de-at"));
            Model1.ExecuteUpdate(new SparqlUpdate("INSERT DATA { GRAPH @g { @s @p [ @p 'nested' ] } }")
                .Bind("@g", Model1).Bind("@s", _subject).Bind("@p", new Uri(P)));

            List<object> terms = SelectTerms(Model1).ToList();

            CollectionAssert.IsSubsetOf(new object[] { iri, "plain", new LangString("Hallo", "de-at") }, terms);

            var blank = terms.OfType<UriRef>().Single(t => t.IsBlankId);
            List<Statement> statements = Construct().GetStatements().ToList();

            Assert.AreEqual(5, statements.Count);
            Assert.AreEqual(1, statements.Count(s => s.Subject.IsBlankId && s.Object.Equals("nested")));
            Assert.AreEqual(1, statements.Count(s => s.Object is UriRef o && o.IsBlankId), "the link to " + blank);
            Assert.AreEqual(statements.Single(s => s.Subject.IsBlankId).Subject, statements.Single(s => s.Object is UriRef o && o.IsBlankId).Object);

            BindingSet row = Model1.ExecuteQuery(new SparqlQuery("SELECT ?s ?none WHERE { ?s ?p 'plain' OPTIONAL { ?s <urn:none> ?none } }"))
                .GetBindings(exactTerms: true).Single();

            CollectionAssert.AreEqual(new[] { "s" }, row.Keys);
        }

        /// <summary>
        /// Every query form that returns triples returns the same statements.
        /// </summary>
        [Test]
        public virtual void EveryQueryFormReturnsTheSameStatements()
        {
            var day = new TypedLiteral("2026-09-23", new Uri(Xsd + "date"));

            Insert(Model1, _subject, day);

            var expected = new[] { new Statement(_subject, new UriRef(P), day) };

            foreach (string query in new[]
            {
                "CONSTRUCT { ?s ?p ?o } WHERE { ?s ?p ?o }",
                "DESCRIBE " + SparqlSerializer.SerializeUri(_subject),
                "SELECT ?s ?p ?o WHERE { ?s ?p ?o . }",
                // The columns are found by position, not by name.
                "SELECT ?a ?b ?c WHERE { ?a ?b ?c . }"
            })
            {
                CollectionAssert.AreEqual(expected, Model1.ExecuteQuery(new SparqlQuery(query)).GetStatements(), query);
            }

            CollectionAssert.IsEmpty(Model2.ExecuteQuery(new SparqlQuery("CONSTRUCT { ?s ?p ?o } WHERE { ?s ?p ?o }")).GetStatements());
            CollectionAssert.IsEmpty(Model2.ExecuteQuery(new SparqlQuery("SELECT ?s ?p ?o WHERE { ?s ?p ?o . }")).GetStatements());
        }

        /// <summary>
        /// Any text comes back as it was stored, whatever format the store sends it in.
        /// </summary>
        /// <remarks>
        /// The last three are for Virtuoso, whose JSON and N-Triples are read here: text that looks like their
        /// syntax, a date that a JSON reader converts, and a character that needs the long escape.
        /// </remarks>
        [Test]
        public virtual void AnyTextIsReadAsItIsStored()
        {
            var datatype = new Uri("http://example.org/datatype");

            string[] values = HostileLiterals.Values(Model2.Uri)
                .Concat(new[] { "\"value\" : 1.5 } ] \"^^<a> .", "2026-09-23T10:15:00", char.ConvertFromUtf32(0x1F600) })
                .ToArray();

            var subjects = new Dictionary<UriRef, string>();

            for (int i = 0; i < values.Length; i++)
            {
                var subject = BaseUri.GetUriRef("text-" + i);

                subjects[subject] = values[i];

                Insert(Model1, subject, values[i]);
                Insert(Model1, subject, new TypedLiteral(values[i], datatype));
            }

            var expected = subjects.SelectMany(s => new[]
            {
                new Statement(s.Key, new UriRef(P), s.Value),
                new Statement(s.Key, new UriRef(P), new TypedLiteral(s.Value, datatype))
            }).ToList();

            CollectionAssert.AreEquivalent(expected, Construct().GetStatements(), "constructed");
            CollectionAssert.AreEquivalent(expected, Model1.ExecuteQuery(new SparqlQuery("SELECT ?s ?p ?o WHERE { ?s ?p ?o . }")).GetStatements(), "selected");
        }

        /// <summary>
        /// A constructed graph is written with its literals as they are stored.
        /// </summary>
        [TestCase(RdfSerializationFormat.Turtle)]
        [TestCase(RdfSerializationFormat.NTriples)]
        [TestCase(RdfSerializationFormat.N3)]
        [TestCase(RdfSerializationFormat.JsonLd)]
        [TestCase(RdfSerializationFormat.RdfXml)]
        public virtual void AConstructedGraphIsWrittenAsItIsStored(RdfSerializationFormat format)
        {
            object[] terms = InsertWrittenTerms();

            using (var stream = new MemoryStream())
            {
                Construct().Write(stream, format, leaveOpen: true);

                stream.Position = 0;

                AssertWrittenTerms(Parse(stream, format), terms);
            }
        }

        /// <summary>
        /// A constructed graph written as JSON-LD against a published context reads back with its literals as they
        /// are stored (ADR-0058).
        /// </summary>
        /// <remarks>
        /// The context sets a default language, so the German literal is written as a bare string that a reader must
        /// give the tag back, and the untagged one as a value object. It coerces nothing: the property holds every
        /// kind of value, so a coerced term would leave most of them under the full IRI, where dotNetRDF's reader
        /// applies the coercion anyway (ADR-0058). <c>JsonLdCompactionTest</c> covers coercion without a store. The
        /// document is read back with the published context supplied, as an application reads it (ADR-0060).
        /// </remarks>
        [Test]
        public virtual void AConstructedGraphIsWrittenAsCompactedJsonLd()
        {
            object[] terms = InsertWrittenTerms();

            var published = new Uri("https://example.org/contexts/exact.jsonld");

            var options = new JsonLdWriteOptions
            {
                Context = "{ \"@context\": { \"p\": { \"@id\": \"" + P + "\" }, \"@language\": \"de\" } }",
                ContextUrl = published
            };

            using (var stream = new MemoryStream())
            {
                Construct().Write(stream, RdfSerializationFormat.JsonLd, options, leaveOpen: true);

                stream.Position = 0;

                var reading = new JsonLdReadOptions();
                reading.Contexts[published] = options.Context;

                // Read back in memory, which keeps every term as parsed, so this checks the document and not what a
                // store does to a term on reading.
                using (IStore memory = StoreFactory.CreateStore("provider=dotnetrdf"))
                {
                    IModel copy = memory.CreateModel(new Uri("http://example.org/copy"));

                    copy.Read(stream, RdfSerializationFormat.JsonLd, false, reading);

                    using (VDS.RDF.Graph graph = StoreBase.ToGraph(copy.ExecuteQuery(new SparqlQuery("CONSTRUCT { ?s ?p ?o } WHERE { ?s ?p ?o }")).GetStatements()))
                    {
                        AssertWrittenTerms(graph, terms);
                    }
                }
            }
        }

        /// <summary>
        /// The text formats write each IRI of a constructed graph as the store returned it (ADR-0057).
        /// </summary>
        /// <remarks>
        /// Each IRI differs from its normalized form, which RDF takes for another resource. Where the store
        /// normalizes it, as the in-memory store does when it parses the update, the document holds that form;
        /// the writer changes neither. RDF/XML and RDF/JSON write the normalized form.
        /// </remarks>
        [TestCase(RdfSerializationFormat.Turtle)]
        [TestCase(RdfSerializationFormat.NTriples)]
        [TestCase(RdfSerializationFormat.N3)]
        [TestCase(RdfSerializationFormat.Trig)]
        [TestCase(RdfSerializationFormat.NQuads)]
        public virtual void TheTextFormatsWriteAnIriAsTheStoreReturnsIt(RdfSerializationFormat format)
        {
            foreach (string iri in new[] { "http://example.org:80/exact/port", "http://EXAMPLE.org/exact/host" })
            {
                Insert(Model1, _subject, new UriRef(iri));
            }

            List<string> returned = Construct().GetStatements()
                .Select(s => s.Object).OfType<UriRef>().Select(o => o.OriginalString).ToList();

            Assert.AreEqual(2, returned.Count);

            using (var stream = new MemoryStream())
            {
                Construct().Write(stream, format, leaveOpen: true);

                string document = Encoding.UTF8.GetString(stream.ToArray());

                foreach (string iri in returned)
                {
                    StringAssert.Contains($"<{iri}>", document);
                }
            }
        }

        /// <summary>
        /// The stream is closed unless it is to be left open.
        /// </summary>
        [Test]
        public virtual void WritingClosesTheStreamUnlessAskedNotTo()
        {
            Insert(Model1, _subject, "plain");

            var stream = new MemoryStream();

            Construct().Write(stream, RdfSerializationFormat.NTriples);

            Assert.IsFalse(stream.CanWrite);
            StringAssert.Contains("plain", Encoding.UTF8.GetString(stream.ToArray()));
        }

        /// <summary>
        /// A result can be read as statements and as resources, in either order.
        /// </summary>
        /// <remarks>
        /// In memory, on Fuseki, GraphDB and Oxigraph a result was behind a cursor nobody reset, so on the second
        /// read no resource had a type and all came back as plain <see cref="Resource"/>s.
        /// </remarks>
        [Test]
        public virtual void AResultCanBeReadMoreThanOnce()
        {
            var thing = Model1.CreateResource<StoredTermThing>(_subject);
            thing.Note = "a";
            thing.Commit();

            ISparqlQueryResult result = Construct();

            Assert.AreEqual(2, result.GetStatements().Count());
            Assert.AreEqual("a", result.GetResources<StoredTermThing>().Single().Note);
            Assert.AreEqual("a", result.GetResources<StoredTermThing>().Single().Note);
            Assert.AreEqual(2, result.GetStatements().Count());
        }

        /// <summary>
        /// Asking a query for something it does not return is an error, not an empty answer.
        /// </summary>
        [Test]
        public virtual void AQueryThatReturnsSomethingElseIsRefused()
        {
            Assert.Throws<ArgumentException>(() => Construct().GetBindings(exactTerms: true).ToList());
            Assert.Throws<ArgumentException>(() => Model1.ExecuteQuery(new SparqlQuery("SELECT ?o WHERE { ?s ?p ?o }")).GetStatements().ToList());
            Assert.Throws<ArgumentException>(() => Model1.ExecuteQuery(new SparqlQuery("ASK { ?s ?p ?o }")).Write(new MemoryStream(), RdfSerializationFormat.Turtle));
        }

        /// <summary>
        /// Projecting a <see cref="TypedLiteral"/> property in LINQ gives what reading the property gives: also a
        /// literal with a .NET type, and one without a datatype, but no link and no tagged text.
        /// </summary>
        [Test]
        public virtual void ATypedLiteralPropertyCanBeProjectedInLinq()
        {
            var literals = new[]
            {
                new TypedLiteral("42", new Uri(Xsd + "integer")),
                new TypedLiteral("2026-09-23", new Uri(Xsd + "date")),
                new TypedLiteral("a", new Uri("urn:dt:custom")),
                new TypedLiteral("plain", new Uri(Xsd + "string"))
            };

            for (int i = 0; i < literals.Length; i++)
            {
                var thing = Model1.CreateResource<StoredTermThing>(BaseUri.GetUriRef("exact-linq-" + i));
                thing.Note = "note " + i;
                thing.Literal = literals[i];
                thing.Commit();
            }

            var other = Model1.CreateResource<StoredTermThing>(BaseUri.GetUriRef("exact-linq-other"));
            other.Note = "other";
            other.AddProperty(new Property(new Uri("semio:test:term:literal")), "Hallo", "de");
            other.Commit();

            CollectionAssert.AreEquivalent(literals, Model1.AsQueryable<StoredTermThing>().Select(t => t.Literal).ToList());

            TypedLiteral own = literals[2];

            CollectionAssert.AreEqual(new[] { own },
                Model1.AsQueryable<StoredTermThing>().Where(t => t.Literal == own).Select(t => t.Literal).ToList(), "filtered");

            var rows = Model1.AsQueryable<StoredTermThing>().Select(t => new { t.Note, t.Literal }).ToList();

            CollectionAssert.AreEquivalent(
                literals.Select((l, i) => new { Note = "note " + i, Literal = l }), rows, "A resource without the property has no row.");
        }

        #region Helpers

        /// <summary>
        /// Stores one term of each kind on the subject, and a blank node used three times.
        /// </summary>
        private object[] InsertWrittenTerms()
        {
            var terms = new object[]
            {
                new TypedLiteral("2026-09-23", new Uri(Xsd + "date")),
                new TypedLiteral("2026-09-23T10:15:00Z", new Uri(Xsd + "dateTime")),
                new TypedLiteral("42", new Uri(Xsd + "integer")),
                new TypedLiteral("a \"quoted\"\nline", new Uri("urn:dt:custom")),
                new TypedLiteral("true", new Uri(Xsd + "boolean")),
                new LangString("Hallo", "de"),
                new UriRef("http://example.org/a#fragment"),
                "plain"
            };

            foreach (object term in terms)
            {
                Insert(Model1, _subject, term);
            }

            Model1.ExecuteUpdate(new SparqlUpdate("INSERT DATA { GRAPH @g { @s @p _:b . _:b @p 'nested' , _:b } }")
                .Bind("@g", Model1).Bind("@s", _subject).Bind("@p", new Uri(P)));

            return terms;
        }

        /// <summary>
        /// The graph read from a document holds each term of <see cref="InsertWrittenTerms"/> as it is stored.
        /// </summary>
        private void AssertWrittenTerms(IGraph graph, object[] terms)
        {
            Assert.AreEqual(terms.Length + 3, graph.Triples.Count);

            foreach (object term in terms)
            {
                INode node =
                    term is UriRef uri ? graph.CreateUriNode(new Uri(uri.OriginalString)) :
                    term is LangString text ? graph.CreateLiteralNode(text.Value, text.Language) :
                    term is TypedLiteral literal ? graph.CreateLiteralNode(literal.Value, new Uri(literal.Datatype.OriginalString)) :
                    (INode)graph.CreateLiteralNode((string)term);

                Assert.IsTrue(graph.ContainsTriple(new Triple(graph.CreateUriNode(new Uri(_subject.OriginalString)), graph.CreateUriNode(new Uri(P)), node)), "missing: " + term);
            }

            Assert.AreEqual(1, graph.Nodes.Count(n => n.NodeType == NodeType.Blank), "one blank node, used three times");
        }

        private void Insert(IModel model, Uri subject, object term)
        {
            model.ExecuteUpdate(new SparqlUpdate("INSERT DATA { GRAPH @g { @s @p @o } }")
                .Bind("@g", model).Bind("@s", subject).Bind("@p", new Uri(P)).Bind("@o", term));
        }

        private IEnumerable<object> SelectTerms(IModel model)
        {
            return model.ExecuteQuery(new SparqlQuery("SELECT ?o WHERE { @s @p ?o }").Bind("@s", _subject).Bind("@p", new Uri(P)))
                .GetBindings(exactTerms: true).Select(b => b["o"]);
        }

        private ISparqlQueryResult Construct()
        {
            return Model1.ExecuteQuery(new SparqlQuery("CONSTRUCT { ?s ?p ?o } WHERE { ?s ?p ?o }"));
        }

        private static IGraph Parse(Stream stream, RdfSerializationFormat format)
        {
            var graph = new VDS.RDF.Graph();

            using (var reader = new StreamReader(stream))
            {
                switch (format)
                {
                    case RdfSerializationFormat.JsonLd:
                        var store = new TripleStore();
                        new JsonLdParser().Load(store, reader);
                        return store.Graphs.Single(g => g.Triples.Count > 0);

                    case RdfSerializationFormat.NTriples:
                        new NTriplesParser().Load(graph, reader);
                        return graph;

                    case RdfSerializationFormat.N3:
                        new Notation3Parser().Load(graph, reader);
                        return graph;

                    case RdfSerializationFormat.RdfXml:
                        new RdfXmlParser().Load(graph, reader);
                        return graph;

                    default:
                        new TurtleParser().Load(graph, reader);
                        return graph;
                }
            }
        }

        #endregion

        #endregion
    }
}
