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
using System.Globalization;
using System.Linq;
using BenchmarkDotNet.Attributes;

namespace Semiodesk.Trinity.Benchmarks
{
    /// <summary>
    /// A page of events, newest first, read by key (ADR-0059).
    /// </summary>
    /// <remarks>
    /// <para>
    /// No SPARQL store has an index on a key it is asked to sort by, so every page query sorts the whole view: the
    /// cost of a page grows with the view, whether it is read by key or by offset. These rows say by how much, and
    /// what <see cref="KeysetExtensions.GetPage"/> adds over the two queries a caller would write by hand.
    /// </para>
    /// <para>
    /// The hand-written page orders by the key alone. <c>GetPage</c> also groups by the focus node, which takes
    /// the latest of several keys and makes a node appear once; the difference is the price of that. A page in the
    /// middle is also read by <c>OFFSET</c>, the paging that shifts when the data does.
    /// </para>
    /// </remarks>
    public class KeysetPagingBenchmarks : StoreBenchmarkBase
    {
        private const string Ex = "http://localhost/benchmark/keyset#";

        private const string Prologue = "PREFIX ex: <" + Ex + "> ";

        private const string Pattern = "?e a ex:Event ; ex:date ?date";

        private const int PageSize = 20;

        /// <summary>
        /// Three triples per event: its type, its date and its title.
        /// </summary>
        private const int TriplesPerEvent = 3;

        /// <summary>
        /// Events in the model, one minute apart.
        /// </summary>
        [Params(10_000, 100_000)]
        public int Size { get; set; }

        private KeysetView _view;

        /// <summary>
        /// Where the page in the middle starts: after event <c>Size / 2</c>.
        /// </summary>
        private KeysetCursor _middle;

        public override void GlobalSetup()
        {
            base.GlobalSetup();

            var start = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);

            BenchmarkData.Seed(Store, Model.Uri, Size, (buffer, i) =>
            {
                string subject = "<" + EventUri(i).OriginalString + ">";

                buffer.Append(subject).Append(" <http://www.w3.org/1999/02/22-rdf-syntax-ns#type> <").Append(Ex).Append("Event> .\n");
                buffer.Append(subject).Append(" <").Append(Ex).Append("date> \"")
                    .Append(start.AddMinutes(i).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture))
                    .Append("\"^^<http://www.w3.org/2001/XMLSchema#dateTime> .\n");
                buffer.Append(subject).Append(" <").Append(Ex).Append("title> \"Event ").Append(i).Append("\" .\n");

                return TriplesPerEvent;
            });

            AssertSeeded(Size * TriplesPerEvent);

            _view = new KeysetView(
                new SparqlQuery(Prologue + "SELECT ?e ?date WHERE { " + Pattern + " }"),
                new SparqlQuery("CONSTRUCT { ?e ?p ?o } WHERE { ?e ?p ?o }"),
                descending: true);

            // The first page of the events up to the middle one ends with it, so its cursor is the middle's: a
            // cursor does not depend on the view that made it, only on its key, IRI and direction.
            var upToTheMiddle = new KeysetView(
                new SparqlQuery(Prologue + "SELECT ?e ?date WHERE { " + Pattern + " FILTER(?date <= @middle) }")
                    .Bind("@middle", new TypedLiteral(start.AddMinutes(Size / 2).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture),
                        new Uri("http://www.w3.org/2001/XMLSchema#dateTime"))),
                new SparqlQuery("CONSTRUCT { ?e ?p ?o } WHERE { ?e ?p ?o }"),
                descending: true);

            _middle = Model.GetPage(upToTheMiddle, 1).Next
                ?? throw new InvalidOperationException($"{Backend}: no cursor for the middle of the view.");

            if (_middle.Focus.OriginalString != EventUri(Size / 2).OriginalString)
            {
                throw new InvalidOperationException($"{Backend}: the middle cursor is at {_middle.Focus}, not at event {Size / 2}.");
            }
        }

        // --- First page -------------------------------------------------------------------------

        [Benchmark(Description = "first page (GetPage)")]
        [BenchmarkCategory("First page")]
        public int FirstPageKeyset()
        {
            return Verify(Model.GetPage(_view, PageSize), Size - 1);
        }

        [Benchmark(Description = "ORDER BY LIMIT + CONSTRUCT (raw)", Baseline = true)]
        [BenchmarkCategory("First page")]
        public int FirstPageRaw()
        {
            return Verify(RawPage(Prologue + "SELECT ?e WHERE { " + Pattern + " } ORDER BY DESC(?date) LIMIT " + PageSize), Size - 1);
        }

        // --- Middle page ------------------------------------------------------------------------

        [Benchmark(Description = "middle page (GetPage)")]
        [BenchmarkCategory("Middle page")]
        public int MiddlePageKeyset()
        {
            return Verify(Model.GetPage(_view, PageSize, _middle), Size / 2 - 1);
        }

        [Benchmark(Description = "FILTER after the key + CONSTRUCT (raw)", Baseline = true)]
        [BenchmarkCategory("Middle page")]
        public int MiddlePageRaw()
        {
            var query = new SparqlQuery(Prologue + "SELECT ?e WHERE { " + Pattern + " FILTER(?date < @key) } ORDER BY DESC(?date) LIMIT " + PageSize)
                .Bind("@key", _middle.Key);

            return Verify(RawPage(query), Size / 2 - 1);
        }

        [Benchmark(Description = "OFFSET + CONSTRUCT (raw)")]
        [BenchmarkCategory("Middle page")]
        public int MiddlePageOffset()
        {
            int offset = Size - Size / 2;

            return Verify(RawPage(Prologue + "SELECT ?e WHERE { " + Pattern + " } ORDER BY DESC(?date) OFFSET " + offset + " LIMIT " + PageSize), Size / 2 - 1);
        }

        // --- Helpers ----------------------------------------------------------------------------

        private UriRef EventUri(int i)
        {
            return BaseUri.GetUriRef($"event-{i}");
        }

        /// <summary>
        /// The two queries a caller writes by hand: the page's events, then their triples.
        /// </summary>
        private IReadOnlyList<Statement> RawPage(string select)
        {
            return RawPage(new SparqlQuery(select));
        }

        private IReadOnlyList<Statement> RawPage(ISparqlQuery select)
        {
            List<UriRef> focus = Model.ExecuteQuery(select).GetBindings(exactTerms: true).Select(b => (UriRef)b["e"]).ToList();

            string values = string.Join(" ", focus.Select(SparqlSerializer.SerializeUri));

            return Model.ExecuteQuery(new SparqlQuery("CONSTRUCT { ?e ?p ?o } WHERE { VALUES ?e { " + values + " } ?e ?p ?o }"))
                .GetStatements()
                .ToList();
        }

        private int Verify(KeysetPage page, int first)
        {
            Expect(page.Focus.Count, PageSize, "GetPage's focus nodes");
            Expect(page.Focus[0].OriginalString == EventUri(first).OriginalString, true, $"GetPage starting at event {first}");

            return Verify(page.GetStatements().ToList(), first);
        }

        private int Verify(IReadOnlyList<Statement> statements, int first)
        {
            Expect(statements.Count(s => s.Subject.OriginalString == EventUri(first).OriginalString), TriplesPerEvent, $"the triples of event {first}");

            return Expect(statements.Count, PageSize * TriplesPerEvent, "the page's triples");
        }
    }
}
