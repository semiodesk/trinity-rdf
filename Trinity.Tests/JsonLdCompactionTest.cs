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
using System.IO.Compression;
using System.Linq;
using System.Text;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Semiodesk.Trinity.Tests.Query;
using VDS.RDF;
using VDS.RDF.JsonLd;
using VDS.RDF.Parsing;

namespace Semiodesk.Trinity.Tests
{
    /// <summary>
    /// JSON-LD compacted against a context the caller supplies, in memory (ADR-0058).
    /// </summary>
    /// <remarks>
    /// dotNetRDF both writes and reads JSON-LD here, so a round trip alone would only show that the two agree.
    /// <see cref="ACompactedDocumentIsTheOneTheRulesGive"/> compares with a document worked out from the JSON-LD
    /// rules instead. <c>ExactTermsTest</c> writes a constructed graph from each store.
    /// </remarks>
    [TestFixture]
    public class JsonLdCompactionTest
    {
        #region Members

        private const string Ex = "http://example.org/";

        private const string Xsd = "http://www.w3.org/2001/XMLSchema#";

        private static readonly Uri PublishedAt = new Uri("https://example.org/contexts/v1.jsonld");

        /// <summary>
        /// A project with typed literals, text in two languages, an untagged string and a blank node.
        /// </summary>
        private const string Project = @"
            @prefix ex: <http://example.org/> .
            @prefix xsd: <http://www.w3.org/2001/XMLSchema#> .
            ex:project a ex:Project ;
                ex:title ""Trinity""@en , ""Trinität""@de ;
                ex:started ""2026-09-21""^^xsd:date ;
                ex:count ""007""^^xsd:integer ;
                ex:note ""plain"" ;
                ex:lead _:lead .
            _:lead ex:name ""Moritz"" .";

        /// <summary>
        /// The same triples in another order, with another blank node label.
        /// </summary>
        private const string ProjectShuffled = @"
            @prefix ex: <http://example.org/> .
            @prefix xsd: <http://www.w3.org/2001/XMLSchema#> .
            _:someone ex:name ""Moritz"" .
            ex:project ex:lead _:someone ; ex:note ""plain"" ; ex:count ""007""^^xsd:integer .
            ex:project ex:title ""Trinität""@de ; ex:started ""2026-09-21""^^xsd:date .
            ex:project ex:title ""Trinity""@en ; a ex:Project .";

        private const string ProjectContext = @"{
            ""@context"": {
                ""@vocab"": ""http://example.org/"",
                ""@language"": ""en"",
                ""xsd"": ""http://www.w3.org/2001/XMLSchema#"",
                ""started"": { ""@type"": ""xsd:date"" },
                ""count"": { ""@type"": ""xsd:integer"" }
            }
        }";

        #endregion

        #region Methods

        /// <summary>
        /// The compacted document is the one the JSON-LD compaction rules give, byte for byte.
        /// </summary>
        /// <remarks>
        /// Worked out by hand. <c>"Trinity"@en</c> matches the default language and becomes a plain string, while
        /// the untagged <c>"plain"</c> must stay a value object, or a reader would give it that language. The
        /// coerced <c>count</c> stays the text <c>007</c>, not the number 7. <c>ex:project</c> stays absolute,
        /// because <c>@vocab</c> applies to properties and types, not to identifiers. Values are sorted, so the
        /// German title comes first, and the blank node has its RDFC-1.0 label.
        /// </remarks>
        [Test]
        public void ACompactedDocumentIsTheOneTheRulesGive()
        {
            string expected = string.Join("\n",
                "{",
                "  \"@context\": {",
                "    \"@vocab\": \"http://example.org/\",",
                "    \"@language\": \"en\",",
                "    \"xsd\": \"http://www.w3.org/2001/XMLSchema#\",",
                "    \"started\": {",
                "      \"@type\": \"xsd:date\"",
                "    },",
                "    \"count\": {",
                "      \"@type\": \"xsd:integer\"",
                "    }",
                "  },",
                "  \"@graph\": [",
                "    {",
                "      \"@id\": \"_:c14n0\",",
                "      \"name\": {",
                "        \"@value\": \"Moritz\"",
                "      }",
                "    },",
                "    {",
                "      \"@id\": \"http://example.org/project\",",
                "      \"@type\": \"Project\",",
                "      \"count\": \"007\",",
                "      \"lead\": {",
                "        \"@id\": \"_:c14n0\"",
                "      },",
                "      \"note\": {",
                "        \"@value\": \"plain\"",
                "      },",
                "      \"started\": \"2026-09-21\",",
                "      \"title\": [",
                "        {",
                "          \"@language\": \"de\",",
                "          \"@value\": \"Trinität\"",
                "        },",
                "        \"Trinity\"",
                "      ]",
                "    }",
                "  ]",
                "}");

            Assert.AreEqual(expected, WriteText(Construct(Project), new JsonLdWriteOptions { Context = ProjectContext }));
        }

        /// <summary>
        /// A value a coerced term cannot express is written under the property's full IRI, as the compaction rules
        /// say.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Worked out by hand and confirmed with jsonld.js 8.3.3, the reference implementation, which also reads the
        /// document back as the four triples. <c>date</c> coerces to <c>xsd:date</c>, so the untagged
        /// <c>"unknown"</c> cannot use it. With no prefix for the namespace and no <c>@vocab</c>, the full IRI is
        /// the only key left, and there a string means an untagged string. <c>link</c> coerces to an IRI, so the
        /// literal <c>"not a link"</c> goes the same way.
        /// </para>
        /// <para>
        /// dotNetRDF 3.5.2 reads this document wrongly (ADR-0058): under a full-IRI key it applies the coercion of
        /// the term naming that IRI, so <c>"unknown"</c> comes back as an <c>xsd:date</c> and <c>"not a link"</c>
        /// is lost. The writer is right, and is kept right.
        /// </para>
        /// </remarks>
        [Test]
        public void AValueACoercedTermCannotExpressIsWrittenUnderTheFullIri()
        {
            const string turtle = @"
                @prefix ex: <http://example.org/> .
                @prefix xsd: <http://www.w3.org/2001/XMLSchema#> .
                ex:event ex:date ""2026-09-21""^^xsd:date , ""unknown"" ;
                    ex:link ex:target , ""not a link"" .";

            const string context = "{\"xsd\":\"http://www.w3.org/2001/XMLSchema#\",\"date\":{\"@id\":\"http://example.org/date\",\"@type\":\"xsd:date\"},\"link\":{\"@id\":\"http://example.org/link\",\"@type\":\"@id\"}}";

            string expected = "{\"@context\":" + context + ","
                + "\"@id\":\"http://example.org/event\","
                + "\"date\":\"2026-09-21\","
                + "\"http://example.org/date\":\"unknown\","
                + "\"link\":\"http://example.org/target\","
                + "\"http://example.org/link\":\"not a link\"}";

            Assert.AreEqual(expected, WriteText(Construct(turtle), new JsonLdWriteOptions { Context = context, Indented = false }));
        }

        /// <summary>
        /// The same graph gives the same bytes, whatever the order of its triples and the labels of its blank
        /// nodes, with a context and without.
        /// </summary>
        [Test]
        public void TheSameGraphGivesTheSameBytes()
        {
            foreach (JsonLdWriteOptions options in new[]
            {
                new JsonLdWriteOptions { Context = ProjectContext },
                new JsonLdWriteOptions { Context = ProjectContext, Indented = false },
                new JsonLdWriteOptions()
            })
            {
                string first = WriteText(Construct(Project), options);

                Assert.AreEqual(first, WriteText(Construct(ProjectShuffled), options), "shuffled, context: " + (options.Context != null));
                Assert.AreEqual(first, WriteText(Construct(Project), options), "again");
            }
        }

        /// <summary>
        /// A graph whose blank nodes dotNetRDF cannot canonicalize is still written, with its blank nodes numbered in
        /// order of appearance.
        /// </summary>
        /// <remarks>
        /// dotNetRDF 3.5.2 gives up on RDFC-1.0 after 1000 recursions and throws. A list of 100 equal items is
        /// enough, because every list node looks like every other; it is written as an <c>@list</c>, so no label is
        /// left to differ. Six blank nodes all linked to each other keep theirs. Such a document is still the same
        /// graph, but two reads can number its blank nodes differently (ADR-0058).
        /// </remarks>
        [Test]
        public void AGraphTooSymmetricToCanonicalizeIsStillWritten()
        {
            var options = new JsonLdWriteOptions { Context = "{ \"@vocab\": \"http://example.org/\" }" };

            string list = "@prefix ex: <http://example.org/> .\nex:vector ex:values (" + string.Concat(Enumerable.Repeat(" 0", 100)) + " ) .";

            string json = WriteText(Construct(list), options);

            StringAssert.Contains("@list", json);
            Assert.IsTrue(ParseTurtle(list).Equals(ReadJsonLd(json, options)), "list");

            string clique = "@prefix ex: <http://example.org/> .\n" + string.Concat(
                from i in Enumerable.Range(0, 6)
                from j in Enumerable.Range(0, 6)
                where i != j
                select $"_:n{i} ex:knows _:n{j} .\n");

            json = WriteText(Construct(clique), options);

            StringAssert.Contains("\"_:b0\"", json);
            StringAssert.DoesNotContain("c14n", json);
            Assert.IsTrue(ParseTurtle(clique).Equals(ReadJsonLd(json, options)), "clique");
        }

        /// <summary>
        /// Reading the document with the same context gives back the same graph, also where the document names
        /// its context by URL.
        /// </summary>
        [Test]
        public void ReadingTheDocumentBackGivesTheSameGraph()
        {
            const string data = Project + @"
                ex:project ex:custom ""a b""^^<urn:dt:custom> ;
                    ex:steps ( ""one"" ""two"" ""one"" ) ;
                    ex:typedString ""typed""^^xsd:string ;
                    ex:region ""Grüezi""@de-ch ;
                    ex:double ""1.50E0""^^xsd:double ;
                    ex:flag ""1""^^xsd:boolean ;
                    ex:link <http://example.org/other#fragment> .";

            IGraph original = ParseTurtle(data);

            foreach (JsonLdWriteOptions options in new[]
            {
                new JsonLdWriteOptions { Context = ProjectContext },
                new JsonLdWriteOptions { Context = ProjectContext, ContextUrl = PublishedAt },
                new JsonLdWriteOptions()
            })
            {
                string json = WriteText(Construct(data), options);

                IGraph read = ReadJsonLd(json, options);

                Assert.IsTrue(original.Equals(read), "context: " + (options.Context != null) + ", url: " + (options.ContextUrl != null) + "\n" + json);
            }
        }

        /// <summary>
        /// A document compacted against a published context names that URL and does not include the context.
        /// </summary>
        [Test]
        public void ADocumentNamesThePublishedContextByItsUrl()
        {
            var options = new JsonLdWriteOptions { Context = ProjectContext, ContextUrl = PublishedAt };

            JObject document = JObject.Parse(WriteText(Construct(Project), options));

            Assert.AreEqual(PublishedAt.OriginalString, (string)document["@context"]);
            Assert.AreEqual("@context", document.Properties().First().Name, "The context comes first.");
        }

        /// <summary>
        /// A context that imports another by URL needs that document. Without it, the URL is named in the error
        /// and nothing is fetched; with it, the document is written.
        /// </summary>
        [Test]
        public void AContextImportingAnUnsuppliedUrlIsRefused()
        {
            var imported = new Uri("https://schema.example/context.jsonld");

            string context = "[ \"" + imported.OriginalString + "\", { \"@vocab\": \"http://example.org/\" } ]";

            var options = new JsonLdWriteOptions { Context = context };

            var stream = new MemoryStream();

            ArgumentException e = Assert.Throws<ArgumentException>(() => Construct(Project).Write(stream, RdfSerializationFormat.JsonLd, options));

            StringAssert.Contains(imported.OriginalString, e.Message);
            Assert.AreEqual(0, stream.Length, "Nothing is written when the context is refused.");

            options.Contexts[imported] = "{ \"@context\": { \"title\": \"http://example.org/title\" } }";

            JObject document = JObject.Parse(WriteText(Construct(Project), options));

            Assert.IsNotNull(document.SelectToken("$..title"), "The imported term is used.");
        }

        /// <summary>
        /// Any text a literal can hold survives the round trip, including the hostile corpus of ADR-0052.
        /// </summary>
        [Test]
        public void AnyTextSurvivesTheRoundTrip()
        {
            IModel model = NewModel("hostile");
            var subject = new UriRef(Ex + "hostile");
            var predicate = new UriRef(Ex + "text");

            string[] values = HostileLiterals.Values().Concat(new[] { "\"quoted\"", "back\\slash", "tab\tline\nbreak\r", "😀 emoji", "\u0007 bell" }).Distinct().ToArray();

            foreach (string value in values)
            {
                model.ExecuteUpdate(new SparqlUpdate("INSERT DATA { GRAPH @g { @s @p @o } }")
                    .Bind("@g", model).Bind("@s", subject).Bind("@p", predicate).Bind("@o", value));
            }

            var options = new JsonLdWriteOptions { Context = "{ \"text\": \"http://example.org/text\" }" };

            IGraph read = ReadJsonLd(WriteText(model.ExecuteQuery(new SparqlQuery("CONSTRUCT { ?s ?p ?o } WHERE { ?s ?p ?o }")), options), options);

            CollectionAssert.AreEquivalent(values, read.Triples.Select(t => ((ILiteralNode)t.Object).Value).ToArray());
        }

        /// <summary>
        /// A model, a single resource and a zipped document are written the same way.
        /// </summary>
        [Test]
        public void AModelAResourceAndAZippedDocumentAreWrittenAlike()
        {
            IModel model = NewModel("alike");
            model.Read(Project, RdfSerializationFormat.Turtle, false);

            var options = new JsonLdWriteOptions { Context = ProjectContext };

            string expected = WriteText(Construct(Project), options);

            using (var stream = new MemoryStream())
            {
                model.Write(stream, RdfSerializationFormat.JsonLd, options, leaveOpen: true);

                Assert.AreEqual(expected, Encoding.UTF8.GetString(stream.ToArray()), "model");
            }

            using (var stream = new MemoryStream())
            {
                model.Write(stream, RdfSerializationFormat.GZippedJsonLd, options, leaveOpen: true);

                stream.Position = 0;

                using (var zip = new GZipStream(stream, CompressionMode.Decompress))
                using (var reader = new StreamReader(zip))
                {
                    Assert.AreEqual(expected, reader.ReadToEnd(), "zipped");
                }
            }

            IResource project = model.GetResource(new Uri(Ex + "project"));

            using (var stream = new MemoryStream())
            {
                project.Write(stream, RdfSerializationFormat.JsonLd, options, leaveOpen: true);

                JObject document = JObject.Parse(Encoding.UTF8.GetString(stream.ToArray()));

                Assert.AreEqual("007", (string)document["count"], "resource");
                Assert.AreEqual(Ex + "project", (string)document["@id"], "One node, so no @graph.");
            }
        }

        /// <summary>
        /// The options are checked before anything is written: another format, a URL without its context, and a
        /// context that is not JSON.
        /// </summary>
        [Test]
        public void UnusableOptionsAreRefused()
        {
            ISparqlQueryResult result = Construct(Project);

            var stream = new MemoryStream();

            Assert.Throws<ArgumentException>(() => result.Write(stream, RdfSerializationFormat.Turtle, new JsonLdWriteOptions { Context = ProjectContext }), "Turtle");
            Assert.Throws<ArgumentException>(() => result.Write(stream, RdfSerializationFormat.JsonLd, new JsonLdWriteOptions { ContextUrl = PublishedAt }), "URL without context");

            ArgumentException e = Assert.Throws<ArgumentException>(() => result.Write(stream, RdfSerializationFormat.JsonLd, new JsonLdWriteOptions { Context = "{ not json" }));
            StringAssert.Contains(nameof(JsonLdWriteOptions.Context), e.Message);

            Assert.Throws<ArgumentException>(() => result.Write(stream, RdfSerializationFormat.JsonLd, new JsonLdWriteOptions { Context = "\"https://example.org/ctx\"" }), "a URL as the context");
            Assert.Throws<ArgumentNullException>(() => result.Write(stream, RdfSerializationFormat.JsonLd, (JsonLdWriteOptions)null));

            Assert.AreEqual(0, stream.Length);
        }

        /// <summary>
        /// A layered view that is not materialized refuses, as it refuses every CONSTRUCT query.
        /// </summary>
        [Test]
        public void AnUnmaterializedLayeredViewRefuses()
        {
            IStore store = StoreFactory.CreateStore("provider=dotnetrdf");
            IModel baseline = store.CreateModel(new Uri(Ex + "layered/baseline"));
            baseline.Read(Project, RdfSerializationFormat.Turtle, false);

            ILayeredModel view = store.CreateLayeredModel(baseline, store.CreateModel(new Uri(Ex + "layered/additions")), store.CreateModel(new Uri(Ex + "layered/removals")));

            Assert.Throws<NotSupportedException>(() => view.Write(new MemoryStream(), RdfSerializationFormat.JsonLd, new JsonLdWriteOptions { Context = ProjectContext }));
        }

        #endregion

        #region Helpers

        private static IModel NewModel(string name)
        {
            return StoreFactory.CreateStore("provider=dotnetrdf").GetModel(new Uri(Ex + "models/" + name));
        }

        private static ISparqlQueryResult Construct(string turtle)
        {
            IModel model = NewModel("construct");

            model.Read(turtle, RdfSerializationFormat.Turtle, false);

            return model.ExecuteQuery(new SparqlQuery("CONSTRUCT { ?s ?p ?o } WHERE { ?s ?p ?o }"));
        }

        private static string WriteText(ISparqlQueryResult result, JsonLdWriteOptions options)
        {
            using (var stream = new MemoryStream())
            {
                result.Write(stream, RdfSerializationFormat.JsonLd, options, leaveOpen: true);

                return Encoding.UTF8.GetString(stream.ToArray());
            }
        }

        private static IGraph ParseTurtle(string turtle)
        {
            var graph = new VDS.RDF.Graph();

            new TurtleParser().Load(graph, new StringReader(turtle));

            return graph;
        }

        /// <summary>
        /// Reads a document with dotNetRDF, serving the contexts in the options and nothing else.
        /// </summary>
        private static IGraph ReadJsonLd(string json, JsonLdWriteOptions options)
        {
            RemoteDocument Load(Uri url, JsonLdLoaderOptions loaderOptions)
            {
                string text = url.OriginalString == options.ContextUrl?.OriginalString
                    ? options.Context
                    : options.Contexts.First(c => c.Key.OriginalString == url.OriginalString).Value;

                return new RemoteDocument { Document = JToken.Parse(text), DocumentUrl = url };
            }

            var store = new TripleStore();

            new JsonLdParser(new JsonLdProcessorOptions { DocumentLoader = Load }).Load(store, new StringReader(json));

            var graph = new VDS.RDF.Graph();

            foreach (IGraph g in store.Graphs)
            {
                graph.Merge(g);
            }

            return graph;
        }

        #endregion
    }
}
