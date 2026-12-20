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
using System.Text;
using NUnit.Framework;

namespace Semiodesk.Trinity.Tests
{
    /// <summary>
    /// Which format a file is read in, when only its name says (ADR-0060).
    /// </summary>
    /// <remarks>
    /// The stores read a file in the format they are given. Four of them used to choose by extension themselves,
    /// through dotNetRDF's file loader, so <see cref="StoreExtensions.LoadGraphs"/> must now give every format that
    /// loader would have chosen, or a seed file that loaded before is read as RDF/XML.
    /// </remarks>
    [TestFixture]
    public class FileFormatTest
    {
        [TestCase("a.n3", RdfSerializationFormat.N3)]
        [TestCase("a.trig", RdfSerializationFormat.Trig)]
        [TestCase("a.ttl", RdfSerializationFormat.Turtle)]
        [TestCase("A.TTL", RdfSerializationFormat.Turtle)]
        [TestCase("a.nt", RdfSerializationFormat.NTriples)]
        [TestCase("a.nq", RdfSerializationFormat.NQuads)]
        [TestCase("a.rj", RdfSerializationFormat.Json)]
        [TestCase("a.json", RdfSerializationFormat.Json)]
        [TestCase("a.jsonld", RdfSerializationFormat.JsonLd)]
        [TestCase("a.rdf", RdfSerializationFormat.RdfXml)]
        [TestCase("a.owl", RdfSerializationFormat.RdfXml)]
        [TestCase("a.xml", RdfSerializationFormat.RdfXml)]
        [TestCase("a", RdfSerializationFormat.RdfXml)]
        [TestCase("a.rdf.gz", RdfSerializationFormat.GZippedRdfXml)]
        [TestCase("a.gz", RdfSerializationFormat.GZippedRdfXml)]
        [TestCase("a.n3.gz", RdfSerializationFormat.GZippedN3)]
        [TestCase("a.nq.gz", RdfSerializationFormat.GZippedNQuads)]
        [TestCase("a.trig.gz", RdfSerializationFormat.GZippedTrig)]
        [TestCase("a.ttl.GZ", RdfSerializationFormat.GZippedTurtle)]
        [TestCase("a.jsonld.gz", RdfSerializationFormat.GZippedJsonLd)]
        public void TheExtensionNamesTheFormat(string name, RdfSerializationFormat format)
        {
            Assert.AreEqual(format, StoreExtensions.GetSerializationFormat(Path.Combine("dir.ttl", name)));
        }

        /// <summary>
        /// N-Triples and RDF/JSON have no zipped format, and a zipped file of either is refused by name rather than
        /// read as zipped RDF/XML.
        /// </summary>
        [TestCase("a.nt.gz")]
        [TestCase("a.rj.gz")]
        [TestCase("a.json.gz")]
        public void AZippedFileOfAFormatWithNoZippedFormIsRefused(string name)
        {
            var e = Assert.Throws<NotSupportedException>(() => StoreExtensions.GetSerializationFormat(name));

            StringAssert.Contains(name, e.Message);
        }

        /// <summary>
        /// A JSON-LD seed file is read as JSON-LD, and a remote context it names is refused like any other read's.
        /// </summary>
        [Test]
        public void AJsonLdSeedFileIsReadAsJsonLd()
        {
            string directory = Path.Combine(Path.GetTempPath(), "trinity-seed-" + Guid.NewGuid().ToString("N"));

            Directory.CreateDirectory(directory);

            try
            {
                File.WriteAllText(Path.Combine(directory, "inline.jsonld"),
                    "{ \"@context\": { \"name\": \"http://xmlns.com/foaf/0.1/name\" }, \"@id\": \"http://example.org/a\", \"name\": \"Alice\" }",
                    new UTF8Encoding(false));

                File.WriteAllText(Path.Combine(directory, "remote.jsonld"),
                    "{ \"@context\": \"http://localhost:1/context.jsonld\", \"@id\": \"http://example.org/b\", \"name\": \"Bob\" }",
                    new UTF8Encoding(false));

                using (IStore store = StoreFactory.CreateStore("provider=dotnetrdf"))
                {
                    var inline = new Uri("http://example.org/seed/inline");

                    store.LoadGraphs(new[] { (inline, "inline.jsonld") }, baseDirectory: directory);

                    Assert.IsTrue(store.GetModel(inline).ContainsResource(new Uri("http://example.org/a")));

                    var e = Assert.Throws<NotSupportedException>(() =>
                        store.LoadGraphs(new[] { (new Uri("http://example.org/seed/remote"), "remote.jsonld") }, baseDirectory: directory));

                    StringAssert.Contains("http://localhost:1/context.jsonld", e.Message);
                }
            }
            finally
            {
                Directory.Delete(directory, true);
            }
        }
    }
}
