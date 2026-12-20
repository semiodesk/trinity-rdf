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
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Semiodesk.Trinity.Tests.Query;

namespace Semiodesk.Trinity.Tests.Store
{
    /// <summary>
    /// Pages a view by key on every store (ADR-0059).
    /// </summary>
    /// <remarks>
    /// Each store compares and orders the keys itself, so the order is what is tested here: <c>KeysetViewTest</c>
    /// pins the query that asks for it.
    /// </remarks>
    [TestFixture]
    public abstract class KeysetPageTest<T> : StoreTest<T> where T : IStoreTestSetup
    {
        #region Members

        private const string Ex = "http://example.org/keyset/";

        private const string Prefixes = "@prefix ex: <http://example.org/keyset/> .\n@prefix xsd: <http://www.w3.org/2001/XMLSchema#> .\n";

        private const string Focus = "PREFIX ex: <http://example.org/keyset/> SELECT ?e ?date WHERE { ?e a ex:Event ; ex:date ?date }";

        private const string View = "PREFIX ex: <http://example.org/keyset/> CONSTRUCT { ?e ex:title ?title } WHERE { ?e ex:title ?title }";

        /// <summary>
        /// Seven events. Two share a date, so the second is placed by its IRI.
        /// </summary>
        private const string Events = Prefixes + @"
            ex:e1 a ex:Event ; ex:date ""2026-01-01T10:00:00Z""^^xsd:dateTime ; ex:title ""Event 1"" .
            ex:e2 a ex:Event ; ex:date ""2026-01-02T10:00:00Z""^^xsd:dateTime ; ex:title ""Event 2"" .
            ex:e3 a ex:Event ; ex:date ""2026-01-03T10:00:00Z""^^xsd:dateTime ; ex:title ""Event 3"" .
            ex:e4 a ex:Event ; ex:date ""2026-01-04T10:00:00Z""^^xsd:dateTime ; ex:title ""Event 4"" .
            ex:e5 a ex:Event ; ex:date ""2026-01-04T10:00:00Z""^^xsd:dateTime ; ex:title ""Event 5"" .
            ex:e6 a ex:Event ; ex:date ""2026-01-05T10:00:00Z""^^xsd:dateTime ; ex:title ""Event 6"" .
            ex:e7 a ex:Event ; ex:date ""2026-01-06T10:00:00Z""^^xsd:dateTime ; ex:title ""Event 7"" .";

        #endregion

        #region Methods

        /// <summary>
        /// Paging from the latest key returns every event once, in order, and the last page has no cursor.
        /// </summary>
        [Test]
        public virtual void PagesFromTheLatestKeyWithoutGapsOrDuplicates()
        {
            Seed(Events);

            List<KeysetPage> pages = PageThrough(NewView(descending: true), 3);

            CollectionAssert.AreEqual(new[] { 3, 3, 1 }, pages.Select(p => p.Focus.Count));
            CollectionAssert.AreEqual(new[] { "e7", "e6", "e4", "e5", "e3", "e2", "e1" }, Names(pages));
            Assert.IsNull(pages.Last().Next);

            CollectionAssert.AreEquivalent(
                new[] { "Event 7", "Event 6", "Event 4" },
                pages[0].GetStatements().Select(s => (string)s.Object),
                "the first page's subgraph");
        }

        /// <summary>
        /// Paging from the earliest key returns every event once, in the opposite order.
        /// </summary>
        [Test]
        public virtual void PagesFromTheEarliestKey()
        {
            Seed(Events);

            List<KeysetPage> pages = PageThrough(NewView(descending: false), 3);

            CollectionAssert.AreEqual(new[] { "e1", "e2", "e3", "e4", "e5", "e6", "e7" }, Names(pages));
        }

        /// <summary>
        /// An event added or removed before the cursor between two requests leaves the next page as it was. A page
        /// read by offset shifts.
        /// </summary>
        [Test]
        public virtual void AChangeBeforeTheCursorLeavesTheNextPageUnchanged()
        {
            Seed(Events);

            KeysetView view = NewView(descending: true);

            KeysetCursor cursor = Model1.GetPage(view, 3).Next;

            CollectionAssert.AreEqual(new[] { "e5", "e3", "e2" }, OffsetPage(3, 3), "by offset, before");

            Seed(Prefixes + @"ex:e8 a ex:Event ; ex:date ""2026-01-07T10:00:00Z""^^xsd:dateTime ; ex:title ""Event 8"" .");

            CollectionAssert.AreEqual(new[] { "e4", "e5", "e3" }, OffsetPage(3, 3), "by offset, after one was added");
            CollectionAssert.AreEqual(new[] { "e5", "e3", "e2" }, Names(Model1.GetPage(view, 3, cursor)), "by key, after one was added");

            Model1.DeleteResource(new UriRef(Ex + "e7"));
            Model1.DeleteResource(new UriRef(Ex + "e6"));

            CollectionAssert.AreEqual(new[] { "e3", "e2", "e1" }, OffsetPage(3, 3), "by offset, after two were removed");
            CollectionAssert.AreEqual(new[] { "e5", "e3", "e2" }, Names(Model1.GetPage(view, 3, cursor)), "by key, after two were removed");
        }

        /// <summary>
        /// Dates, integers and strings are ordered as values, and the cursor holds the key as the store holds it.
        /// </summary>
        /// <remarks>
        /// The integers are ordered as numbers: 10 comes after 7, as it would not as text. The strings outside ASCII
        /// include a tie, which the cursor's text must break, and are what Virtuoso compared wrongly in every spelling
        /// but <c>STR</c> of the aggregate.
        /// </remarks>
        [Test]
        public virtual void KeysAreOrderedAsValuesAndKeptAsStored()
        {
            var cases = new Dictionary<string, (string a, string b, string c)>
            {
                ["xsd:date"] = ("\"2026-01-02\"^^xsd:date", "\"2026-01-03\"^^xsd:date", "\"2026-01-01\"^^xsd:date"),
                ["xsd:integer"] = ("7", "10", "5"),
                ["string"] = ("\"beta\"", "\"gamma\"", "\"alpha\""),
                ["string outside ASCII, with a tie"] = ("\"Ämter\"", "\"Ömega\"", "\"Ämter\"")
            };

            foreach (KeyValuePair<string, (string a, string b, string c)> keys in cases)
            {
                Model1.Clear();

                Seed(Prefixes +
                    $"ex:a a ex:Event ; ex:date {keys.Value.a} ; ex:title \"A\" .\n" +
                    $"ex:b a ex:Event ; ex:date {keys.Value.b} ; ex:title \"B\" .\n" +
                    $"ex:c a ex:Event ; ex:date {keys.Value.c} ; ex:title \"C\" .");

                List<KeysetPage> pages = PageThrough(NewView(descending: true), 1);

                CollectionAssert.AreEqual(new[] { "b", "a", "c" }, Names(pages), keys.Key);

                foreach (KeysetPage page in pages.Where(p => p.Next != null))
                {
                    Assert.AreEqual(StoredKey(page.Next.Focus), page.Next.Key, keys.Key + ": the cursor of " + page.Next.Focus);
                }
            }
        }

        /// <summary>
        /// An event with several dates is placed by its latest when paging from the latest key, and by its
        /// earliest when paging from the earliest.
        /// </summary>
        [Test]
        public virtual void ANodeWithSeveralKeysIsPlacedByItsLatestOrEarliest()
        {
            Seed(Prefixes + @"
                ex:a a ex:Event ; ex:date ""2026-01-01T10:00:00Z""^^xsd:dateTime , ""2026-01-05T10:00:00Z""^^xsd:dateTime ; ex:title ""A"" .
                ex:b a ex:Event ; ex:date ""2026-01-03T10:00:00Z""^^xsd:dateTime ; ex:title ""B"" .
                ex:c a ex:Event ; ex:date ""2026-01-04T10:00:00Z""^^xsd:dateTime ; ex:title ""C"" .");

            CollectionAssert.AreEqual(new[] { "a", "c", "b" }, Names(PageThrough(NewView(descending: true), 1)), "latest first");
            CollectionAssert.AreEqual(new[] { "a", "b", "c" }, Names(PageThrough(NewView(descending: false), 1)), "earliest first");
        }

        /// <summary>
        /// Events with the same key are ordered by the text of their IRIs, code point by code point, as the store
        /// holds that text: upper case before lower case. A page's cursor and view query use the IRI as the store
        /// spells it.
        /// </summary>
        /// <remarks>
        /// <para>
        /// dotNetRDF's result parsers give an IRI outside ASCII back percent-encoded, so on Fuseki, GraphDB and
        /// Oxigraph a binding of <c>Ämter</c> reads <c>%C3%84mter</c>, while the store sorts and compares
        /// <c>Ämter</c>. A cursor holding the parsed spelling repeated every page after it, since <c>%</c> comes
        /// before every letter, and a view query binding it found nothing. The page reads the text with
        /// <c>STR</c> instead. Two such IRIs with one key are what shows it: the first one's cursor must not let it
        /// through again.
        /// </para>
        /// <para>
        /// The in-memory store percent-encodes the IRI itself, in <c>STR</c> too, and finds the node under either
        /// spelling. So there <c>Ämter</c> comes first, and elsewhere after the ASCII names; what every store shares
        /// is that the order follows the text it holds.
        /// </para>
        /// </remarks>
        [Test]
        public virtual void EventsWithTheSameKeyAreOrderedByTheirIri()
        {
            Seed(Prefixes + @"
                <http://example.org/keyset/beta> a ex:Event ; ex:date 1 ; ex:title ""beta"" .
                <http://example.org/keyset/Ämter> a ex:Event ; ex:date 1 ; ex:title ""Ämter"" .
                <http://example.org/keyset/Zeta> a ex:Event ; ex:date 1 ; ex:title ""Zeta"" .
                <http://example.org/keyset/Ömega> a ex:Event ; ex:date 1 ; ex:title ""Ömega"" .
                <http://example.org/keyset/alpha> a ex:Event ; ex:date 1 ; ex:title ""alpha"" .");

            List<KeysetPage> pages = PageThrough(NewView(descending: true), 1);

            List<string> names = Names(pages).ToList();

            CollectionAssert.AllItemsAreUnique(names);
            Assert.AreEqual(5, names.Count, string.Join(", ", names));
            CollectionAssert.AreEqual(names.OrderBy(n => n, StringComparer.Ordinal), names);
            CollectionAssert.IsSubsetOf(new[] { "Zeta", "alpha", "beta" }, names);

            CollectionAssert.AreEqual(
                new[] { 1, 1, 1, 1, 1 },
                pages.Select(p => p.GetStatements().Count()),
                "each page's view query found its node");
        }

        /// <summary>
        /// Keys equal in value but written as different terms are placed by their text and then their datatype, in
        /// both directions, on every store.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Jena orders such keys by their text and then their datatype before it reaches the next condition, while
        /// the other stores take them for equal. When the next condition was the IRI, Fuseki's pages lost nodes: the
        /// cursor's position and the order the pages were cut from disagreed.
        /// </para>
        /// <para>
        /// The expected order is worked out from the keys as the store holds them, because stores differ in that:
        /// Oxigraph keeps <c>"7"^^xsd:int</c> as <c>"7"^^xsd:integer</c> and <c>"7.0"^^xsd:decimal</c> as
        /// <c>"7"</c>, so two of these keys are one term there and their IRIs decide.
        /// </para>
        /// </remarks>
        [Test]
        public virtual void KeysEqualInValueArePlacedByTheirTerm()
        {
            var cases = new Dictionary<string, string[]>
            {
                ["numbers"] = new[]
                {
                    "\"7.0\"^^xsd:decimal", "\"8\"^^xsd:integer", "\"7\"^^xsd:integer", "\"7\"^^xsd:int",
                    "\"6\"^^xsd:int", "\"7.0E0\"^^xsd:double"
                },
                ["one instant in several zones"] = new[]
                {
                    "\"2026-01-01T11:00:00+01:00\"^^xsd:dateTime", "\"2026-01-01T12:00:00Z\"^^xsd:dateTime",
                    "\"2026-01-01T10:00:00Z\"^^xsd:dateTime", "\"2026-01-01T05:00:00-05:00\"^^xsd:dateTime"
                }
            };

            foreach (KeyValuePair<string, string[]> keys in cases)
            {
                Model1.Clear();

                var turtle = new StringBuilder(Prefixes);

                for (int i = 0; i < keys.Value.Length; i++)
                {
                    turtle.Append($"ex:n{i} a ex:Event ; ex:date {keys.Value[i]} ; ex:title \"N{i}\" .\n");
                }

                Seed(turtle.ToString());

                var stored = Enumerable.Range(0, keys.Value.Length)
                    .Select(i => (Name: "n" + i, Key: (TypedLiteral)StoredKey(new UriRef(Ex + "n" + i))))
                    .ToList();

                foreach (bool descending in new[] { true, false })
                {
                    int sign = descending ? -1 : 1;

                    List<string> expected = stored
                        .OrderBy(n => n, Comparer<(string Name, TypedLiteral Key)>.Create((x, y) =>
                        {
                            int c = sign * ValueOf(x.Key).CompareTo(ValueOf(y.Key));
                            c = c != 0 ? c : sign * string.CompareOrdinal(x.Key.Value, y.Key.Value);
                            c = c != 0 ? c : sign * string.CompareOrdinal(x.Key.Datatype.OriginalString, y.Key.Datatype.OriginalString);
                            return c != 0 ? c : string.CompareOrdinal(Ex + x.Name, Ex + y.Name);
                        }))
                        .Select(n => n.Name)
                        .ToList();

                    List<string> actual = Names(PageThrough(NewView(descending), 1)).ToList();

                    CollectionAssert.AreEqual(expected, actual,
                        $"{keys.Key}, {(descending ? "descending" : "ascending")}, stored as "
                        + string.Join(", ", stored.Select(n => n.Name + "=" + n.Key.Value + "^^" + n.Key.Datatype.Fragment)));
                }
            }
        }

        /// <summary>
        /// A key no page can be cut after is refused on the first page, naming its datatype, before a client holds a
        /// cursor.
        /// </summary>
        /// <remarks>
        /// Measured before the refusal: with these keys the pages after the first lost their nodes, on every store
        /// for some datatypes and on one for others, and Virtuoso paging ascending repeated one node forever.
        /// </remarks>
        [Test]
        public virtual void AKeyNoPageCanBeCutAfterIsRefused()
        {
            var cases = new Dictionary<string, (string a, string b)>
            {
                ["http://www.w3.org/2001/XMLSchema#gYear"] = ("\"2019\"^^xsd:gYear", "\"2021\"^^xsd:gYear"),
                ["http://www.w3.org/2001/XMLSchema#anyURI"] = ("\"http://a\"^^xsd:anyURI", "\"http://b\"^^xsd:anyURI"),
                ["http://www.w3.org/2001/XMLSchema#boolean"] = ("false", "true"),
                ["http://example.org/keyset/dt"] = ("\"a\"^^ex:dt", "\"b\"^^ex:dt")
            };

            foreach (KeyValuePair<string, (string a, string b)> keys in cases)
            {
                Model1.Clear();

                Seed(Prefixes +
                    $"ex:a a ex:Event ; ex:date {keys.Value.a} ; ex:title \"A\" .\n" +
                    $"ex:b a ex:Event ; ex:date {keys.Value.b} ; ex:title \"B\" .");

                foreach (bool descending in new[] { true, false })
                {
                    var e = Assert.Throws<NotSupportedException>(() => Model1.GetPage(NewView(descending), 5), keys.Key);

                    StringAssert.Contains(keys.Key, e.Message);
                }
            }
        }

        /// <summary>
        /// A key whose datatype a page can be cut after, but whose text compares with nothing, is refused, naming the
        /// node.
        /// </summary>
        /// <remarks>
        /// NaN equals no value, itself included, and text its datatype does not allow makes a comparison an error. A
        /// cursor holding either key matched no node, so the page after it came back empty and the view ended there;
        /// a node holding one after the cursor was skipped on every page.
        /// </remarks>
        [Test]
        public virtual void AKeyThatComparesWithNothingIsRefused()
        {
            foreach ((string a, string b, string c) in new[]
            {
                ("\"1.0E0\"^^xsd:double", "\"NaN\"^^xsd:double", "\"3.0E0\"^^xsd:double"),
                ("\"1\"^^xsd:int", "\"abc\"^^xsd:int", "\"3\"^^xsd:int")
            })
            {
                Model1.Clear();

                Seed(Prefixes +
                    $"ex:a a ex:Event ; ex:date {a} ; ex:title \"A\" .\n" +
                    $"ex:b a ex:Event ; ex:date {b} ; ex:title \"B\" .\n" +
                    $"ex:c a ex:Event ; ex:date {c} ; ex:title \"C\" .");

                foreach (bool descending in new[] { true, false })
                {
                    var e = Assert.Throws<NotSupportedException>(() => Model1.GetPage(NewView(descending), 5), b);

                    StringAssert.Contains("<http://example.org/keyset/b>", e.Message, b);
                }
            }
        }

        /// <summary>
        /// A view written without the optional <c>WHERE</c> keywords is paged.
        /// </summary>
        /// <remarks>
        /// The model's dataset clause used to go in front of the first outer group, which in such a CONSTRUCT is its
        /// template, so every page with nodes sent a query no store could parse.
        /// </remarks>
        [Test]
        public virtual void AViewWrittenWithoutTheWhereKeywordIsPaged()
        {
            Seed(Events);

            var view = new KeysetView(
                new SparqlQuery("SELECT ?e ?date { ?e a <http://example.org/keyset/Event> ; <http://example.org/keyset/date> ?date }"),
                new SparqlQuery("CONSTRUCT { ?e <http://example.org/keyset/title> ?t } { ?e <http://example.org/keyset/title> ?t }"),
                descending: true);

            KeysetPage page = Model1.GetPage(view, 3);

            CollectionAssert.AreEqual(new[] { "e7", "e6", "e4" }, Names(page));
            Assert.AreEqual(3, page.GetStatements().Count());
        }

        /// <summary>
        /// Keys that cannot be compared with each other repeat no node, and paging ends.
        /// </summary>
        /// <remarks>
        /// <para>
        /// SPARQL cannot compare a string with a number: the comparison is an error, which a filter takes for false,
        /// so after a number the string is missing. After a string, every key is compared as text, because Virtuoso
        /// compares a string key only that way, so the numbers can follow it.
        /// </para>
        /// <para>
        /// Which happens depends on where the store sorts the string among the numbers. Measured: the in-memory
        /// store and Fuseki sort it after the numbers and leave it out; GraphDB, Oxigraph and Virtuoso sort it before
        /// them and show all three.
        /// </para>
        /// </remarks>
        [Test]
        public virtual void KeysThatCannotBeComparedRepeatNoNode()
        {
            Seed(Prefixes + @"
                ex:a a ex:Event ; ex:date 1 ; ex:title ""A"" .
                ex:b a ex:Event ; ex:date 2 ; ex:title ""B"" .
                ex:c a ex:Event ; ex:date ""x"" ; ex:title ""C"" .");

            List<string> names = Names(PageThrough(NewView(descending: true), 1)).ToList();

            CollectionAssert.AllItemsAreUnique(names);
            CollectionAssert.IsSubsetOf(names, new[] { "a", "b", "c" });
            CollectionAssert.IsSubsetOf(new[] { "b", "a" }, names, string.Join(", ", names));
        }

        /// <summary>
        /// A key from a cursor is written as a literal, whatever it holds: each value of the hostile corpus is a
        /// key, and the page is read without anything escaping into the query (ADR-0052).
        /// </summary>
        [Test]
        public virtual void AKeyFromACursorIsWrittenAsALiteral()
        {
            Seed(Events);

            var view = new KeysetView(
                new SparqlQuery("PREFIX ex: <http://example.org/keyset/> SELECT ?e ?title WHERE { ?e a ex:Event ; ex:title ?title }"),
                new SparqlQuery(View), true);

            foreach (string value in HostileLiterals.Values(Model2.Uri))
            {
                // Through the token, as a client would send it.
                KeysetCursor cursor = KeysetCursor.Parse(new KeysetCursor(value, new UriRef(Ex + "e1"), true).ToString());

                Assert.DoesNotThrow(() => Model1.GetPage(view, 2, cursor), value);
            }

            HostileLiterals.AssertNothingEscaped(Store, Model1, Model2);
        }

        /// <summary>
        /// A materialized layered view is paged from its effective triples: an event staged for removal is not on a
        /// page, and one staged as an addition is.
        /// </summary>
        [Test]
        public virtual void AMaterializedLayeredViewIsPaged()
        {
            Seed(Events);

            IModel additions = Clean("keyset-additions");
            IModel removals = Clean("keyset-removals");
            IModel effective = Clean("keyset-effective");

            try
            {
                additions.Read(Prefixes + @"ex:e8 a ex:Event ; ex:date ""2026-01-07T10:00:00Z""^^xsd:dateTime ; ex:title ""Event 8"" .",
                    RdfSerializationFormat.Turtle, true);
                removals.Read(Prefixes + @"ex:e7 a ex:Event .", RdfSerializationFormat.Turtle, true);

                ILayeredModel layered = Store.CreateLayeredModel(Model1, additions, removals, effective);

                CollectionAssert.AreEqual(new[] { "e8", "e6", "e4", "e5", "e3", "e2", "e1" }, Names(PageThrough(NewView(descending: true), 3, layered)));
            }
            finally
            {
                additions.Clear();
                removals.Clear();
                effective.Clear();
            }
        }

        /// <summary>
        /// A page is written in the format asked for, and reads back as the page's triples.
        /// </summary>
        [Test]
        public virtual void APageIsWrittenInTheFormatAskedFor()
        {
            Seed(Events);

            KeysetPage page = Model1.GetPage(NewView(descending: true), 2);

            foreach (RdfSerializationFormat format in new[] { RdfSerializationFormat.Turtle, RdfSerializationFormat.NTriples })
            {
                Model2.Clear();

                using (var stream = new MemoryStream())
                {
                    page.Write(stream, format, leaveOpen: true);

                    Model2.Read(Encoding.UTF8.GetString(stream.ToArray()), format, false);
                }

                IEnumerable<Statement> read = Model2
                    .ExecuteQuery(new SparqlQuery("CONSTRUCT { ?s ?p ?o } WHERE { ?s ?p ?o }"))
                    .GetStatements();

                CollectionAssert.AreEquivalent(
                    page.GetStatements().Select(t => t.ToString()),
                    read.Select(t => t.ToString()),
                    format.ToString());
            }
        }

        /// <summary>
        /// A page is written as JSON-LD compacted against a context (ADR-0058).
        /// </summary>
        [Test]
        public virtual void APageIsWrittenAsCompactedJsonLd()
        {
            Seed(Events);

            KeysetPage page = Model1.GetPage(NewView(descending: true), 2);

            using (var stream = new MemoryStream())
            {
                page.Write(stream, RdfSerializationFormat.JsonLd, new JsonLdWriteOptions { Context = "{ \"@vocab\": \"" + Ex + "\" }" }, leaveOpen: true);

                JObject document = JObject.Parse(Encoding.UTF8.GetString(stream.ToArray()));

                CollectionAssert.AreEqual(
                    new[] { Ex + "e6:Event 6", Ex + "e7:Event 7" },
                    document["@graph"].Select(n => (string)n["@id"] + ":" + (string)n["title"]));
            }
        }

        #endregion

        #region Helpers

        private void Seed(string turtle)
        {
            // Added rather than replaced: a replace through Fuseki's connector percent-encodes IRIs outside ASCII.
            Model1.Read(turtle, RdfSerializationFormat.Turtle, true);
        }

        private IModel Clean(string name)
        {
            IModel model = Store.GetModel(BaseUri.GetUriRef(name));

            if (!model.IsEmpty)
            {
                model.Clear();
            }

            return model;
        }

        private static KeysetView NewView(bool descending)
        {
            return new KeysetView(new SparqlQuery(Focus), new SparqlQuery(View), descending);
        }

        /// <summary>
        /// Reads every page, passing each cursor through its token as a client would.
        /// </summary>
        private List<KeysetPage> PageThrough(KeysetView view, int size, IModel model = null)
        {
            var pages = new List<KeysetPage>();

            KeysetCursor cursor = null;

            do
            {
                KeysetPage page = (model ?? Model1).GetPage(view, size, cursor);

                pages.Add(page);

                cursor = page.Next == null ? null : KeysetCursor.Parse(page.Next.ToString());

                Assert.Less(pages.Count, 100, "paging does not end");
            }
            while (cursor != null);

            return pages;
        }

        private static IEnumerable<string> Names(IEnumerable<KeysetPage> pages)
        {
            return pages.SelectMany(Names).ToList();
        }

        private static IEnumerable<string> Names(KeysetPage page)
        {
            return page.Focus.Select(u => u.OriginalString.Substring(Ex.Length)).ToList();
        }

        /// <summary>
        /// A page read by offset, ordered as the keyset view orders.
        /// </summary>
        private IEnumerable<string> OffsetPage(int offset, int limit)
        {
            var query = new SparqlQuery(
                "PREFIX ex: <http://example.org/keyset/> SELECT ?e WHERE { ?e a ex:Event ; ex:date ?date } ORDER BY DESC(?date) STR(?e) OFFSET @offset LIMIT @limit")
                .Bind("@offset", offset)
                .Bind("@limit", limit);

            return Model1.GetBindings(query).Select(b => ((Uri)b["e"]).OriginalString.Substring(Ex.Length)).ToList();
        }

        /// <summary>
        /// The key a node holds, as the store gives it back.
        /// </summary>
        /// <summary>
        /// The value of a number or a dateTime, as a number: a dateTime as its instant in ticks.
        /// </summary>
        private static decimal ValueOf(TypedLiteral key)
        {
            return key.Datatype.OriginalString.EndsWith("#dateTime", StringComparison.Ordinal)
                ? DateTimeOffset.Parse(key.Value, System.Globalization.CultureInfo.InvariantCulture).UtcTicks
                : decimal.Parse(key.Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture);
        }

        private object StoredKey(UriRef focus)
        {
            var query = new SparqlQuery("PREFIX ex: <http://example.org/keyset/> SELECT ?date WHERE { @e ex:date ?date }").Bind("@e", focus);

            return Model1.ExecuteQuery(query).GetBindings(exactTerms: true).Single()["date"];
        }

        #endregion
    }
}
