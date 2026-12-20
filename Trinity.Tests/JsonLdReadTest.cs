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
using System.Text;
using NUnit.Framework;
using Semiodesk.Trinity.Tests.Store;

namespace Semiodesk.Trinity.Tests
{
    /// <summary>
    /// Reading JSON-LD never fetches a context: a remote one is refused, naming its URL, unless the caller supplies
    /// it (#95, ADR-0060).
    /// </summary>
    /// <remarks>
    /// A local listener serves the context and counts requests. The shared <c>DocumentReadTest</c> refuses a remote
    /// context from a string, a stream and a file on every store; these are the rules of the loader and the options.
    /// </remarks>
    [TestFixture]
    public class JsonLdReadTest
    {
        #region Members

        private const string Ex = "http://example.org/jsonld/";

        private ContextServer _server;

        private IStore _store;

        private IModel _model;

        #endregion

        #region Setup

        [SetUp]
        public void SetUp()
        {
            _server = new ContextServer();
            _store = StoreFactory.CreateStore("provider=dotnetrdf");
            _model = _store.CreateModel(new Uri(Ex + "model"));
        }

        [TearDown]
        public void TearDown()
        {
            _server.Dispose();
            _store.Dispose();
        }

        #endregion

        #region Refused

        /// <summary>
        /// A context imported by an inline context is not fetched either.
        /// </summary>
        /// <remarks>
        /// dotNetRDF resolves the import against the document's base IRI, which a document read from text does not
        /// have, so it throws an <see cref="ArgumentNullException"/> before any loader is asked. An import inside a
        /// supplied context has that context's URL as its base, and is refused by the loader
        /// (<see cref="ASuppliedContextImportingAnUnsuppliedUrlIsRefused"/>).
        /// </remarks>
        [Test]
        public void AnImportedContextIsNotFetched()
        {
            string document = Document("{ \"@version\": 1.1, \"@import\": " + Quoted(_server.Url) + " }");

            Assert.Catch<Exception>(() => _model.Read(document, RdfSerializationFormat.JsonLd, false));

            Assert.AreEqual(0, _server.Requests);
            Assert.IsTrue(_model.IsEmpty);
        }

        #endregion

        #region Supplied

        /// <summary>
        /// A context supplied under the URL a document names is used, through each of the four overloads, and nothing
        /// is fetched.
        /// </summary>
        [Test]
        public void ASuppliedContextIsUsed([Values] bool fromStream, [Values] bool throughStore)
        {
            var options = new JsonLdReadOptions();
            options.Contexts[_server.Url] = ContextServer.Context;

            string document = Document(Quoted(_server.Url));

            if (fromStream)
            {
                using (var stream = new MemoryStream(Encoding.UTF8.GetBytes(document)))
                {
                    if (throughStore)
                    {
                        Assert.AreEqual(_model.Uri, _store.Read(stream, _model.Uri, RdfSerializationFormat.JsonLd, false, options, leaveOpen: true));
                    }
                    else
                    {
                        Assert.IsTrue(_model.Read(stream, RdfSerializationFormat.JsonLd, false, options, leaveOpen: true));
                    }

                    Assert.IsTrue(stream.CanRead, "The stream is left open.");
                }
            }
            else if (throughStore)
            {
                Assert.AreEqual(_model.Uri, _store.Read(document, _model.Uri, RdfSerializationFormat.JsonLd, false, options));
            }
            else
            {
                Assert.IsTrue(_model.Read(document, RdfSerializationFormat.JsonLd, false, options));
            }

            Statement statement = Statements(_model).Single();

            Assert.AreEqual("http://xmlns.com/foaf/0.1/name", statement.Predicate.OriginalString);
            Assert.AreEqual("Alice", statement.Object);
            Assert.AreEqual(0, _server.Requests);
        }

        /// <summary>
        /// A supplied context that imports a URL nobody supplied is refused, naming that URL, and it is not fetched.
        /// </summary>
        [Test]
        public void ASuppliedContextImportingAnUnsuppliedUrlIsRefused()
        {
            var main = new Uri("http://example.org/contexts/main.jsonld");

            var options = new JsonLdReadOptions();
            options.Contexts[main] = "{ \"@context\": { \"@version\": 1.1, \"@import\": " + Quoted(_server.Url) + " } }";

            var e = Assert.Throws<NotSupportedException>(() => _model.Read(Document(Quoted(main)), RdfSerializationFormat.JsonLd, false, options));

            StringAssert.Contains(_server.Url.OriginalString, e.Message);
            Assert.AreEqual(0, _server.Requests);
            Assert.IsTrue(_model.IsEmpty);
        }

        /// <summary>
        /// A context is served only under the URL as the document spells it.
        /// </summary>
        [TestCase("#context")]
        [TestCase("/")]
        public void AContextIsMatchedAsItsUrlIsSpelled(string suffix)
        {
            var options = new JsonLdReadOptions();
            options.Contexts[new Uri(_server.Url.OriginalString + suffix)] = ContextServer.Context;

            var e = Assert.Throws<NotSupportedException>(() => _model.Read(Document(Quoted(_server.Url)), RdfSerializationFormat.JsonLd, false, options));

            StringAssert.Contains(_server.Url.OriginalString, e.Message);
            Assert.AreEqual(0, _server.Requests);
        }

        /// <summary>
        /// A document the writer compacted against a published context reads back as the same graph, with that context
        /// supplied under its URL.
        /// </summary>
        [Test]
        public void ADocumentWrittenAgainstAPublishedContextReadsBack()
        {
            _model.Read(
                "@prefix ex: <" + Ex + "> . @prefix xsd: <http://www.w3.org/2001/XMLSchema#> .\n" +
                "ex:a ex:n \"007\"^^xsd:integer ; ex:t \"Hallo\"@de-DE, \"plain\" ; ex:link ex:b ; ex:inner [ ex:t \"inner\"@en ] .",
                RdfSerializationFormat.Turtle, false);

            var writing = new JsonLdWriteOptions
            {
                Context = "{ \"@context\": { \"ex\": \"" + Ex + "\", \"@language\": \"de-DE\" } }",
                ContextUrl = new Uri("https://example.org/contexts/published.jsonld")
            };

            var reading = new JsonLdReadOptions();
            reading.Contexts[writing.ContextUrl] = writing.Context;

            IModel copy = _store.CreateModel(new Uri(Ex + "copy"));

            using (var stream = new MemoryStream())
            {
                _model.Write(stream, RdfSerializationFormat.JsonLd, writing, leaveOpen: true);

                stream.Position = 0;

                copy.Read(stream, RdfSerializationFormat.JsonLd, false, reading);
            }

            AssertSameGraph(_model, copy);
        }

        /// <summary>
        /// The options apply to JSON-LD only and are required, and a refused call leaves a stream open.
        /// </summary>
        [Test]
        public void TheOptionsAreChecked()
        {
            var options = new JsonLdReadOptions();

            using (var stream = new MemoryStream(Encoding.UTF8.GetBytes("<" + Ex + "a> <" + Ex + "p> \"x\" .")))
            {
                var e = Assert.Throws<ArgumentException>(() => _store.Read(stream, _model.Uri, RdfSerializationFormat.Turtle, false, options));

                Assert.AreEqual("format", e.ParamName);
                Assert.IsTrue(stream.CanRead, "The stream is left as it was.");

                Assert.Throws<ArgumentNullException>(() => _model.Read(stream, RdfSerializationFormat.JsonLd, false, (JsonLdReadOptions)null));
                Assert.IsTrue(stream.CanRead, "The stream is left as it was.");
            }

            options.Contexts[new Uri("http://example.org/contexts/broken.jsonld")] = "not JSON";

            var broken = Assert.Throws<ArgumentException>(() => _model.Read(Document("{}"), RdfSerializationFormat.JsonLd, false, options));

            StringAssert.Contains("http://example.org/contexts/broken.jsonld", broken.Message);
            Assert.IsTrue(_model.IsEmpty);
        }

        /// <summary>
        /// Each overload names the argument it refuses, and a context that is not one JSON object is refused naming
        /// its URL, before anything is read.
        /// </summary>
        [Test]
        public void TheArgumentsAreChecked()
        {
            var options = new JsonLdReadOptions();
            string document = Document("{}");
            const RdfSerializationFormat jsonLd = RdfSerializationFormat.JsonLd;

            using (var stream = new MemoryStream(Encoding.UTF8.GetBytes(document)))
            {
                Assert.AreEqual("model", Assert.Throws<ArgumentNullException>(() => ((IModel)null).Read(stream, jsonLd, false, options)).ParamName);
                Assert.AreEqual("model", Assert.Throws<ArgumentNullException>(() => ((IModel)null).Read(document, jsonLd, false, options)).ParamName);
                Assert.AreEqual("store", Assert.Throws<ArgumentNullException>(() => ((IStore)null).Read(stream, _model.Uri, jsonLd, false, options)).ParamName);
                Assert.AreEqual("store", Assert.Throws<ArgumentNullException>(() => ((IStore)null).Read(document, _model.Uri, jsonLd, false, options)).ParamName);
            }

            Assert.AreEqual("stream", Assert.Throws<ArgumentNullException>(() => _model.Read((Stream)null, jsonLd, false, options)).ParamName);
            Assert.AreEqual("content", Assert.Throws<ArgumentNullException>(() => _store.Read((string)null, _model.Uri, jsonLd, false, options)).ParamName);

            var missing = new Uri("http://example.org/contexts/missing.jsonld");
            options.Contexts[missing] = null;

            StringAssert.Contains(missing.OriginalString, Assert.Throws<ArgumentException>(() => _model.Read(document, jsonLd, false, options)).Message);

            var two = new Uri("http://example.org/contexts/two.jsonld");
            options.Contexts.Clear();
            options.Contexts[two] = "{ \"@context\": {} } {}";

            StringAssert.Contains(two.OriginalString, Assert.Throws<ArgumentException>(() => _model.Read(document, jsonLd, false, options)).Message);

            Assert.IsTrue(_model.IsEmpty);
        }

        /// <summary>
        /// With options, a document gives the same graph as a plain read: typed and tagged literals, a blank node, a
        /// list, and the triples of a named graph, which go into the model as they do without options.
        /// </summary>
        /// <remarks>
        /// With options the triples reach the store as N-Triples, which cannot hold a malformed language tag, and
        /// <c>RdfTextWriter</c> refuses one; an IRI with a space it writes with an escape. The document has both:
        /// dotNetRDF drops each such value before either path sees it, so the two agree. Should a dotNetRDF upgrade
        /// keep them, a read with options could throw or store another term where a plain read does not, and this test
        /// says so (ADR-0060).
        /// </remarks>
        [Test]
        public void AReadWithOptionsGivesWhatAPlainReadGives([Values] bool update)
        {
            const string document = @"{
                ""@context"": { ""ex"": ""http://example.org/jsonld/"", ""xsd"": ""http://www.w3.org/2001/XMLSchema#"" },
                ""@graph"": [
                    { ""@id"": ""ex:a"",
                      ""ex:n"": { ""@value"": ""007"", ""@type"": ""xsd:integer"" },
                      ""ex:t"": { ""@value"": ""Hallo"", ""@language"": ""de-DE"" },
                      ""ex:b"": { ""ex:c"": ""inner"" },
                      ""ex:l"": { ""@list"": [ 1, ""x"", { ""@id"": ""ex:item"" } ] },
                      ""ex:q"": ""a \""quoted\"" line\nand another"",
                      ""ex:tag"": { ""@value"": ""malformed tag"", ""@language"": ""en_US"" },
                      ""ex:host"": { ""@id"": ""http://EXAMPLE.org:80/jsonld/spelled"" } },
                    { ""@id"": ""http://example.org/jsonld/a space"", ""ex:p"": ""an IRI with a space"" },
                    { ""@id"": ""ex:g"", ""@graph"": [ { ""@id"": ""ex:s"", ""ex:p"": ""in a named graph"" } ] }
                ]
            }";

            IModel copy = _store.CreateModel(new Uri(Ex + "copy"));

            _model.Read(document, RdfSerializationFormat.JsonLd, update);
            copy.Read(document, RdfSerializationFormat.JsonLd, update, new JsonLdReadOptions());

            AssertSameGraph(_model, copy);
        }

        #endregion

        #region Helpers

        private static System.Collections.Generic.List<Statement> Statements(IModel model)
        {
            return model.ExecuteQuery(new SparqlQuery("CONSTRUCT { ?s ?p ?o } WHERE { ?s ?p ?o }")).GetStatements().ToList();
        }

        private static void AssertSameGraph(IModel expected, IModel actual)
        {
            using (VDS.RDF.Graph a = StoreBase.ToGraph(Statements(expected)))
            using (VDS.RDF.Graph b = StoreBase.ToGraph(Statements(actual)))
            {
                Assert.Greater(a.Triples.Count, 0);
                Assert.AreEqual(a.Triples.Count, b.Triples.Count);
                Assert.IsTrue(a.Equals(b), "The two graphs are isomorphic.");
            }
        }

        private static string Document(string context)
        {
            return "{ \"@context\": " + context + ", \"@id\": \"" + Ex + "a\", \"name\": \"Alice\" }";
        }

        private static string Quoted(Uri url)
        {
            return "\"" + url.OriginalString + "\"";
        }

        #endregion
    }
}
