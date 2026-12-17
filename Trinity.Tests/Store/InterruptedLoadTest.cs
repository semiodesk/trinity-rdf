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
using Semiodesk.Trinity.Tests.Linq;
using System;
using System.IO;
using System.Linq;
using System.Text;

namespace Semiodesk.Trinity.Tests.Store
{
    /// <summary>
    /// A linked collection is loaded in batches (ADR-0046), so a store that fails in between leaves it with
    /// the first batch only. What the resource knows about the rest must not be lost with it.
    /// </summary>
    [TestFixture]
    public class InterruptedLoadTest
    {
        private const string Knows = "http://xmlns.com/foaf/0.1/knows";

        private const int LinkCount = SparqlSerializer.SubjectBindingBatchSize + 1;

        private static readonly UriRef ModelUri = new UriRef("http://example.org/interrupted");

        private static readonly UriRef PersonUri = new UriRef("http://example.org/interrupted/person");

        private CapturingStore _store;

        private Person _person;

        /// <summary>
        /// Loads a person with one link more than a batch holds, and fails while loading the second batch.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _store = new CapturingStore(StoreFactory.CreateStore("provider=dotnetrdf"));
            _store.GetModel(ModelUri).Clear();

            var turtle = new StringBuilder("@prefix foaf: <http://xmlns.com/foaf/0.1/> .\n");

            turtle.Append($"<{PersonUri.OriginalString}> a foaf:Person .\n");

            for (int i = 0; i < LinkCount; i++)
            {
                turtle.Append($"<{PersonUri.OriginalString}> foaf:knows <{PersonUri.OriginalString}{i}> .\n");
                turtle.Append($"<{PersonUri.OriginalString}{i}> a foaf:Person .\n");
            }

            _store.Read(turtle.ToString(), ModelUri, RdfSerializationFormat.Turtle, false);

            // Not GetModel, which would hand out a model that queries the inner store directly.
            _person = new Model(_store, ModelUri).GetResource<Person>(PersonUri);

            int batches = 0;

            _store.Answer = query => query.ToString().Contains("VALUES ?s") && ++batches == 2
                ? throw new IOException("The connection was lost.")
                : (ISparqlQueryResult)null;

            Assert.Throws<IOException>(() => _person.KnownPeople.ToString());
            Assert.IsTrue(_person.IsPartiallyLoaded, "Precondition: the first batch arrived.");

            _store.Answer = null;
        }

        [TearDown]
        public void TearDown()
        {
            _store.Dispose();
        }

        private int CountStoredLinks()
        {
            var query = new SparqlQuery($"SELECT ?o WHERE {{ <{PersonUri.OriginalString}> <{Knows}> ?o }}");

            return _store.GetModel(ModelUri).ExecuteQuery(query).GetBindings().Count();
        }

        [Test]
        public void TheDocumentHoldsEveryLink()
        {
            string document;

            using (var stream = new MemoryStream())
            {
                _person.Write(stream, RdfSerializationFormat.NTriples, leaveOpen: true);

                document = Encoding.UTF8.GetString(stream.ToArray());
            }

            Assert.AreEqual(LinkCount, document.Split('\n').Count(line => line.Contains($"<{Knows}>")));
        }

        [Test]
        public void CommittingDeletesNoLink()
        {
            Assert.IsFalse(_person.HasUnsavedChanges(), "Nothing was changed.");

            _person.FirstName = "Changed";
            _person.Commit();

            Assert.AreEqual(LinkCount, CountStoredLinks());
        }

        [Test]
        public void ReadingAgainLoadsTheRest()
        {
            Assert.AreEqual(LinkCount, _person.KnownPeople.Count);
            Assert.AreEqual(LinkCount, _person.KnownPeople.Distinct().Count());
            Assert.IsFalse(_person.HasUnsavedChanges());
        }
    }
}
