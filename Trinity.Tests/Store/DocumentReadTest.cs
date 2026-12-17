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
using System.IO;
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

        private static IGraph ToGraph(IResource resource)
        {
            var graph = new Graph();
            graph.Assert(resource.GetTriples());

            return graph;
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

            IGraph expected = ToGraph(resource);
            IGraph actual = ToGraph(Model1.GetResource(resource.Uri));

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

            var listener = new HttpListener();
            var address = new Uri($"http://localhost:{GetFreePort()}/document.ttl");

            listener.Prefixes.Add(new Uri(address, "/").AbsoluteUri);
            listener.Start();

            try
            {
                var answer = Task.Run(() =>
                {
                    HttpListenerResponse response = listener.GetContext().Response;
                    byte[] body = Encoding.UTF8.GetBytes("<http://example.org/new> <http://example.org/p> \"new\" .");

                    response.ContentType = "text/turtle";
                    response.OutputStream.Write(body, 0, body.Length);
                    response.Close();
                });

                Assert.AreEqual(Model1.Uri, Store.Read(Model1.Uri, address, RdfSerializationFormat.Turtle, update));
                Assert.IsTrue(answer.Wait(TimeSpan.FromSeconds(10)));
            }
            finally
            {
                listener.Close();
            }

            Assert.AreEqual(update ? 2 : 1, Count(Model1));
            Assert.IsTrue(Model1.ContainsResource(new Uri("http://example.org/new")));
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
