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

using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Semiodesk.Trinity.Tests.Query;
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using VDS.RDF;
using VDS.RDF.Parsing;
using VDS.RDF.Writing;

namespace Semiodesk.Trinity.Tests
{
    /// <summary>
    /// Writing a single resource as RDF (ADR-0057).
    /// </summary>
    [TestFixture]
    public class ResourceSerializationTest
    {
        #region Members

        private static readonly UriRef Subject = new UriRef("http://example.org/resource#1");

        private static readonly Property P = new Property(new UriRef("http://example.org/terms#p"));

        private static readonly Property Q = new Property(new UriRef("http://example.org/terms#q"));

        private static readonly RdfSerializationFormat[] Formats =
        {
            RdfSerializationFormat.Turtle,
            RdfSerializationFormat.NTriples,
            RdfSerializationFormat.N3,
            RdfSerializationFormat.NQuads,
            RdfSerializationFormat.Trig,
            RdfSerializationFormat.Json,
            RdfSerializationFormat.JsonLd,
            RdfSerializationFormat.RdfXml,
        };

        /// <summary>
        /// One value for every type <see cref="XsdTypeMapper"/> has a datatype for.
        /// </summary>
        private static readonly object[] TypedValues =
        {
            (short)-1,
            -2,
            long.MinValue,
            (ushort)1,
            2u,
            ulong.MaxValue,
            new DateTime(2026, 12, 16, 10, 30, 15, DateTimeKind.Utc),
            new TimeSpan(1, 2, 3, 4),
            new byte[] { 0, 1, 254, 255 },
            true,
            12.50m,
            1.5e300,
            1.5f,
            new AnyUri("http://example.org/a%20b#c"),
            new DateOnly(2026, 12, 16),
            new TimeOnly(10, 30, 15),
            (byte)200,
            (sbyte)-5,
        };

        #endregion

        #region Methods

        private static string Write(IResource resource, RdfSerializationFormat format, INamespaceMap namespaces = null, Uri baseUri = null)
        {
            using (var stream = new MemoryStream())
            {
                resource.Write(stream, format, namespaces, baseUri, leaveOpen: true);

                return Encoding.UTF8.GetString(stream.ToArray());
            }
        }

        private static IGraph ToGraph(IResource resource)
        {
            var graph = new Graph();
            graph.Assert(resource.GetTriples());

            return graph;
        }

        private static IGraph Parse(string document, RdfSerializationFormat format)
        {
            var graph = new Graph();

            StoreBase.TryParse(new StringReader(document), graph, format);

            return graph;
        }

        private static void AssertSameGraph(IGraph expected, IGraph actual, string document)
        {
            Assert.IsTrue(expected.Equals(actual),
                $"Expected:\n{string.Join("\n", expected.Triples)}\n\nActual:\n{string.Join("\n", actual.Triples)}\n\nDocument:\n{document}");
        }

        /// <summary>
        /// The document states what <c>Commit()</c> stores: both turn a value into the same RDF term.
        /// </summary>
        /// <remarks>
        /// There are two places that decide a value's term, one writing SPARQL text and one building
        /// nodes, and this is what keeps them in step. The types come from the mapper's own table, so one
        /// added there fails here until it has a sample.
        /// </remarks>
        [Test]
        public void EveryValueBecomesTheTermCommitWrites()
        {
            var table = (Dictionary<Type, Uri>)typeof(XsdTypeMapper)
                .GetField("NativeToXsd", BindingFlags.Static | BindingFlags.NonPublic)
                .GetValue(null);

            CollectionAssert.AreEquivalent(table.Keys, TypedValues.Select(v => v.GetType()),
                "Every type with an XSD datatype needs exactly one sample.");

            var others = new object[]
            {
                "text",
                new LangString("Straße", "de-AT"),
                new TypedLiteral("2026", new Uri("http://www.w3.org/2001/XMLSchema#gYear")),
                new TypedLiteral("x \"y\"", new Uri("http://example.org/custom#type")),
                new UriRef("http://example.org/a#1"),
                new Uri("http://example.org/a%20b#c"),
                new Resource(new Uri("http://example.org/a#2")),
                new Class(new Uri("http://example.org/a#3")),
                StoreFactory.CreateStore("provider=dotnetrdf").GetModel(new Uri("http://example.org/model")),
            };

            foreach (object value in TypedValues.Concat(others))
            {
                var resource = new Resource(Subject);
                resource.AddPropertyToMapping(P, value, false);

                INode actual = resource.GetTriples().Single().Object;

                var expected = new Graph();
                new NTriplesParser().Load(expected, new StringReader(
                    $"<{Subject.OriginalString}> {SparqlSerializer.SerializePredicateObject(P, value)} ."));

                Assert.AreEqual(expected.Triples.Single().Object, actual, $"{value.GetType()}: {value}");
            }
        }

        [Test]
        public void AValueOfAnUnknownTypeIsRefused()
        {
            var resource = new Resource(Subject);
            resource.AddPropertyToMapping(P, new Version(1, 0), false);

            var error = Assert.Throws<ArgumentException>(() => Write(resource, RdfSerializationFormat.Turtle));

            StringAssert.Contains("System.Version", error.Message);
        }

        [TestCaseSource(nameof(Formats))]
        public void EveryFormatHoldsTheWholeResource(RdfSerializationFormat format)
        {
            var resource = new Resource(Subject);

            foreach (object value in TypedValues)
            {
                resource.AddPropertyToMapping(P, value, false);
            }

            resource.AddProperty(P, "plain");
            resource.AddProperty(P, "Bericht", "de");
            resource.AddProperty(P, "Report", "en-GB");
            resource.AddProperty(Q, new UriRef("http://example.org/a#1"));
            resource.AddProperty(Q, new UriRef("http://example.org/a#2"));
            resource.AddProperty(Q, new Resource(new UriRef("_:b1", true)));
            resource.AddProperty(Q, new Resource(new UriRef("_:b2", true)));

            IGraph graph = ToGraph(resource);

            Assert.AreEqual(TypedValues.Length + 7, graph.Triples.Count);

            string document = Write(resource, format);

            AssertSameGraph(graph, Parse(document, format), document);
        }

        [TestCase(RdfSerializationFormat.GZippedTurtle, RdfSerializationFormat.Turtle)]
        [TestCase(RdfSerializationFormat.GZippedN3, RdfSerializationFormat.N3)]
        [TestCase(RdfSerializationFormat.GZippedNQuads, RdfSerializationFormat.NQuads)]
        [TestCase(RdfSerializationFormat.GZippedTrig, RdfSerializationFormat.Trig)]
        [TestCase(RdfSerializationFormat.GZippedJsonLd, RdfSerializationFormat.JsonLd)]
        [TestCase(RdfSerializationFormat.GZippedRdfXml, RdfSerializationFormat.RdfXml)]
        public void AZippedFormatHoldsTheSameDocument(RdfSerializationFormat zipped, RdfSerializationFormat plain)
        {
            // One triple and an emoji: the case dotNetRDF's own zipping writers get wrong.
            var resource = new Resource(Subject);
            resource.AddProperty(P, "\U0001F600", "de");

            foreach (bool leaveOpen in new[] { true, false })
            {
                var stream = new MemoryStream();
                resource.Write(stream, zipped, leaveOpen: leaveOpen);

                Assert.AreEqual(leaveOpen, stream.CanWrite);

                // ToArray works on a closed MemoryStream.
                using (var unzipped = new GZipStream(new MemoryStream(stream.ToArray()), CompressionMode.Decompress))
                using (var reader = new StreamReader(unzipped))
                {
                    string document = reader.ReadToEnd();

                    AssertSameGraph(ToGraph(resource), Parse(document, plain), document);
                }
            }
        }

        /// <summary>
        /// Any string is one value in the document, in documents of one triple and of several.
        /// </summary>
        /// <remarks>
        /// Both shapes, because dotNetRDF picks a different Turtle and N3 writer for a graph with few
        /// triples per subject, and that one wrote an emoji in a form no parser accepts.
        /// </remarks>
        [TestCaseSource(nameof(Formats))]
        public void AHostileStringStaysOneValue(RdfSerializationFormat format)
        {
            foreach (string value in HostileLiterals.Values())
            {
                if (format == RdfSerializationFormat.RdfXml && value.Contains('\r'))
                {
                    // dotNetRDF writes a carriage return raw, and an XML parser reads that as a line feed
                    // (XML 1.0, 2.11).
                    continue;
                }

                var resource = new Resource(Subject);
                resource.AddProperty(P, value);

                AssertHolds(1);

                resource.AddProperty(P, value, "en");
                resource.AddProperty(Q, value);

                AssertHolds(3);

                void AssertHolds(int count)
                {
                    string document = Write(resource, format);
                    IGraph graph = Parse(document, format);

                    Assert.AreEqual(count, graph.Triples.Count, document);

                    foreach (Triple triple in graph.Triples)
                    {
                        Assert.AreEqual(value, ((ILiteralNode)triple.Object).Value, document);
                    }
                }
            }
        }

        /// <summary>
        /// Both localized containers are written in full, the untagged value included.
        /// </summary>
        /// <remarks>
        /// The JSON converter this replaces dropped the untagged value for as long as the containers were
        /// serialized as the collections they also are.
        /// </remarks>
        [Test]
        public void ALocalizedContainerIsWrittenWithItsUntaggedValue()
        {
            var document = new LocalizedDocument(Subject);
            document.Title["de"] = "Bericht";
            document.Title["en"] = "Report";
            document.Title.Invariant = "plain";
            document.Keywords.Add("de", "eins");
            document.Keywords.Add("de", "zwei");

            string json = Write(document, RdfSerializationFormat.JsonLd);
            IGraph graph = Parse(json, RdfSerializationFormat.JsonLd);

            string[] literals = graph.Triples
                .Select(t => t.Object).OfType<ILiteralNode>()
                .Select(l => l.Language.Length > 0 ? l.Value + "@" + l.Language : l.Value)
                .ToArray();

            CollectionAssert.AreEquivalent(
                new[] { "Bericht@de", "Report@en", "plain", "eins@de", "zwei@de" }, literals, json);
        }

        [Test]
        public void UnmappedValuesAndTypesAreIncluded()
        {
            var document = new LocalizedDocument(Subject) { Code = "A-1" };
            document.AddProperty(P, 42);

            string[] predicates = document.GetTriples().Select(t => t.Predicate.ToString()).ToArray();

            CollectionAssert.AreEquivalent(new[]
            {
                "http://www.w3.org/1999/02/22-rdf-syntax-ns#type",
                "semio:test:documentCode",
                P.Uri.OriginalString,
            }, predicates);
        }

        /// <summary>
        /// A linked resource is a link. Its own values are not part of this resource.
        /// </summary>
        [Test]
        public void ALinkedResourceIsOnlyLinked()
        {
            var linked = new Resource(new Uri("http://example.org/linked"));
            linked.AddProperty(P, "not mine");

            var resource = new Resource(Subject);
            resource.AddProperty(Q, linked);

            Triple triple = resource.GetTriples().Single();

            Assert.AreEqual("http://example.org/linked", triple.Object.ToString());
        }

        /// <summary>
        /// The same blank node is one node in the document, as subject and as object.
        /// </summary>
        /// <remarks>
        /// <c>nodeID://b1</c> is how Virtuoso spells one. Written as it is spelled, it would be a global
        /// IRI in a document that has left the store.
        /// </remarks>
        [Test]
        public void ABlankNodeIsWrittenAsOne(
            [Values("_:b1", "nodeID://b1")] string id,
            [ValueSource(nameof(Formats))] RdfSerializationFormat format)
        {
            var self = new UriRef(id, true);

            var resource = new Resource(self);
            resource.AddProperty(P, new Resource(self));
            resource.AddProperty(Q, new UriRef(id + "2", true));

            string document = Write(resource, format);
            IGraph graph = Parse(document, format);

            StringAssert.DoesNotContain("nodeID:", document);

            Triple toSelf = graph.Triples.Single(t => t.Predicate.ToString() == P.Uri.OriginalString);
            Triple toOther = graph.Triples.Single(t => t.Predicate.ToString() == Q.Uri.OriginalString);

            Assert.AreEqual(NodeType.Blank, toSelf.Subject.NodeType, document);
            Assert.AreEqual(toSelf.Subject, toSelf.Object, document);
            Assert.AreEqual(toSelf.Subject, toOther.Subject, document);
            Assert.AreEqual(NodeType.Blank, toOther.Object.NodeType, document);
            Assert.AreNotEqual(toOther.Subject, toOther.Object, document);
        }

        [Test]
        public void AnIriThatCannotBeWrittenIsRefused()
        {
            var unwritable = new UriRef("http://example.org/a b");

            var subject = new Resource(unwritable);
            subject.AddProperty(P, 1);

            var predicate = new Resource(Subject);
            predicate.AddProperty(new Property(unwritable), 1);

            var value = new Resource(Subject);
            value.AddProperty(P, unwritable);

            foreach (Resource resource in new[] { subject, predicate, value })
            {
                var stream = new MemoryStream();
                var error = Assert.Throws<NotSupportedException>(() => resource.Write(stream, RdfSerializationFormat.Turtle));

                StringAssert.Contains(unwritable.OriginalString, error.Message);
                Assert.AreEqual(0, stream.Length, "Nothing is written before the resource is known to be writable.");
            }
        }

        private const string Rdf = "http://www.w3.org/1999/02/22-rdf-syntax-ns#";

        /// <summary>
        /// A list that runs in a circle is written like any other triples.
        /// </summary>
        /// <remarks>
        /// dotNetRDF looks for lists to abbreviate and follows them without remembering where it has been.
        /// For the first two shapes its Turtle and N3 writers ended the process with a stack overflow,
        /// which no caller can catch. For the next two they and the RDF/XML writer never finished. The
        /// last one lost the link from the list to itself.
        /// </remarks>
        [Test]
        public void ACyclicListIsWritten(
            [Values(
                "<http://example.org/s> <http://example.org/p> _:a . _:a rdf:first 1 ; rdf:rest _:a .",
                "<http://example.org/s> <http://example.org/p> _:a . _:a rdf:first 1 ; rdf:rest _:b . _:b rdf:first 2 ; rdf:rest _:b .",
                "_:a rdf:first 1 ; rdf:rest rdf:nil, _:a .",
                "_:a rdf:first 1 ; rdf:rest _:b . _:b rdf:first 2 ; rdf:rest rdf:nil, _:a .",
                "_:a rdf:first _:a ; rdf:rest rdf:nil .")]
            string triples,
            [ValueSource(nameof(Formats))] RdfSerializationFormat format)
        {
            if (format == RdfSerializationFormat.JsonLd && triples.Contains("rdf:first _:a"))
            {
                // dotNetRDF follows the JSON-LD algorithm, which leaves such a list out (ADR-0057).
                return;
            }

            var store = StoreFactory.CreateStore("provider=dotnetrdf");
            var model = store.GetModel(new Uri("http://example.org/cyclic"));
            model.Clear();

            string turtle = $"@prefix rdf: <{Rdf}> . {triples}";

            using (var content = new MemoryStream(Encoding.UTF8.GetBytes(turtle)))
            {
                model.Read(content, RdfSerializationFormat.Turtle, true);
            }

            string document = null;

            // The time limit is for the endless loop; nothing can report the stack overflow.
            var writing = Task.Run(() =>
            {
                using (var stream = new MemoryStream())
                {
                    model.Write(stream, format, leaveOpen: true);

                    document = Encoding.UTF8.GetString(stream.ToArray());
                }
            });

            Assert.IsTrue(writing.Wait(TimeSpan.FromSeconds(30)), "The writer did not finish.");

            AssertSameGraph(Parse(turtle, RdfSerializationFormat.Turtle), Parse(document, format), document);
        }

        [TestCaseSource(nameof(Formats))]
        public void AResourceThatIsItsOwnListIsWritten(RdfSerializationFormat format)
        {
            var self = new UriRef("_:b1", true);

            var resource = new Resource(self);
            resource.AddProperty(new Property(new UriRef(Rdf + "first")), 1);
            resource.AddProperty(new Property(new UriRef(Rdf + "rest")), new Resource(self));

            string document = null;

            Assert.IsTrue(Task.Run(() => document = Write(resource, format)).Wait(TimeSpan.FromSeconds(30)),
                "The writer did not finish.");

            AssertSameGraph(ToGraph(resource), Parse(document, format), document);
        }

        /// <summary>
        /// Spellings dotNetRDF's writers change, each a different resource to Trinity and to a store.
        /// </summary>
        private static readonly string[] Spellings =
        {
            "http://example.org:80/a",
            "http://example.org/a/../b",
            "http://example.org/%7ea",
            "http://example.org/%C3%B6",
            "http://example.org/ö",
            "http://EXAMPLE.org/a",
            "http://example.org",
        };

        private static readonly RdfSerializationFormat[] VerbatimFormats =
        {
            RdfSerializationFormat.Turtle,
            RdfSerializationFormat.NTriples,
            RdfSerializationFormat.N3,
            RdfSerializationFormat.NQuads,
            RdfSerializationFormat.Trig,
            RdfSerializationFormat.JsonLd,
        };

        private static Resource[] UsesOf(string iri)
        {
            var subject = new Resource(new UriRef(iri));
            subject.AddProperty(P, 1);

            var predicate = new Resource(Subject);
            predicate.AddProperty(new Property(new UriRef(iri)), 1);

            var link = new Resource(Subject);
            link.AddProperty(P, new UriRef(iri));

            return new[] { subject, predicate, link };
        }

        /// <summary>
        /// An IRI is written exactly as it is spelled, or the document describes another resource.
        /// </summary>
        /// <remarks>
        /// Looks for it in the text: dotNetRDF's parsers normalize an IRI as well, so reading the document
        /// back would show the same difference whoever made it.
        /// </remarks>
        [Test]
        public void AnIriIsWrittenAsItIsSpelled(
            [ValueSource(nameof(Spellings))] string iri,
            [ValueSource(nameof(VerbatimFormats))] RdfSerializationFormat format)
        {
            foreach (Resource resource in UsesOf(iri))
            {
                string document = Write(resource, format);

                string expected = format == RdfSerializationFormat.JsonLd ? $"\"{iri}\"" : $"<{iri}>";

                StringAssert.Contains(expected, document);
            }
        }

        /// <summary>
        /// The two formats whose writer normalizes every IRI refuse one it would change.
        /// </summary>
        [Test]
        public void AnIriTheFormatWouldChangeIsRefused(
            [Values(
                "http://example.org:80/a",
                "http://example.org/a/../b",
                "http://example.org/%7ea",
                "http://example.org/ö",
                "http://EXAMPLE.org/a",
                "http://example.org")]
            string iri,
            [Values(RdfSerializationFormat.RdfXml, RdfSerializationFormat.GZippedRdfXml, RdfSerializationFormat.Json)]
            RdfSerializationFormat format)
        {
            foreach (Resource resource in UsesOf(iri))
            {
                var stream = new MemoryStream();
                var error = Assert.Throws<NotSupportedException>(() => resource.Write(stream, format));

                StringAssert.Contains($"<{iri}>", error.Message);
                StringAssert.Contains("Turtle", error.Message, "Names formats that can hold it.");
                Assert.AreEqual(0, stream.Length);
            }
        }

        /// <summary>
        /// Two links that differ only in spelling are two links.
        /// </summary>
        /// <remarks>
        /// A dotNetRDF graph treats them as one and keeps the first, so a format that needs such a graph
        /// refuses them instead.
        /// </remarks>
        [TestCaseSource(nameof(VerbatimFormats))]
        public void TwoSpellingsStayTwoLinks(RdfSerializationFormat format)
        {
            const string one = "http://example.org/%7ea";
            const string two = "http://example.org/~a";

            var resource = new Resource(Subject);
            resource.AddProperty(P, new Resource(new UriRef(one)));
            resource.AddProperty(P, new Resource(new UriRef(two)));

            Assert.AreEqual(2, resource.ListValues(P).Count());

            if (format == RdfSerializationFormat.JsonLd)
            {
                var error = Assert.Throws<NotSupportedException>(() => Write(resource, format));

                StringAssert.Contains("http://example.org/", error.Message);

                return;
            }

            string document = Write(resource, format);

            StringAssert.Contains($"<{one}>", document);
            StringAssert.Contains($"<{two}>", document);
        }

        /// <summary>
        /// A prefix is used only where prefix and name together are the IRI, letter for letter.
        /// </summary>
        [Test]
        public void APrefixNeverChangesAnIri()
        {
            var resource = new Resource(Subject);
            resource.AddProperty(P, new UriRef("http://example.org/terms#plain"));
            resource.AddProperty(P, new UriRef("http://example.org/terms#a/b"));
            resource.AddProperty(P, new UriRef("http://example.org/terms#a.b."));
            resource.AddProperty(P, new UriRef("http://example.org/terms#%C3%B6"));
            resource.AddProperty(P, new UriRef("http://example.org/terms#"));
            resource.AddProperty(P, new UriRef("http://EXAMPLE.org/terms#upper"));

            var namespaces = new NamespaceMap { { "terms", new Uri("http://example.org/terms#") } };

            foreach (var format in new[] { RdfSerializationFormat.Turtle, RdfSerializationFormat.N3, RdfSerializationFormat.Trig })
            {
                string document = Write(resource, format, namespaces);

                StringAssert.Contains("terms:plain", document);
                StringAssert.Contains("<http://example.org/terms#a/b>", document);
                StringAssert.Contains("<http://example.org/terms#a.b.>", document);
                StringAssert.Contains("<http://example.org/terms#%C3%B6>", document);
                StringAssert.Contains("<http://EXAMPLE.org/terms#upper>", document);

                AssertSameGraph(ToGraph(resource), Parse(document, format), document);
            }
        }

        /// <summary>
        /// A whole graph can hold an IRI with a character an IRI may not contain, because dotNetRDF's
        /// N-Triples parser accepts one. Exporting it does not fail, and does not change it.
        /// </summary>
        [TestCase(RdfSerializationFormat.NTriples)]
        [TestCase(RdfSerializationFormat.NQuads)]
        public void AnUnwritableIriInAWholeGraphIsEscaped(RdfSerializationFormat format)
        {
            var iris = new[] { "http://example.org/a|b", "http://example.org/a b", "http://example.org/{a}" };
            var graph = new Graph();

            foreach (string iri in iris)
            {
                graph.Assert(graph.CreateUriNode(new Uri(iri)), graph.CreateUriNode(P.Uri), graph.CreateLiteralNode("x"));
            }

            string document;

            using (var stream = new MemoryStream())
            {
                StoreBase.WriteGraph(stream, graph, format, leaveOpen: true);

                document = Encoding.UTF8.GetString(stream.ToArray());
            }

            StringAssert.Contains("<http://example.org/a\\u007Cb>", document);
            CollectionAssert.AreEquivalent(iris,
                Parse(document, format).Triples.Select(t => ((IUriNode)t.Subject).Uri.OriginalString));
        }

        /// <summary>
        /// The kinds of term only N3 has are still written in it, and refused in the others.
        /// </summary>
        [Test]
        public void FormulasAreStillWritten()
        {
            var formula = new Graph();
            new Notation3Parser().Load(formula, new StringReader(
                "@prefix t: <http://example.org/terms#> . { ?x t:b t:c . t:c t:b _:n } t:d { t:e t:f 5 } ."));

            string Text(IGraph graph, RdfSerializationFormat format)
            {
                using (var stream = new MemoryStream())
                {
                    StoreBase.WriteGraph(stream, graph, format, leaveOpen: true);

                    return Encoding.UTF8.GetString(stream.ToArray());
                }
            }

            string n3 = Text(formula, RdfSerializationFormat.N3);
            var readFormula = (Graph)Parse(n3, RdfSerializationFormat.N3);
            var statement = readFormula.Triples.Single();

            Assert.AreEqual(2, ((IGraphLiteralNode)statement.Subject).SubGraph.Triples.Count, n3);
            Assert.AreEqual(1, ((IGraphLiteralNode)statement.Object).SubGraph.Triples.Count, n3);
            StringAssert.Contains("?x", n3);

            foreach (var format in VerbatimFormats.Where(f => f != RdfSerializationFormat.JsonLd))
            {
                if (format != RdfSerializationFormat.N3)
                {
                    Assert.Throws<RdfOutputException>(() => Text(formula, format), format.ToString());
                }
            }
        }

        /// <summary>
        /// A triple that is a term of another is refused in every format, before anything is written. The refusal
        /// closes the stream unless it is to be left open, as writing does.
        /// </summary>
        /// <remarks>
        /// TriG had it as <c>&lt;&lt; s p o &gt;&gt;</c>, which RDF 1.2 reads as a reifier, and JSON-LD had
        /// <c>null</c> in its place (ADR-0055).
        /// </remarks>
        [Test]
        public void ATripleAsATermIsRefused(
            [Values] RdfSerializationFormat format,
            [Values("<< t:a t:b \"c\"@de >> t:d 1 .", "t:d t:e << t:a t:b t:c >> .")] string statement,
            [Values] bool leaveOpen)
        {
            var graph = new Graph();
            new TurtleParser(TurtleSyntax.Rdf11Star, false).Load(graph, new StringReader(
                "@prefix t: <http://example.org/terms#> . t:x t:y t:z . " + statement));

            AssertRefused(stream => StoreBase.WriteGraph(stream, graph, format, leaveOpen));

            if (StoreBase.GetUnzippedFormat(format) == RdfSerializationFormat.JsonLd)
            {
                AssertRefused(stream => JsonLdDocument.Write(stream, graph, format, new JsonLdWriteOptions(), leaveOpen));
            }

            void AssertRefused(Action<Stream> write)
            {
                var stream = new MemoryStream();

                Assert.Throws<RdfOutputException>(() => write(stream));
                Assert.AreEqual(leaveOpen, stream.CanWrite);

                // ToArray works on a closed MemoryStream.
                Assert.IsEmpty(stream.ToArray());
            }
        }

        /// <summary>
        /// A decimal without a fraction stays a decimal.
        /// </summary>
        /// <remarks>
        /// dotNetRDF's Turtle family writes a number bare, and a bare <c>5</c> is an <c>xsd:integer</c>:
        /// the document stated another term than <c>Commit()</c> stores, and read back as an int.
        /// </remarks>
        [TestCaseSource(nameof(Formats))]
        public void AWholeDecimalStaysADecimal(RdfSerializationFormat format)
        {
            foreach (decimal value in new[] { 5m, -3m, 0m, decimal.MaxValue })
            {
                var resource = new Resource(Subject);
                resource.AddProperty(P, value);

                string document = Write(resource, format);

                AssertSameGraph(ToGraph(resource), Parse(document, format), document);

                var uri = new Uri("http://example.org/decimals");
                var store = StoreFactory.CreateStore("provider=dotnetrdf");
                store.Read(document, uri, format, false);

                object read = store.GetModel(uri).GetResource(Subject).GetValue(P);

                Assert.AreEqual(value, read, document);
                Assert.IsInstanceOf<decimal>(read, document);
            }
        }

        /// <summary>
        /// A literal read from a model and not changed since is written as the store holds it, as
        /// <c>Commit()</c> writes it (ADR-0056, ADR-0057). The model's own export keeps it as well.
        /// </summary>
        /// <remarks>
        /// Before literals kept their stored term, each of the first group was written with another datatype or
        /// text. A store that normalizes a literal, as Oxigraph and Virtuoso do, returns the normalized one, and
        /// both exports write that.
        /// </remarks>
        [TestCase("42", "integer")]
        [TestCase("5000000000", "integer")]
        [TestCase("99999999999999999999", "integer")]
        [TestCase("007", "int")]
        [TestCase("7", "nonNegativeInteger")]
        [TestCase("P1Y2M", "duration")]
        [TestCase("2026-12-16T10:00:00+02:00", "dateTime")]
        [TestCase("2026", "gYear")]
        [TestCase("10:30:00+02:00", "time")]
        [TestCase("x", "http://example.org/custom")]
        [TestCase("abc", "int")]
        // These were kept before.
        [TestCase("2026-12-16", "date")]
        [TestCase("http://example.org/a b", "anyURI")]
        [TestCase("P1DT2H", "duration")]
        [TestCase("5.00", "decimal")]
        public void AReadLiteralIsWrittenAsTheStoreHoldsIt(string value, string type)
        {
            string iri = type.StartsWith("http") ? type : "http://www.w3.org/2001/XMLSchema#" + type;
            string stored = $"<{Subject.OriginalString}> <{P.Uri.OriginalString}> \"{value}\"^^<{iri}> .";

            IModel model = ReadModel(stored);

            Assert.AreEqual(stored, Write(model.GetResource(Subject), RdfSerializationFormat.NTriples).Trim());

            using (var stream = new MemoryStream())
            {
                model.Write(stream, RdfSerializationFormat.NTriples, leaveOpen: true);

                Assert.AreEqual(stored, Encoding.UTF8.GetString(stream.ToArray()).Trim());
            }
        }

        /// <summary>
        /// Of a resource read from a model, the document states what <c>Commit()</c> would store: the edited
        /// value with the datatype of its .NET type, and the others as the store holds them.
        /// </summary>
        [Test]
        public void AnEditedResourceIsWrittenAsCommitWouldStoreIt()
        {
            const string xsd = "http://www.w3.org/2001/XMLSchema#";
            const string term = "semio:test:term:";

            IModel model = ReadModel(
                $"<{Subject.OriginalString}> <{term}number> \"7\"^^<{xsd}integer> .\n"
                + $"<{Subject.OriginalString}> <{term}text> \"a\"^^<{xsd}token> .\n"
                + $"<{Subject.OriginalString}> <{term}link> \"http://example.org/b\"^^<{xsd}anyURI> .");

            var thing = model.GetResource<StoredTermThing>(Subject);
            thing.Number = 8;

            string document = Write(thing, RdfSerializationFormat.NTriples);

            StringAssert.Contains($"<{term}number> \"8\"^^<{xsd}int> .", document);
            StringAssert.DoesNotContain($"\"7\"^^<{xsd}integer>", document);
            StringAssert.Contains($"<{term}text> \"a\"^^<{xsd}token> .", document);
            StringAssert.Contains($"<{term}link> \"http://example.org/b\"^^<{xsd}anyURI> .", document);

            var committed = new Graph();
            new NTriplesParser().Load(committed, new StringReader(string.Join("\n",
                SparqlSerializer.SerializeWrittenTerms(thing, false).Select(t => $"<{Subject.OriginalString}> {t} ."))));

            AssertSameGraph(committed, Parse(document, RdfSerializationFormat.NTriples), document);
        }

        private static IModel ReadModel(string ntriples)
        {
            var model = StoreFactory.CreateStore("provider=dotnetrdf").GetModel(new Uri("http://example.org/datatypes"));
            model.Clear();

            using (var content = new MemoryStream(Encoding.UTF8.GetBytes(ntriples)))
            {
                model.Read(content, RdfSerializationFormat.NTriples, true);
            }

            return model;
        }

        [Test]
        public void TheStreamIsClosedUnlessLeftOpen()
        {
            var resource = new Resource(Subject);
            resource.AddProperty(P, 1);

            var left = new MemoryStream();
            resource.Write(left, RdfSerializationFormat.JsonLd, leaveOpen: true);

            Assert.IsTrue(left.CanWrite);
            Assert.Greater(left.Length, 0, "What was written is flushed.");

            var closed = new MemoryStream();
            resource.Write(closed, RdfSerializationFormat.JsonLd);

            Assert.IsFalse(closed.CanWrite);
        }

        [Test]
        public void NamespacesShortenTheOutput()
        {
            var resource = new Resource(Subject);
            resource.AddProperty(P, "value");

            var namespaces = new NamespaceMap { { "terms", new Uri("http://example.org/terms#") } };

            string document = Write(resource, RdfSerializationFormat.Turtle, namespaces);

            StringAssert.Contains("terms:p", document);
            AssertSameGraph(ToGraph(resource), Parse(document, RdfSerializationFormat.Turtle), document);
        }

        [Test]
        public void TheBaseUriShortensTheOutput()
        {
            var resource = new Resource(Subject);
            resource.AddProperty(P, "value");

            string document = Write(resource, RdfSerializationFormat.Turtle, baseUri: new Uri("http://example.org/resource"));

            StringAssert.Contains("@base <http://example.org/resource>", document);
            AssertSameGraph(ToGraph(resource), Parse(document, RdfSerializationFormat.Turtle), document);
        }

        [Test]
        public void AResourceWithoutAUriIsRefused()
        {
            var resource = new Resource(Subject) { Uri = null };

            Assert.AreEqual("uri", Assert.Throws<ArgumentNullException>(
                () => Write(resource, RdfSerializationFormat.Turtle)).ParamName);
        }

        [Test]
        public void MissingArgumentsAreNamed()
        {
            var resource = new Resource(Subject);

            Assert.AreEqual("stream", Assert.Throws<ArgumentNullException>(
                () => resource.Write(null, RdfSerializationFormat.Turtle)).ParamName);
            Assert.AreEqual("resource", Assert.Throws<ArgumentNullException>(
                () => ((IResource)null).Write(new MemoryStream(), RdfSerializationFormat.Turtle)).ParamName);
        }

        /// <summary>
        /// An application that serializes a resource with plain Newtonsoft.Json sees its data, not
        /// Trinity's bookkeeping.
        /// </summary>
        /// <remarks>
        /// Trinity does not reference Newtonsoft.Json, so the members are marked with .NET's own
        /// <c>[IgnoreDataMember]</c>, which Newtonsoft honours. <c>IsEmpty</c> matters most: reading it
        /// runs a query, so serializing it costs a round trip to the store per resource.
        /// </remarks>
        [Test]
        public void PlainJsonLeavesOutTheBookkeeping()
        {
            var store = StoreFactory.CreateStore("provider=dotnetrdf");
            var model = store.GetModel(new Uri("http://example.org/model"));

            var resource = model.CreateResource<LocalizedDocument>(Subject);
            resource.Code = "A-1";
            resource.Commit();

            var json = JObject.Parse(JsonConvert.SerializeObject(resource));

            Assert.AreEqual("A-1", (string)json["Code"]);
            CollectionAssert.AreEquivalent(
                new[] { "Title", "Keywords", "Code", "Model", "Uri" }, json.Properties().Select(p => p.Name));
            CollectionAssert.AreEquivalent(
                new[] { "Uri", "IgnoreUnmappedProperties" }, ((JObject)json["Model"]).Properties().Select(p => p.Name));
        }

        #endregion
    }
}
