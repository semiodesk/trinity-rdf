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
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;
using VDS.RDF;

namespace Semiodesk.Trinity.Tests.Store
{
    /// <summary>
    /// What a document written by Trinity says, a store can read again: every format, from a string, a
    /// stream and an address.
    /// </summary>
    /// <remarks>
    /// Virtuoso had a format switch of its own with gaps in it (#55). N-Triples and RDF/JSON threw, JSON-LD,
    /// TriG and N-Quads were taken for a file name when read from a string, and from a stream they went to
    /// the graphs they name, or failed for naming none - as a document holding one resource does.
    /// </remarks>
    public abstract class DocumentReadTest<T> : StoreTest<T> where T : IStoreTestSetup
    {
        #region Members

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

        private static readonly Property P = new Property(new UriRef("http://example.org/terms#p"));

        private static readonly Property Q = new Property(new UriRef("http://example.org/terms#q"));

        #endregion

        #region Methods

        private void Read(string document, Uri graph, RdfSerializationFormat format, bool update, bool fromStream)
        {
            if (!fromStream)
            {
                Assert.AreEqual(graph, Store.Read(document, graph, format, update));

                return;
            }

            using (var stream = GenerateStreamFromString(document))
            {
                Assert.AreEqual(graph, Store.Read(stream, graph, format, update, leaveOpen: true));
                Assert.IsTrue(stream.CanRead, "The stream is left open.");
            }
        }

        private static IGraph ToGraph(IEnumerable<Triple> triples)
        {
            var graph = new Graph();
            graph.Assert(triples);

            return graph;
        }

        /// <summary>
        /// The triples a store holds for those it was sent, if it changes some on reading.
        /// </summary>
        /// <remarks>
        /// A resource read back is written as the store holds it (ADR-0056), so it states such a change.
        /// </remarks>
        protected virtual IEnumerable<Triple> GetStoredForm(IEnumerable<Triple> sent)
        {
            return sent;
        }

        private static int Count(IModel model)
        {
            return model.ExecuteQuery(new SparqlQuery("SELECT ?s ?p ?o WHERE { ?s ?p ?o }")).GetBindings().Count();
        }

        /// <summary>
        /// A resource written in any format is the same resource after a store has read the document.
        /// </summary>
        [Test]
        public void AWrittenResourceIsReadBack(
            [ValueSource(nameof(Formats))] RdfSerializationFormat format,
            [Values] bool fromStream)
        {
            var resource = new Resource(BaseUri.GetUriRef("written"));
            resource.AddProperty(P, "two\nlines, \"quoted\" and a \\");
            resource.AddProperty(P, "Straße", "de");
            resource.AddProperty(P, 42);
            resource.AddProperty(P, new DateTime(2026, 12, 17, 10, 30, 15, DateTimeKind.Utc));
            resource.AddProperty(Q, new Resource(BaseUri.GetUriRef("linked")));
            resource.AddProperty(Q, new Resource(new UriRef("_:b1", true)));

            string document;

            using (var stream = new MemoryStream())
            {
                resource.Write(stream, format, leaveOpen: true);

                document = Encoding.UTF8.GetString(stream.ToArray());
            }

            Read(document, Model1.Uri, format, false, fromStream);

            IGraph expected = ToGraph(GetStoredForm(resource.GetTriples()));
            IGraph actual = ToGraph(Model1.GetResource(resource.Uri).GetTriples());

            Assert.IsTrue(expected.Equals(actual),
                $"Expected:\n{string.Join("\n", expected.Triples)}\n\nActual:\n{string.Join("\n", actual.Triples)}\n\nDocument:\n{document}");
        }

        /// <summary>
        /// <c>update</c> adds to what the graph holds; without it the document replaces that.
        /// </summary>
        [Test]
        public void ADocumentIsAddedOrReplaces(
            [ValueSource(nameof(Formats))] RdfSerializationFormat format,
            [Values] bool fromStream)
        {
            foreach (bool update in new[] { true, false })
            {
                var old = Model1.CreateResource(BaseUri.GetUriRef("old"));
                old.AddProperty(P, "old");
                old.Commit();

                var resource = new Resource(BaseUri.GetUriRef("new"));
                resource.AddProperty(P, "new");

                using (var stream = new MemoryStream())
                {
                    resource.Write(stream, format, leaveOpen: true);

                    Read(Encoding.UTF8.GetString(stream.ToArray()), Model1.Uri, format, update, fromStream);
                }

                Assert.AreEqual(update ? 2 : 1, Count(Model1), $"update: {update}");
                Assert.IsTrue(Model1.ContainsResource(resource.Uri));

                Model1.Clear();
            }
        }

        /// <summary>
        /// A document that names graphs of its own is still read into the one the caller names.
        /// </summary>
        [TestCase(RdfSerializationFormat.NQuads, "<http://example.org/s> <http://example.org/p> \"x\" <http://example.org/own> .")]
        [TestCase(RdfSerializationFormat.Trig, "<http://example.org/own> { <http://example.org/s> <http://example.org/p> \"x\" }")]
        [TestCase(RdfSerializationFormat.JsonLd, "{\"@id\":\"http://example.org/own\",\"@graph\":[{\"@id\":\"http://example.org/s\",\"http://example.org/p\":\"x\"}]}")]
        public void ADocumentNamingItsOwnGraphIsReadIntoTheGivenOne(RdfSerializationFormat format, string document)
        {
            foreach (bool fromStream in new[] { false, true })
            {
                Read(document, Model1.Uri, format, false, fromStream);

                Assert.AreEqual(1, Count(Model1), $"from a stream: {fromStream}");
                Assert.IsTrue(Store.GetModel(new Uri("http://example.org/own")).IsEmpty);

                Model1.Clear();
            }
        }

        /// <summary>
        /// Reading from an address follows <c>update</c> as well. Virtuoso ignored it and replaced the graph.
        /// </summary>
        [Test]
        public void ADocumentAtAnAddressIsAddedOrReplaces([Values] bool update)
        {
            var old = Model1.CreateResource(BaseUri.GetUriRef("old"));
            old.AddProperty(P, "old");
            old.Commit();

            WithDocumentAtAnAddress("<http://example.org/new> <http://example.org/p> \"new\" .", address =>
                Assert.AreEqual(Model1.Uri, Store.Read(Model1.Uri, address, RdfSerializationFormat.Turtle, update)));

            Assert.AreEqual(update ? 2 : 1, Count(Model1));
            Assert.IsTrue(Model1.ContainsResource(new Uri("http://example.org/new")));
        }

        /// <summary>
        /// Serves a Turtle document once, on an address of its own.
        /// </summary>
        private static void WithDocumentAtAnAddress(string document, Action<Uri> read)
        {
            var listener = new HttpListener();
            var address = new Uri($"http://localhost:{GetFreePort()}/document.ttl");

            listener.Prefixes.Add(new Uri(address, "/").AbsoluteUri);
            listener.Start();

            try
            {
                var answer = Task.Run(() =>
                {
                    HttpListenerResponse response = listener.GetContext().Response;
                    byte[] body = Encoding.UTF8.GetBytes(document);

                    response.ContentType = "text/turtle";
                    response.OutputStream.Write(body, 0, body.Length);
                    response.Close();
                });

                read(address);

                Assert.IsTrue(answer.Wait(TimeSpan.FromSeconds(10)));
            }
            finally
            {
                listener.Close();
            }
        }

        private static readonly TestCaseData[] RdfStarDocuments =
        {
            new TestCaseData(RdfSerializationFormat.Turtle, "<urn:a> <urn:calls> <urn:b> {| <urn:evidence> \"x\" ; <urn:confidence> 0.9 |} .").SetArgDisplayNames("Turtle", "annotation"),
            new TestCaseData(RdfSerializationFormat.Turtle, "<< <urn:a> <urn:calls> <urn:b> >> <urn:evidence> \"x\" .").SetArgDisplayNames("Turtle", "subject"),
            new TestCaseData(RdfSerializationFormat.Turtle, "<urn:c> <urn:says> << <urn:a> <urn:calls> <urn:b> >> .").SetArgDisplayNames("Turtle", "object"),
            new TestCaseData(RdfSerializationFormat.NTriples, "<< <urn:a> <urn:calls> <urn:b> >> <urn:evidence> \"x\" .").SetArgDisplayNames("NTriples", "subject"),
            new TestCaseData(RdfSerializationFormat.Trig, "<urn:g> { <urn:a> <urn:calls> <urn:b> {| <urn:evidence> \"x\" |} }").SetArgDisplayNames("Trig", "annotation"),
        };

        /// <summary>
        /// A document in the RDF-star syntax is refused from every source, and the graph stays as it was.
        /// </summary>
        /// <remarks>
        /// RDF 1.2 gives the same text another meaning than dotNetRDF does (ADR-0055). Added to Fuseki 6, the two
        /// facts of the first document became two unrelated reifiers, with no error.
        /// </remarks>
        [TestCaseSource(nameof(RdfStarDocuments))]
        public void ADocumentInTheRdfStarSyntaxIsRefused(RdfSerializationFormat format, string document)
        {
            var old = Model1.CreateResource(BaseUri.GetUriRef("old"));
            old.AddProperty(P, "old");
            old.Commit();

            void IsRefused(string source, TestDelegate read)
            {
                var e = Assert.Throws<NotSupportedException>(read, source);

                StringAssert.Contains("urn:calls", e.Message, source);
                Assert.AreEqual(1, Count(Model1), $"From a {source}, the graph is as it was.");
                Assert.IsTrue(Store.GetModel(new Uri("urn:g")).IsEmpty, source);
            }

            foreach (bool update in new[] { true, false })
            {
                IsRefused("string", () => Read(document, Model1.Uri, format, update, fromStream: false));
                IsRefused("stream", () => Read(document, Model1.Uri, format, update, fromStream: true));
                IsRefused("file", () => ReadFile("document", document, format, update));

                if (format == RdfSerializationFormat.Turtle)
                {
                    WithDocumentAtAnAddress(document, address =>
                        IsRefused("web address", () => Store.Read(Model1.Uri, address, format, update)));
                }
            }
        }

        /// <summary>
        /// A JSON-LD document naming a remote context is refused, naming the URL, whether it is read from a string,
        /// a stream or a file. Nothing is fetched and the graph stays as it was (#95, ADR-0060).
        /// </summary>
        /// <remarks>
        /// Before, the context was fetched from the machine doing the reading, and the document read with whatever
        /// came back. A file took another route to the same parser, dotNetRDF's file loader.
        /// </remarks>
        [Test]
        public void ARemoteJsonLdContextIsNotFetched([Values("string", "stream", "file")] string source, [Values] bool update)
        {
            var old = Model1.CreateResource(BaseUri.GetUriRef("old"));
            old.AddProperty(P, "old");
            old.Commit();

            using (var server = new ContextServer())
            {
                string document = "{ \"@context\": \"" + server.Url.OriginalString + "\", \"@id\": \"http://example.org/new\", \"name\": \"new\" }";

                var e = Assert.Throws<NotSupportedException>(() =>
                {
                    if (source == "file")
                    {
                        ReadFile("document.jsonld", document, RdfSerializationFormat.JsonLd, update);
                    }
                    else
                    {
                        Read(document, Model1.Uri, RdfSerializationFormat.JsonLd, update, source == "stream");
                    }
                });

                StringAssert.Contains(server.Url.OriginalString, e.Message);
                Assert.AreEqual(0, server.Requests);
            }

            Assert.AreEqual(1, Count(Model1), "The graph is as it was.");
        }

        /// <summary>
        /// A context supplied through <see cref="JsonLdReadOptions"/> reads the same terms as the same context written
        /// into the document, from a string or a stream, added or replacing (ADR-0060).
        /// </summary>
        /// <remarks>
        /// The supplied context reaches the store as N-Triples, the inline one as the graph dotNetRDF parsed, so this
        /// is what shows the hand-off loses nothing on each store.
        /// </remarks>
        [Test]
        public void ASuppliedJsonLdContextReadsAsTheSameContextInline([Values] bool fromStream, [Values] bool update)
        {
            const string terms = "{ \"p\": { \"@id\": \"http://example.org/terms#p\", \"@type\": \"http://www.w3.org/2001/XMLSchema#integer\" }, " +
                                 "\"q\": { \"@id\": \"http://example.org/terms#q\", \"@language\": \"de-DE\" } }";
            const string body = ", \"@id\": \"http://example.org/s\", \"p\": \"007\", \"q\": [ \"Hallo\", \"Grüß Gott\" ] }";

            var url = new Uri("https://example.org/contexts/terms.jsonld");

            var options = new JsonLdReadOptions();
            options.Contexts[url] = "{ \"@context\": " + terms + " }";

            Assert.AreEqual(Model1.Uri, Store.Read("{ \"@context\": " + terms + body, Model1.Uri, RdfSerializationFormat.JsonLd, update));

            string document = "{ \"@context\": \"" + url.OriginalString + "\"" + body;

            if (fromStream)
            {
                using (var stream = GenerateStreamFromString(document))
                {
                    Assert.AreEqual(Model2.Uri, Store.Read(stream, Model2.Uri, RdfSerializationFormat.JsonLd, update, options, leaveOpen: true));
                    Assert.IsTrue(stream.CanRead, "The stream is left open.");
                }
            }
            else
            {
                Assert.AreEqual(Model2.Uri, Store.Read(document, Model2.Uri, RdfSerializationFormat.JsonLd, update, options));
            }

            string[] Statements(IModel model) => model.ExecuteQuery(new SparqlQuery("CONSTRUCT { ?s ?p ?o } WHERE { ?s ?p ?o }"))
                .GetStatements().Select(s => s.ToString()).OrderBy(s => s, StringComparer.Ordinal).ToArray();

            Assert.AreEqual(3, Statements(Model1).Length);
            CollectionAssert.AreEqual(Statements(Model1), Statements(Model2));
        }

        /// <summary>
        /// A file is read in the format given, whatever its extension says. Virtuoso read it so; the other stores
        /// went by the extension, through dotNetRDF's file loader.
        /// </summary>
        [Test]
        public void AFileIsReadInTheFormatGiven()
        {
            ReadFile("document.ttl",
                "<rdf:RDF xmlns:rdf=\"http://www.w3.org/1999/02/22-rdf-syntax-ns#\" xmlns:ex=\"http://example.org/terms#\">" +
                "<rdf:Description rdf:about=\"http://example.org/a\"><ex:p>x</ex:p></rdf:Description></rdf:RDF>",
                RdfSerializationFormat.RdfXml, false);

            Assert.IsTrue(Model1.ContainsResource(new Uri("http://example.org/a")));
        }

        /// <summary>
        /// A relative IRI in a file is resolved against the file's URI, as dotNetRDF's file loader resolved it.
        /// Virtuoso read a file without a base IRI and refused it.
        /// </summary>
        [Test]
        public void ARelativeIriInAFileIsResolvedAgainstTheFile()
        {
            Uri file = ReadFile("relative.ttl", "<a> <http://example.org/terms#p> \"x\" .", RdfSerializationFormat.Turtle, false);

            Assert.IsTrue(Model1.ContainsResource(new Uri(file, "a")));
        }

        /// <summary>
        /// A zipped file is decompressed when the format given is a zipped one or its name ends in <c>.gz</c>, as
        /// dotNetRDF's file loader decompressed one by its extension. Virtuoso read it as plain text in the format
        /// inside.
        /// </summary>
        /// <remarks>
        /// N-Triples has no zipped format, so its name is the only sign. The line is valid Turtle as well.
        /// </remarks>
        [TestCase("document.ttl.gz", RdfSerializationFormat.GZippedTurtle)]
        [TestCase("document.ttl.gz", RdfSerializationFormat.Turtle)]
        [TestCase("document.nt.gz", RdfSerializationFormat.NTriples)]
        public void AZippedFileIsDecompressed(string name, RdfSerializationFormat format)
        {
            using (var zipped = new MemoryStream())
            {
                using (var zip = new GZipStream(zipped, CompressionMode.Compress, leaveOpen: true))
                {
                    byte[] text = Encoding.UTF8.GetBytes("<http://example.org/a> <http://example.org/terms#p> \"x\" .");

                    zip.Write(text, 0, text.Length);
                }

                ReadFile(name, zipped.ToArray(), format, false);
            }

            Assert.IsTrue(Model1.ContainsResource(new Uri("http://example.org/a")));
        }

        /// <summary>
        /// Writes text to a file as UTF-8 without a byte order mark, and reads it as below.
        /// </summary>
        /// <returns>The file's IRI.</returns>
        private Uri ReadFile(string name, string content, RdfSerializationFormat format, bool update)
        {
            return ReadFile(name, new UTF8Encoding(false).GetBytes(content), format, update);
        }

        /// <summary>
        /// Writes a file to a directory of its own, reads it into the first model and deletes it.
        /// </summary>
        /// <returns>The file's IRI.</returns>
        private Uri ReadFile(string name, byte[] content, RdfSerializationFormat format, bool update)
        {
            string directory = Path.Combine(Path.GetTempPath(), "trinity-read-" + Guid.NewGuid().ToString("N"));
            string path = Path.Combine(directory, name);

            Directory.CreateDirectory(directory);

            try
            {
                File.WriteAllBytes(path, content);

                // The file's IRI as RDF spells it. On Linux new Uri(path) is spelled as the path, which a store
                // takes for no IRI, or for another one.
                var file = new Uri(new Uri(path).AbsoluteUri);

                Assert.AreEqual(Model1.Uri, Store.Read(Model1.Uri, file, format, update));

                return file;
            }
            finally
            {
                Directory.Delete(directory, true);
            }
        }

        /// <summary>
        /// Text outside the ASCII range, an emoji included, is loaded unchanged and can be looked up (#76).
        /// </summary>
        /// <remarks>
        /// The adapters send a loaded graph on as text of their own. dotNetRDF's writers write an emoji as the
        /// escapes of its two UTF-16 halves, <c>\uD83D\uDE00</c>, unless told otherwise, and the Turtle one only
        /// does so for a graph of about one triple per subject. So the size of the graph decides the code path
        /// there, and on Virtuoso adding or replacing, and a blank node, do.
        /// </remarks>
        [Test]
        public void TextOutsideAsciiIsLoadedUnchanged(
            [Values("emoji 😀", "Müller", "漢字", "😀")] string value,
            [Values] bool update,
            [Values] bool manyTriples,
            [Values] bool blankNode)
        {
            var subject = BaseUri.GetUriRef("text");
            var document = new StringBuilder($"<{subject}> a <{NCO.EmailAddress}> ; <{NCO.emailAddress}> \"{value}\" .\n");

            if (manyTriples)
            {
                foreach (int n in Enumerable.Range(0, 10))
                {
                    document.Append($"<{subject}> <http://example.org/p> {n} .\n");
                }
            }

            if (blankNode)
            {
                document.Append("[] <http://example.org/p> \"x\" .\n");
            }

            Store.Read(document.ToString(), Model1.Uri, RdfSerializationFormat.Turtle, update);

            var resource = Model1.GetResource<EmailAddress>(subject);

            Assert.AreEqual(value, resource.Address, "The value is stored unchanged.");

            Assert.AreEqual(1, Model1.AsQueryable<EmailAddress>().Count(r => r.Address == value),
                "The value is found.");

            var query = new SparqlQuery("SELECT ?s WHERE { ?s ?p ?o . FILTER(STR(?o) = @value) }").Bind("@value", value);

            Assert.AreEqual(1, Model1.ExecuteQuery(query).GetBindings().Count(), "The value is found by a filter.");
        }

        /// <summary>
        /// The same for a graph that is nothing but one triple, which takes a path of its own in dotNetRDF.
        /// </summary>
        [Test]
        public void AnEmojiInAGraphOfOneTripleIsLoadedUnchanged([Values] bool update)
        {
            var subject = BaseUri.GetUriRef("text");

            Store.Read($"<{subject}> <{P.Uri}> \"😀\" .", Model1.Uri, RdfSerializationFormat.Turtle, update);

            Assert.AreEqual("😀", Model1.GetResource(subject).GetValue(P));
        }

        /// <summary>
        /// And for an IRI, where a damaged character makes another resource of it.
        /// </summary>
        [Test]
        public virtual void AnEmojiInAnIriIsLoadedUnchanged([Values] bool update)
        {
            var subject = new UriRef("http://example.org/😀");

            Store.Read($"<{subject}> <{P.Uri}> \"x\" .", Model1.Uri, RdfSerializationFormat.Turtle, update);

            Assert.IsTrue(Model1.ContainsResource(subject));
        }

        /// <summary>
        /// Ends <see cref="ACyclicListIsLoaded"/> as inconclusive for a case a store is known to hang on.
        /// </summary>
        protected virtual void SkipIfReadingNeverEnds(string triples, bool update) { }

        /// <summary>
        /// A document in which a list contains or continues into itself is loaded like any other.
        /// </summary>
        /// <remarks>
        /// It is valid RDF. Oxigraph's adapter sent the graph on through a dotNetRDF writer which abbreviates
        /// lists, and looking for them ended the process with a stack overflow.
        /// </remarks>
        [Test]
        public void ACyclicListIsLoaded(
            [Values(
                "<http://example.org/s> <http://example.org/p> _:a . _:a rdf:first 1 ; rdf:rest _:a .",
                "<http://example.org/s> <http://example.org/p> _:a . _:a rdf:first 1 ; rdf:rest _:b . _:b rdf:first 2 ; rdf:rest _:b .",
                "_:a rdf:first 1 ; rdf:rest rdf:nil, _:a .",
                "_:a rdf:first 1 ; rdf:rest _:b . _:b rdf:first 2 ; rdf:rest rdf:nil, _:a .")]
            string triples,
            [Values] bool update)
        {
            SkipIfReadingNeverEnds(triples, update);

            string document = $"@prefix rdf: <http://www.w3.org/1999/02/22-rdf-syntax-ns#> . {triples}";

            var expected = new Graph();
            StoreBase.TryParse(new StringReader(document), expected, RdfSerializationFormat.Turtle);

            // The time limit is for the endless loop; nothing can report the stack overflow.
            var reading = Task.Run(() => Store.Read(document, Model1.Uri, RdfSerializationFormat.Turtle, update));

            Assert.IsTrue(reading.Wait(TimeSpan.FromSeconds(30)), "Reading the document does not end.");
            Assert.AreEqual(expected.Triples.Count, Count(Model1));
        }

        private static int GetFreePort()
        {
            var probe = new TcpListener(IPAddress.Loopback, 0);
            probe.Start();

            int port = ((IPEndPoint)probe.LocalEndpoint).Port;
            probe.Stop();

            return port;
        }

        #endregion
    }
}
