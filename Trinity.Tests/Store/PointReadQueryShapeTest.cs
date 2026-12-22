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
using System.Text.RegularExpressions;

namespace Semiodesk.Trinity.Tests.Store
{
    /// <summary>
    /// Pins the SPARQL a single-resource read emits on <see cref="Model"/>, <see cref="ModelGroup"/> and a
    /// layered view (#66).
    /// </summary>
    /// <remarks>
    /// <c>Model.GetResource(Uri)</c> and both <c>ModelGroup.GetResource</c> overloads bound their subject with
    /// <c>?s ?p ?o . FILTER (?s = &lt;u&gt;)</c>. Every answer was right, and in memory, on Fuseki and on GraphDB it
    /// was fast, which is why nothing caught it: Oxigraph does not turn the equality into a bound term, so it read
    /// every triple of the graph to find one resource (1.1 ms at 1k resources, 46.7 ms at 100k). Only the query text
    /// shows the difference, so this captures it, as <see cref="BulkResourceQueryShapeTest"/> does for the bulk read.
    /// </remarks>
    [TestFixture]
    public class PointReadQueryShapeTest
    {
        private CapturingStore _store;

        private static readonly Uri Model1Uri = new Uri("http://example.org/point/model1");
        private static readonly Uri Model2Uri = new Uri("http://example.org/point/model2");
        private static readonly Uri BaseUri = new Uri("http://example.org/point/base");
        private static readonly Uri AddUri = new Uri("http://example.org/point/add");
        private static readonly Uri RemUri = new Uri("http://example.org/point/rem");

        private static readonly UriRef Subject = new UriRef("http://example.org/point/r0");

        private static readonly Property Name = new Property(new Uri("http://example.org/point/name"));

        /// <summary>
        /// A subject constrained by a filter rather than bound: <c>FILTER (?s = …)</c>, however it is spaced.
        /// </summary>
        private static readonly Regex FilterBoundSubject = new Regex(@"FILTER\s*\(\s*\?s\s*=", RegexOptions.IgnoreCase);

        [SetUp]
        public void SetUp()
        {
            _store = new CapturingStore(StoreFactory.CreateStore("provider=dotnetrdf"));

            foreach (Uri graph in new[] { Model1Uri, Model2Uri, BaseUri, AddUri, RemUri })
            {
                _store.GetModel(graph).Clear();
            }

            // In both members of the group, and in the layered view's baseline, so every read finds it.
            foreach (Uri graph in new[] { Model1Uri, Model2Uri, BaseUri })
            {
                IResource resource = Model(graph).CreateResource(Subject);
                resource.AddProperty(Name, "a name");
                resource.Commit();
            }

            _store.Queries.Clear();
        }

        [TearDown]
        public void TearDown()
        {
            _store.Dispose();
        }

        /// <summary>
        /// Constructed against the capturing store directly. <c>store.GetModel(uri)</c> would not do: the inner
        /// store builds the model with <i>itself</i>, so the decorator never sees the query.
        /// </summary>
        private IModel Model(Uri uri)
        {
            return new Model(_store, uri.ToUriRef());
        }

        private IModelGroup Group()
        {
            return new ModelGroup(_store, Model(Model1Uri), Model(Model2Uri));
        }

        private ILayeredModel View()
        {
            return _store.CreateLayeredModel(BaseUri, AddUri, RemUri);
        }

        /// <summary>
        /// The one query a read issued: subject bound with <c>VALUES</c> ahead of the pattern, no filter, and a
        /// projection resource materialization accepts.
        /// </summary>
        private string AssertBoundWithValues()
        {
            Assert.AreEqual(1, _store.Queries.Count, "one query per read:\n" + string.Join("\n", _store.Queries));

            string sparql = _store.Queries.Single();

            Assert.IsFalse(FilterBoundSubject.IsMatch(sparql),
                "a subject constrained by a FILTER after ?s ?p ?o is a scan of the graph on Oxigraph:\n" + sparql);

            int values = sparql.IndexOf("VALUES ?s", StringComparison.Ordinal);
            int pattern = sparql.IndexOf("?s ?p ?o", values < 0 ? 0 : values, StringComparison.Ordinal);

            Assert.That(values, Is.GreaterThanOrEqualTo(0), "the subject must be bound with VALUES:\n" + sparql);
            Assert.That(pattern, Is.GreaterThan(values), "VALUES must come before the pattern it binds:\n" + sparql);
            StringAssert.Contains(SparqlSerializer.SerializeUri(Subject), sparql, sparql);

            Assert.IsTrue(new SparqlQuery(sparql).ProvidesStatements(),
                "or resource materialization refuses the query outright:\n" + sparql);

            return sparql;
        }

        [Test]
        public void ModelGetResourceBindsItsSubjectWithValues()
        {
            IResource resource = Model(Model1Uri).GetResource(Subject);

            string sparql = AssertBoundWithValues();

            // One graph holds a triple once, so the plain form is enough there and costs nothing extra.
            StringAssert.Contains("SELECT ?s ?p ?o", sparql, sparql);
            Assert.AreEqual("a name", resource.GetValue(Name));
        }

        [Test]
        public void ModelGroupGetResourceBindsItsSubjectWithValues()
        {
            IResource resource = Group().GetResource(Subject);

            string sparql = AssertBoundWithValues();

            // Both members hold the resource, and three of the five stores return a triple once for each FROM.
            StringAssert.Contains("SELECT DISTINCT ?s ?p ?o", sparql, sparql);
            CollectionAssert.AreEqual(new[] { "a name" }, resource.ListValues(Name));
        }

        [Test]
        public void ModelGroupGetResourceOfTBindsItsSubjectWithValues()
        {
            Resource resource = Group().GetResource<Resource>(Subject);

            string sparql = AssertBoundWithValues();

            StringAssert.Contains("SELECT DISTINCT ?s ?p ?o", sparql, sparql);
            CollectionAssert.AreEqual(new[] { "a name" }, resource.ListValues(Name));
        }

        /// <summary>
        /// No single-resource read of any model constrains its subject with a filter.
        /// </summary>
        /// <remarks>
        /// <b>The overloads are discovered, not listed</b>, as <c>BulkResourceQueryShapeTest</c> discovers its
        /// accessors: every <see cref="IModel"/> method named <c>GetResource</c> that takes a <see cref="Uri"/> first,
        /// on all three models. The three above were the ones that filtered; an overload added later is asserted
        /// without anyone remembering to add it. The typed read on a <see cref="Model"/> is a <c>DESCRIBE</c> and has no
        /// pattern at all, which passes.
        /// </remarks>
        [TestCaseSource(nameof(SingleResourceReads))]
        public void NoSingleResourceReadConstrainsItsSubjectWithAFilter(string label, Func<IModel, Uri, object> read)
        {
            foreach (var model in new (string, IModel)[] { ("Model", Model(Model1Uri)), ("ModelGroup", Group()), ("LayeredModel", View()) })
            {
                _store.Queries.Clear();

                Assert.IsNotNull(read(model.Item2, Subject), $"{model.Item1}.{label} must find the resource");
                Assert.IsNotEmpty(_store.Queries, $"{model.Item1}.{label} issued no query, so this asserts nothing");

                foreach (string sparql in _store.Queries)
                {
                    Assert.IsFalse(FilterBoundSubject.IsMatch(sparql),
                        $"{model.Item1}.{label} constrains its subject with a FILTER, a scan on Oxigraph:\n{sparql}");
                }
            }
        }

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

                string label = target.Name + (method.IsGenericMethodDefinition ? "<T>" : "") + "(" + string.Join(", ", target.GetParameters().Select(p => p.ParameterType.Name)) + ")";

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
