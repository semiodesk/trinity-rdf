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
using System.Linq;
using System.Reflection;

namespace Semiodesk.Trinity.Tests.Store
{
    /// <summary>
    /// Pins the SPARQL a layered view emits to read whole resources, one or several (#65, #105).
    /// </summary>
    /// <remarks>
    /// The reads used to bind their subjects with one <c>VALUES</c> block ahead of the overlay. The answers were
    /// right on every store, and in memory, on GraphDB and on Virtuoso it was an index probe, which is why nothing
    /// caught it. Oxigraph does not pass a binding into a <c>UNION</c> that holds a <c>MINUS</c>, so it read the
    /// whole baseline: 18.7 ms per resource at 100k baseline triples, 322 ms for 20 subjects at 1M. Fuseki read it
    /// too. The block now opens each branch of the overlay and its <c>MINUS</c>. Only the query text shows the
    /// difference, so this captures it, as <see cref="BulkResourceQueryShapeTest"/> does for a model's bulk read.
    /// </remarks>
    [TestFixture]
    public class LayeredReadQueryShapeTest
    {
        private CapturingStore _store;

        private readonly List<ISparqlQuery> _queries = new List<ISparqlQuery>();

        private static readonly Uri BaseUri = new Uri("http://example.org/layered-read/base");
        private static readonly Uri AddUri = new Uri("http://example.org/layered-read/add");
        private static readonly Uri RemUri = new Uri("http://example.org/layered-read/rem");
        private static readonly Uri MatUri = new Uri("http://example.org/layered-read/mat");

        private static readonly UriRef Subject = new UriRef("http://example.org/layered-read/r0");
        private static readonly UriRef Other = new UriRef("http://example.org/layered-read/r1");

        private static readonly Property Kept = new Property(new Uri("http://example.org/layered-read/kept"));
        private static readonly Property Removed = new Property(new Uri("http://example.org/layered-read/removed"));
        private static readonly Property Added = new Property(new Uri("http://example.org/layered-read/added"));

        [SetUp]
        public void SetUp()
        {
            _store = new CapturingStore(StoreFactory.CreateStore("provider=dotnetrdf"));

            foreach (Uri graph in new[] { BaseUri, AddUri, RemUri, MatUri })
            {
                _store.GetModel(graph).Clear();
            }

            // Each subject's baseline holds two values; the view removes one and adds a third.
            foreach (UriRef subject in new[] { Subject, Other })
            {
                string s = "<" + subject.OriginalString + "> ";

                _store.Read(s + "<" + Kept.Uri.OriginalString + "> \"kept\" .\n"
                    + s + "<" + Removed.Uri.OriginalString + "> \"removed\" .\n",
                    BaseUri, RdfSerializationFormat.Turtle, true);
                _store.Read(s + "<" + Removed.Uri.OriginalString + "> \"removed\" .\n",
                    RemUri, RdfSerializationFormat.Turtle, true);
                _store.Read(s + "<" + Added.Uri.OriginalString + "> \"added\" .\n",
                    AddUri, RdfSerializationFormat.Turtle, true);
            }

            _queries.Clear();

            // Returning null hands the query on to the inner store; this only records the object, whose
            // ProvidesStatements() the text alone cannot reproduce.
            _store.Answer = query =>
            {
                _queries.Add(query);

                return null;
            };
        }

        [TearDown]
        public void TearDown()
        {
            _store.Dispose();
        }

        private ILayeredModel View(bool materialized = false)
        {
            ILayeredModel view = _store.CreateLayeredModel(BaseUri, AddUri, RemUri, materialized ? MatUri : null);

            _queries.Clear();
            _store.Queries.Clear();

            return view;
        }

        private static string Graph(Uri uri)
        {
            return SparqlSerializer.SerializeIriRef(uri);
        }

        /// <summary>
        /// Every single-resource read of a rewriting view opens each branch of the overlay, and its <c>MINUS</c>,
        /// with the subject's <c>VALUES</c> block, and still reads the view, not the baseline.
        /// </summary>
        [TestCaseSource(nameof(SingleResourceReads))]
        public void ASingleResourceReadBindsTheSubjectInsideTheOverlay(string label, Func<IModel, Uri, object> read)
        {
            ILayeredModel view = View();

            var resource = (IResource)read(view, Subject);

            AssertBoundInsideTheOverlay(label, new[] { Subject });
            AssertTheViewsValues(label, resource);
        }

        /// <summary>
        /// A read of several resources, which is also the lazy load under every mapped link of a resource read
        /// through the view, has the same shape with every subject in the block.
        /// </summary>
        [Test]
        public void ABatchReadBindsItsSubjectsInsideTheOverlay()
        {
            ILayeredModel view = View();

            List<IResource> resources = view.GetResources(new Uri[] { Subject, Other }, typeof(Resource))
                .Cast<IResource>()
                .OrderBy(r => r.Uri.OriginalString)
                .ToList();

            AssertBoundInsideTheOverlay("GetResources(uris, type)", new[] { Subject, Other });

            CollectionAssert.AreEqual(new[] { Subject, Other }, resources.Select(r => r.Uri));

            foreach (IResource resource in resources)
            {
                AssertTheViewsValues(resource.Uri.OriginalString, resource);
            }
        }

        /// <summary>
        /// A materialized view's effective graph is one ordinary graph, where the <c>VALUES</c> block ahead of the
        /// pattern is an index probe already, so its read does not change.
        /// </summary>
        [TestCaseSource(nameof(SingleResourceReads))]
        public void AMaterializedViewKeepsTheValuesForm(string label, Func<IModel, Uri, object> read)
        {
            ILayeredModel view = View(materialized: true);

            var resource = (IResource)read(view, Subject);

            string sparql = _store.Queries.Single();

            StringAssert.Contains("WHERE { VALUES ?s", sparql, sparql);
            StringAssert.DoesNotContain("GRAPH", sparql, sparql);
            Assert.IsTrue(new SparqlQuery(sparql).ProvidesStatements(), sparql);

            AssertTheViewsValues(label, resource);
        }

        private void AssertBoundInsideTheOverlay(string label, UriRef[] subjects)
        {
            Assert.AreEqual(1, _queries.Count, $"{label}: one query per read:\n" + string.Join("\n", _store.Queries));

            string sparql = _store.Queries.Single();
            string values = SparqlSerializer.GenerateSubjectBindings("?s", subjects).Single().Trim();

            // Once ahead of the overlay, the block is the left side of a join that Oxigraph evaluates against
            // the whole overlay, so every pattern it should restrict must open with it instead.
            StringAssert.DoesNotContain("WHERE { VALUES", sparql,
                $"{label}: a block ahead of the overlay is a scan of the baseline on Oxigraph:\n{sparql}");

            foreach (Uri graph in new[] { BaseUri, RemUri, AddUri })
            {
                StringAssert.Contains($"{values} GRAPH {Graph(graph)} {{ ?s ?p ?o }}", sparql,
                    $"{label}: the pattern on {graph} must open with the block:\n{sparql}");
            }

            Assert.AreEqual(3, CountOf(sparql, "VALUES ?s"),
                $"{label}: the block opens the two branches and the MINUS, and nothing else:\n{sparql}");

            Assert.IsTrue(_queries.Single().ProvidesStatements(),
                $"{label}: or resource materialization refuses the query outright:\n{sparql}");
            CollectionAssert.AreEqual(new[] { "s", "p", "o" }, _queries.Single().GetGlobalScopeVariableNames(), label);
        }

        private static void AssertTheViewsValues(string label, IResource resource)
        {
            CollectionAssert.AreEqual(new[] { "kept" }, resource.ListValues(Kept), $"{label}: the baseline value");
            CollectionAssert.IsEmpty(resource.ListValues(Removed), $"{label}: the value staged for removal");
            CollectionAssert.AreEqual(new[] { "added" }, resource.ListValues(Added), $"{label}: the value staged for addition");
        }

        private static int CountOf(string text, string part)
        {
            int count = 0;

            for (int i = text.IndexOf(part, StringComparison.Ordinal); i >= 0; i = text.IndexOf(part, i + part.Length, StringComparison.Ordinal))
            {
                count++;
            }

            return count;
        }

        /// <summary>
        /// The single-resource reads of <see cref="IModel"/>, discovered: every method named <c>GetResource</c>
        /// that takes a <see cref="Uri"/> first, so an overload added later is covered without anyone remembering.
        /// </summary>
        public static IEnumerable<TestCaseData> SingleResourceReads()
        {
            var covered = new List<string>();

            foreach (MethodInfo method in typeof(IModel).GetMethods())
            {
                ParameterInfo[] parameters = method.GetParameters();

                if (method.Name != nameof(IModel.GetResource) || parameters.Length == 0 || parameters[0].ParameterType != typeof(Uri))
                {
                    continue;
                }

                MethodInfo target = method.IsGenericMethodDefinition ? method.MakeGenericMethod(typeof(Resource)) : method;

                object[] tail = target.GetParameters()
                    .Skip(1)
                    .Select(p => p.ParameterType == typeof(Type) ? (object)typeof(Resource) : null)
                    .ToArray();

                string label = target.Name + (method.IsGenericMethodDefinition ? "<T>" : "")
                    + "(" + string.Join(", ", target.GetParameters().Select(p => p.ParameterType.Name)) + ")";

                covered.Add(label);

                yield return new TestCaseData(label, new Func<IModel, Uri, object>((model, uri) =>
                {
                    try
                    {
                        return target.Invoke(model, new object[] { uri }.Concat(tail).ToArray());
                    }
                    catch (TargetInvocationException e)
                    {
                        throw e.InnerException;
                    }
                }));
            }

            Assert.AreEqual(3, covered.Count, "the sweep should find GetResource(Uri), GetResource<T>(Uri) and "
                + "GetResource(Uri, Type); found " + string.Join(", ", covered));
        }
    }
}
