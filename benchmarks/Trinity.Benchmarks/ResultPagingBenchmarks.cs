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
using System.Collections.Generic;
using System.Linq;
using BenchmarkDotNet.Attributes;

namespace Semiodesk.Trinity.Benchmarks
{
    /// <summary>
    /// A page of a caller's query read into objects, <c>ExecuteQuery(query).GetResources&lt;T&gt;(offset, limit)</c>,
    /// through a model, a model group and a layered view (#102).
    /// </summary>
    /// <remarks>
    /// <para>
    /// The page is the query <see cref="SparqlSerializer.SerializeOffsetLimit"/> builds: a sub-select of the page's
    /// subjects, and the <c>?s ?p ?o</c> that reads their triples. The order of the two is what this class
    /// measures. With the triple pattern first, an engine that evaluates in written order reads the whole dataset
    /// before it joins the page.
    /// </para>
    /// <para>
    /// <b>Only Virtuoso implements the paged overload</b>; the other stores throw <c>NotImplementedException</c>
    /// (#103). There the mapped rows send the overload's own query text through the store and read the result into
    /// objects, which is what the overload does on Virtuoso. A row that throws would fail CI's in-memory smoke run.
    /// </para>
    /// <para>
    /// Each category has the mapped page through each kind of model, the same page's text sent raw, and the
    /// baseline: the page written by hand with its sub-select first. The raw rows hold the serializer's text
    /// constant, so the difference between the emitted and the hand-written row is the shape alone.
    /// </para>
    /// <para>
    /// The view's raw and non-Virtuoso rows select the page through a hand-written overlay of the type pattern.
    /// The view's own rewriter is internal; through Virtuoso's overload the page source is the rewritten caller
    /// query. The outer read, which is what the serializer adds, is the same in both.
    /// </para>
    /// <para>
    /// The second page starts at a fixed offset rather than in the middle, so both sizes skip the same number of
    /// subjects and a growing row is the shape, not the offset. The ordered category carries the caller's
    /// <c>ORDER BY</c>, which the serializer dropped before #102; its rows then timed an unordered page. Sorting
    /// is O(n log n) in the subjects, so the ordered rows are not expected to stay flat: they measure what keeping
    /// the order costs. Which subjects make up an ordered page is pinned by the Virtuoso query tests.
    /// </para>
    /// </remarks>
    public class ResultPagingBenchmarks : LayeredBenchmarkBase
    {
        /// <summary>
        /// Resources per page.
        /// </summary>
        private const int PageSize = 20;

        /// <summary>
        /// The offset of the second page, inside the smallest fixture.
        /// </summary>
        private const int LaterOffset = 500;

        /// <summary>
        /// 1,000 and 100,000 resources.
        /// </summary>
        protected override IEnumerable<int> BaselineSizes => new[] { 5_000, 500_000 };

        protected override bool UseMaterialized => false;

        protected override string GraphPrefix => "result-paging";

        private IModelGroup _group;

        private string _personClass;

        /// <summary>
        /// The serializer's page text per page source, offset and ordering, built once: a raw row measures the store.
        /// </summary>
        private readonly Dictionary<(Variant, int, bool), string> _emitted = new Dictionary<(Variant, int, bool), string>();

        private enum Variant
        {
            Model,
            Group,
            View
        }

        public override void GlobalSetup()
        {
            base.GlobalSetup();

            _group = Store.CreateModelGroup(Baseline.Uri, Additions.Uri);
            _personClass = SparqlSerializer.SerializeIriRef(new UriRef(Vocabulary.PersonClass));

            foreach (var offset in new[] { 0, LaterOffset })
            {
                foreach (var ordered in new[] { false, true })
                {
                    foreach (var variant in new[] { Variant.Model, Variant.Group, Variant.View })
                    {
                        _emitted[(variant, offset, ordered)] =
                            SparqlSerializer.SerializeOffsetLimit(Of(variant), PageSource(variant, ordered), offset, PageSize);
                    }
                }
            }
        }

        // --- The first page ---------------------------------------------------------------------

        [Benchmark(Description = "page at 0, mapped (model)")]
        [BenchmarkCategory("PageAt0")]
        public int FirstMappedModel() => Mapped(Variant.Model, 0, false);

        [Benchmark(Description = "page at 0, mapped (group: baseline + additions)")]
        [BenchmarkCategory("PageAt0")]
        public int FirstMappedGroup() => Mapped(Variant.Group, 0, false);

        [Benchmark(Description = "page at 0, mapped (layered view)")]
        [BenchmarkCategory("PageAt0")]
        public int FirstMappedView() => Mapped(Variant.View, 0, false);

        [Benchmark(Description = "page at 0, emitted text (model, raw)")]
        [BenchmarkCategory("PageAt0")]
        public int FirstEmittedModel() => Emitted(Variant.Model, 0, false);

        [Benchmark(Description = "page at 0, emitted text (group, raw)")]
        [BenchmarkCategory("PageAt0")]
        public int FirstEmittedGroup() => Emitted(Variant.Group, 0, false);

        [Benchmark(Description = "page at 0, emitted text (layered view, raw)")]
        [BenchmarkCategory("PageAt0")]
        public int FirstEmittedView() => Emitted(Variant.View, 0, false);

        [Benchmark(Description = "page at 0, sub-select first (model, raw)", Baseline = true)]
        [BenchmarkCategory("PageAt0")]
        public int FirstByHand() => ByHand(0, false);

        // --- A later page -----------------------------------------------------------------------

        [Benchmark(Description = "page at 500, mapped (model)")]
        [BenchmarkCategory("PageAt500")]
        public int LaterMappedModel() => Mapped(Variant.Model, LaterOffset, false);

        [Benchmark(Description = "page at 500, mapped (group: baseline + additions)")]
        [BenchmarkCategory("PageAt500")]
        public int LaterMappedGroup() => Mapped(Variant.Group, LaterOffset, false);

        [Benchmark(Description = "page at 500, mapped (layered view)")]
        [BenchmarkCategory("PageAt500")]
        public int LaterMappedView() => Mapped(Variant.View, LaterOffset, false);

        [Benchmark(Description = "page at 500, emitted text (model, raw)")]
        [BenchmarkCategory("PageAt500")]
        public int LaterEmittedModel() => Emitted(Variant.Model, LaterOffset, false);

        [Benchmark(Description = "page at 500, emitted text (group, raw)")]
        [BenchmarkCategory("PageAt500")]
        public int LaterEmittedGroup() => Emitted(Variant.Group, LaterOffset, false);

        [Benchmark(Description = "page at 500, emitted text (layered view, raw)")]
        [BenchmarkCategory("PageAt500")]
        public int LaterEmittedView() => Emitted(Variant.View, LaterOffset, false);

        [Benchmark(Description = "page at 500, sub-select first (model, raw)", Baseline = true)]
        [BenchmarkCategory("PageAt500")]
        public int LaterByHand() => ByHand(LaterOffset, false);

        // --- The first page of an ordered query -------------------------------------------------

        [Benchmark(Description = "ordered page at 0, mapped (model)")]
        [BenchmarkCategory("OrderedPageAt0")]
        public int OrderedMappedModel() => Mapped(Variant.Model, 0, true);

        [Benchmark(Description = "ordered page at 0, emitted text (model, raw)")]
        [BenchmarkCategory("OrderedPageAt0")]
        public int OrderedEmittedModel() => Emitted(Variant.Model, 0, true);

        [Benchmark(Description = "ordered page at 0, sub-select first (model, raw)", Baseline = true)]
        [BenchmarkCategory("OrderedPageAt0")]
        public int OrderedByHand() => ByHand(0, true);

        // --- The work ---------------------------------------------------------------------------

        private int Mapped(Variant variant, int offset, bool ordered)
        {
            IEnumerable<BenchmarkPerson> page;

            if (Backend == StoreBackend.Virtuoso)
            {
                page = Of(variant).ExecuteQuery(CallerQuery(ordered)).GetResources<BenchmarkPerson>(offset, PageSize);
            }
            else
            {
                var text = SparqlSerializer.SerializeOffsetLimit(Of(variant), PageSource(variant, ordered), offset, PageSize);

                page = Store.ExecuteQuery(new SparqlQuery(text)).GetResources<BenchmarkPerson>();
            }

            return Expect(page.Count(), PageSize, $"a mapped page through the {variant}");
        }

        private int Emitted(Variant variant, int offset, bool ordered)
        {
            return Statements(_emitted[(variant, offset, ordered)], variant, "the serializer's page text");
        }

        /// <summary>
        /// The page on the plain model as the serializer should write it: the subjects first.
        /// </summary>
        private int ByHand(int offset, bool ordered)
        {
            var text = $"SELECT ?s ?p ?o FROM {SparqlSerializer.SerializeIriRef(Baseline.Uri)} WHERE {{ "
                + $"{{ SELECT DISTINCT ?s WHERE {{ ?s a {_personClass} . ?s ?p ?o . }}{OrderBy(ordered)} "
                + $"OFFSET {offset} LIMIT {PageSize} }} ?s ?p ?o . }}";

            return Statements(text, Variant.Model, "the hand-written page");
        }

        /// <summary>
        /// Runs a page as bindings and checks that it holds <see cref="PageSize"/> subjects with all of their triples.
        /// </summary>
        private int Statements(string text, Variant variant, string what)
        {
            var rows = Store.ExecuteQuery(new SparqlQuery(text, declarePrefixes: false)).GetBindings()
                .Select(b => ((Uri)b["s"]).OriginalString).ToList();

            var subjects = rows.Distinct().ToList();

            Expect(subjects.Count, PageSize, $"{what} through the {variant}: subjects");

            return Expect(rows.Count, subjects.Sum(s => TriplesOf(s, variant)), $"{what} through the {variant}: triples");
        }

        // --- The queries ------------------------------------------------------------------------

        private IModel Of(Variant variant)
        {
            switch (variant)
            {
                case Variant.Group: return _group;
                case Variant.View: return View;
                default: return Baseline;
            }
        }

        /// <summary>
        /// The caller's query: the people, with their triples. Virtuoso's overload refuses a query that does not
        /// project exactly <c>?s ?p ?o</c> from a triple of those three.
        /// </summary>
        private SparqlQuery CallerQuery(bool ordered)
        {
            return new SparqlQuery($"SELECT ?s ?p ?o WHERE {{ ?s a {_personClass} . ?s ?p ?o . }}{OrderBy(ordered)}",
                declarePrefixes: false);
        }

        /// <summary>
        /// The query the serializer pages: the caller's, and through the view the type pattern as the overlay reads
        /// it (see the class remarks).
        /// </summary>
        private SparqlQuery PageSource(Variant variant, bool ordered)
        {
            if (variant != Variant.View)
            {
                return CallerQuery(ordered);
            }

            var triple = $"?s a {_personClass}";
            var baseline = SparqlSerializer.SerializeIriRef(Baseline.Uri);
            var additions = SparqlSerializer.SerializeIriRef(Additions.Uri);
            var removals = SparqlSerializer.SerializeIriRef(Removals.Uri);

            return new SparqlQuery(
                $"SELECT ?s WHERE {{ {{ {{ GRAPH {baseline} {{ {triple} }} MINUS {{ GRAPH {removals} {{ {triple} }} }} }} "
                + $"UNION {{ GRAPH {additions} {{ {triple} }} FILTER NOT EXISTS {{ GRAPH {baseline} {{ {triple} }} "
                + $"FILTER NOT EXISTS {{ GRAPH {removals} {{ {triple} }} }} }} }} }} }}{OrderBy(ordered)}",
                declarePrefixes: false);
        }

        private static string OrderBy(bool ordered)
        {
            return ordered ? " ORDER BY DESC(?s)" : "";
        }

        /// <summary>
        /// The triples a page subject has through <paramref name="variant"/>: five for a baseline person, one fewer
        /// through the view for a person whose name is staged for removal, and two for a staged addition, which
        /// the group and the view read.
        /// </summary>
        private int TriplesOf(string subject, Variant variant)
        {
            var person = PersonUri(0).OriginalString;
            var prefix = person.Substring(0, person.Length - 1);

            if (!subject.StartsWith(prefix, StringComparison.Ordinal))
            {
                return variant == Variant.Model ? 0 : 2;
            }

            var i = int.Parse(subject.Substring(prefix.Length));
            var stride = People / RemovedNames;
            var removed = i % stride == 0 && i / stride < RemovedNames;

            return 2 + Links - (variant == Variant.View && removed ? 1 : 0);
        }
    }
}
