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
using System.Linq;
using BenchmarkDotNet.Attributes;

namespace Semiodesk.Trinity.Benchmarks
{
    /// <summary>
    /// One resource read through a <see cref="IModelGroup"/>, against models of two sizes (#66).
    /// </summary>
    /// <remarks>
    /// <see cref="ModelGroupBenchmarks"/> measures the group at a fixed 1000 resources, where reading a whole
    /// graph is cheap enough to hide a point read that scans it. This class varies the size: a point read
    /// should cost the same at 1k and 100k, and a row that grows with <see cref="Size"/> is reading every
    /// triple to find one resource. <see cref="PointReadBenchmarks"/> asks the same question of a plain model.
    ///
    /// The data is <see cref="ModelGroupBenchmarks"/>' ring: every person is written once into the union model
    /// and once into the member <c>i % Graphs</c>, links and all. Each category has the three rows that class
    /// has: the group, the same mapped read on the union model as the <b>baseline</b>, and hand-written SPARQL
    /// with one <c>FROM</c> per member. The untyped read has no row of its own for raw SPARQL, as it asks the
    /// store the same as the typed one.
    ///
    /// Seeding 100k resources twice per case would dominate the run, so the graphs are named after
    /// <see cref="Size"/> and <see cref="Graphs"/> and reseeded only when their count is wrong, as
    /// <see cref="LayeredBenchmarkBase"/> does. The in-memory store is new for every case and is reseeded
    /// every time. A group query in memory merges its graphs on every query, so its group rows are O(data)
    /// whatever the query says; the README has the reason.
    /// </remarks>
    public class ModelGroupPointReadBenchmarks : StoreBenchmarkBase
    {
        /// <summary>
        /// Outgoing links per resource, each landing in a different member when there is more than one.
        /// </summary>
        private const int Links = 3;

        /// <summary>
        /// Point lookups per invocation, each against a different subject.
        /// </summary>
        private const int Lookups = 20;

        /// <summary>
        /// Resources in the group, and in the union model.
        /// </summary>
        [Params(1000, 100_000)]
        public int Size { get; set; }

        /// <summary>
        /// Member graphs the resources are spread across.
        /// </summary>
        [Params(1, 16)]
        public int Graphs { get; set; }

        private IModel _union;

        private IModelGroup _group;

        private UriRef[] _members;

        private string _from;

        private int _next;

        public override void GlobalSetup()
        {
            base.GlobalSetup();

            _union = Store.GetModel(BaseUri.GetUriRef($"group-point-union-{Size}"));
            _members = Enumerable.Range(0, Graphs)
                .Select(g => BaseUri.GetUriRef($"group-point-{Size}-of-{Graphs}-member-{g}"))
                .ToArray();
            _from = string.Join(" ", _members.Select(m => "FROM " + SparqlSerializer.SerializeIriRef(m)));

            var total = Size * (2 + Links);

            if (CountTriples(_union.Uri) != total)
            {
                _union.Clear();

                BenchmarkData.SeedRing(Store, _union.Uri, Size, Links, PersonUri);

                AssertSeeded(total, _union.Uri);
            }

            for (var g = 0; g < Graphs; g++)
            {
                var member = Store.GetModel(_members[g]);

                // Person i lives in member i % Graphs, links and all.
                var expected = Enumerable.Range(0, Size).Count(i => i % Graphs == g) * (2 + Links);

                if (CountTriples(member.Uri) == expected)
                {
                    continue;
                }

                member.Clear();

                BenchmarkData.SeedRingShare(Store, member.Uri, Size, Links, Graphs, g, PersonUri);

                AssertSeeded(expected, member.Uri);
            }

            _group = Store.CreateModelGroup(_members.Cast<Uri>().ToArray());

            var throughGroup = Convert.ToInt32(_group
                .ExecuteQuery(new SparqlQuery("SELECT (COUNT(*) AS ?count) WHERE { ?s ?p ?o }", declarePrefixes: false))
                .GetBindings().Single()["count"]);

            if (throughGroup != total)
            {
                throw new InvalidOperationException(
                    $"{Backend}: the group over {Graphs} member(s) reads {throughGroup} triples, expected {total}. "
                    + "An empty or partial group reads fast and says nothing.");
            }
        }

        /// <summary>
        /// The next subject to look up. Strided so consecutive lookups do not touch neighbouring subjects, and
        /// wraps so any number of iterations stays inside the model.
        /// </summary>
        private UriRef NextPerson()
        {
            _next = (_next + 7919) % Size;

            return PersonUri(_next);
        }

        // --- GetResource<T> -----------------------------------------------------------------------

        [Benchmark(Description = "GetResource<T>(uri) (group)", OperationsPerInvoke = Lookups)]
        [BenchmarkCategory("GetResource<T>")]
        public int GetResourceGroup()
        {
            var found = 0;

            for (var i = 0; i < Lookups; i++)
            {
                found += _group.GetResource<BenchmarkPerson>(NextPerson()).FirstName != null ? 1 : 0;
            }

            return Expect(found, Lookups, "GetResource<T> through the group");
        }

        [Benchmark(Description = "GetResource<T>(uri) (union model)", Baseline = true, OperationsPerInvoke = Lookups)]
        [BenchmarkCategory("GetResource<T>")]
        public int GetResourceUnion()
        {
            var found = 0;

            for (var i = 0; i < Lookups; i++)
            {
                found += _union.GetResource<BenchmarkPerson>(NextPerson()).FirstName != null ? 1 : 0;
            }

            return Expect(found, Lookups, "GetResource<T>");
        }

        [Benchmark(Description = "SELECT bound subject, FROM per member (raw)", OperationsPerInvoke = Lookups)]
        [BenchmarkCategory("GetResource<T>")]
        public int GetResourceRaw()
        {
            var found = 0;

            for (var i = 0; i < Lookups; i++)
            {
                found += Raw($"SELECT ?p ?o {_from} WHERE {{ {SparqlSerializer.SerializeUri(NextPerson())} ?p ?o }}");
            }

            return Expect(found, Lookups * (2 + Links), "subject-bound SELECT");
        }

        // --- GetResource, untyped -----------------------------------------------------------------

        [Benchmark(Description = "GetResource(uri) (group, untyped)", OperationsPerInvoke = Lookups)]
        [BenchmarkCategory("GetResource")]
        public int GetResourceUntypedGroup()
        {
            var found = 0;

            for (var i = 0; i < Lookups; i++)
            {
                found += _group.GetResource(NextPerson()) is BenchmarkPerson ? 1 : 0;
            }

            return Expect(found, Lookups, "GetResource(uri) through the group as BenchmarkPerson");
        }

        [Benchmark(Description = "GetResource(uri) (union model, untyped)", Baseline = true, OperationsPerInvoke = Lookups)]
        [BenchmarkCategory("GetResource")]
        public int GetResourceUntypedUnion()
        {
            var found = 0;

            for (var i = 0; i < Lookups; i++)
            {
                found += _union.GetResource(NextPerson()) is BenchmarkPerson ? 1 : 0;
            }

            return Expect(found, Lookups, "GetResource(uri) as BenchmarkPerson");
        }

        // --- ContainsResource ---------------------------------------------------------------------

        [Benchmark(Description = "ContainsResource(uri) (group)", OperationsPerInvoke = Lookups)]
        [BenchmarkCategory("ContainsResource")]
        public int ContainsGroup()
        {
            var found = 0;

            for (var i = 0; i < Lookups; i++)
            {
                found += _group.ContainsResource(NextPerson()) ? 1 : 0;
            }

            return Expect(found, Lookups, "ContainsResource through the group");
        }

        [Benchmark(Description = "ContainsResource(uri) (union model)", Baseline = true, OperationsPerInvoke = Lookups)]
        [BenchmarkCategory("ContainsResource")]
        public int ContainsUnion()
        {
            var found = 0;

            for (var i = 0; i < Lookups; i++)
            {
                found += _union.ContainsResource(NextPerson()) ? 1 : 0;
            }

            return Expect(found, Lookups, "ContainsResource");
        }

        [Benchmark(Description = "ASK bound subject, FROM per member (raw)", OperationsPerInvoke = Lookups)]
        [BenchmarkCategory("ContainsResource")]
        public int ContainsRaw()
        {
            var found = 0;

            for (var i = 0; i < Lookups; i++)
            {
                var query = new SparqlQuery(
                    $"ASK {_from} {{ {SparqlSerializer.SerializeUri(NextPerson())} ?p ?o }}", declarePrefixes: false);

                found += Store.ExecuteQuery(query).GetAnwser() ? 1 : 0;
            }

            return Expect(found, Lookups, "ASK");
        }

        private int Raw(string sparql)
        {
            return Store.ExecuteQuery(new SparqlQuery(sparql, declarePrefixes: false)).GetBindings().Count();
        }
    }
}
