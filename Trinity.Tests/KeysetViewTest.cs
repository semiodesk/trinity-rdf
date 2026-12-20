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
using System.Text;
using NUnit.Framework;
using Semiodesk.Trinity.Tests.Store;

namespace Semiodesk.Trinity.Tests
{
    /// <summary>
    /// What a keyset view checks before it sends a query, and the queries it sends (ADR-0059).
    /// <c>KeysetPageTest</c> pages through each store.
    /// </summary>
    [TestFixture]
    public class KeysetViewTest
    {
        #region Members

        private const string Ex = "http://example.org/keyset/";

        private const string Xsd = "http://www.w3.org/2001/XMLSchema#";

        private const string DateTime = Xsd + "dateTime";

        private const string Focus = "PREFIX ex: <http://example.org/keyset/> SELECT ?e ?date WHERE { ?e a ex:Event ; ex:date ?date }";

        private const string View = "PREFIX ex: <http://example.org/keyset/> CONSTRUCT { ?e ex:title ?t } WHERE { ?e ex:title ?t }";

        private CapturingStore _store;

        private IModel _model;

        #endregion

        #region Setup

        [SetUp]
        public void SetUp()
        {
            _store = new CapturingStore(StoreFactory.CreateStore("provider=dotnetrdf"));
            _model = new Model(_store, new UriRef(Ex + "model"));

            _model.Read(@"
                @prefix ex: <http://example.org/keyset/> .
                @prefix xsd: <http://www.w3.org/2001/XMLSchema#> .
                ex:e1 a ex:Event ; ex:project ex:p1 ; ex:date ""2026-01-01T10:00:00Z""^^xsd:dateTime ; ex:title ""One"" .
                ex:e2 a ex:Event ; ex:project ex:p1 ; ex:date ""2026-01-02T10:00:00Z""^^xsd:dateTime ; ex:title ""Two"" .
                ex:e3 a ex:Event ; ex:project ex:p2 ; ex:date ""2026-01-03T10:00:00Z""^^xsd:dateTime ; ex:title ""Three"" .",
                RdfSerializationFormat.Turtle, false);

            _store.Queries.Clear();
        }

        [TearDown]
        public void TearDown()
        {
            _store.Dispose();
        }

        #endregion

        #region Cursor

        /// <summary>
        /// A cursor read from its token is the cursor that wrote it.
        /// </summary>
        [Test]
        public void ACursorIsReadBackFromItsToken()
        {
            foreach (KeysetCursor cursor in new[]
            {
                new KeysetCursor(new TypedLiteral("2026-01-04T10:00:00Z", new Uri(DateTime)), new UriRef(Ex + "e4"), true),
                new KeysetCursor("plain \"text\"\nwith a line break, é 日本語 \U0001F600", new UriRef(Ex + "Ämter#x"), false),
                new KeysetCursor("", new UriRef("urn:uuid:5b1d1f3e-0000-4000-8000-000000000000"), true)
            })
            {
                string token = cursor.ToString();

                StringAssert.IsMatch("^k1\\.[A-Za-z0-9_-]+$", token);

                KeysetCursor read = KeysetCursor.Parse(token);

                Assert.AreEqual(cursor.Key, read.Key);
                Assert.AreEqual(cursor.Focus.OriginalString, read.Focus.OriginalString);
                Assert.AreEqual(cursor.Descending, read.Descending);
                Assert.AreEqual(token, read.ToString());
            }
        }

        /// <summary>
        /// A token that is not one a cursor writes is refused with a <see cref="FormatException"/>, including one
        /// that is well formed but names something SPARQL cannot hold.
        /// </summary>
        [Test]
        public void ATokenACursorDidNotWriteIsRefused()
        {
            string Token(string payload) => "k1." + Base64Url(Encoding.UTF8.GetBytes(payload));

            string valid = Token("d\n" + Ex + "e1\n\nkey");

            Assert.IsTrue(KeysetCursor.TryParse(valid, out _), "the valid token the others are made from");

            var tokens = new Dictionary<string, string>
            {
                ["empty"] = "",
                ["no version"] = valid.Substring(3),
                ["another version"] = "k2." + valid.Substring(3),
                ["only the version"] = "k1.",
                ["standard base64"] = "k1." + Convert.ToBase64String(Encoding.UTF8.GetBytes("d\n" + Ex + "e1\n\nkey?>")),
                ["white space"] = valid.Insert(6, " "),
                ["a line break"] = valid.Insert(6, "\n"),
                ["padding"] = valid + "=",
                // Base64 never leaves one character over: four characters make three bytes.
                ["an impossible length"] = valid + new string('A', (5 - (valid.Length - 3) % 4) % 4),
                ["unused bits set"] = "k1.YR",
                ["not UTF-8"] = "k1." + Base64Url(new byte[] { 0x64, 0x0A, 0xFF, 0xFE }),
                ["too few parts"] = Token("d\n" + Ex + "e1"),
                ["another direction"] = Token("x\n" + Ex + "e1\n\nkey"),
                ["a relative focus"] = Token("d\ne1\n\nkey"),
                ["a blank focus"] = Token("d\n_:b1\n\nkey"),
                ["a focus with >"] = Token("d\nhttp://example.org/a>b\n\nkey"),
                ["a focus ending the query"] = Token("d\nhttp://example.org/a> } ; DROP ALL ; <x\n\nkey"),
                ["a focus with a space"] = Token("d\nhttp://example.org/a b\n\nkey"),
                ["a datatype with >"] = Token("d\n" + Ex + "e1\nhttp://example.org/dt>\nkey"),
                ["a relative datatype"] = Token("d\n" + Ex + "e1\ninteger\n7")
            };

            foreach (KeyValuePair<string, string> token in tokens)
            {
                Assert.Throws<FormatException>(() => KeysetCursor.Parse(token.Value), token.Key);
                Assert.IsFalse(KeysetCursor.TryParse(token.Value, out KeysetCursor cursor), token.Key);
                Assert.IsNull(cursor, token.Key);
            }

            Assert.Throws<ArgumentNullException>(() => KeysetCursor.Parse(null));
            Assert.IsFalse(KeysetCursor.TryParse(null, out _));
        }

        #endregion

        #region View

        /// <summary>
        /// A focus or view query a page cannot be built from is refused when the view is made, naming the query.
        /// </summary>
        [Test]
        public void AQueryAPageCannotBeBuiltFromIsRefused()
        {
            var focus = new Dictionary<string, string>
            {
                ["a CONSTRUCT"] = "CONSTRUCT { ?e ?p ?o } WHERE { ?e ?p ?o }",
                ["SELECT *"] = "SELECT * WHERE { ?e <http://example.org/keyset/date> ?date }",
                ["one variable"] = "SELECT ?e WHERE { ?e <http://example.org/keyset/date> ?date }",
                ["three variables"] = "SELECT ?e ?date ?t WHERE { ?e <http://example.org/keyset/date> ?date ; <http://example.org/keyset/title> ?t }",
                ["an expression"] = "SELECT ?e (MAX(?d) AS ?date) WHERE { ?e <http://example.org/keyset/date> ?d } GROUP BY ?e",
                ["an expression without GROUP BY"] = "SELECT ?e (STR(?d) AS ?date) WHERE { ?e <http://example.org/keyset/date> ?d }",
                ["a constant as the key"] = "SELECT ?e (1 AS ?date) WHERE { ?e a <http://example.org/keyset/Event> }",
                ["the focus node as the key"] = "SELECT ?e (?e AS ?date) WHERE { ?e a <http://example.org/keyset/Event> }",
                ["a key the pattern does not bind"] = "SELECT ?e ?date WHERE { ?e a <http://example.org/keyset/Event> }",
                ["a focus node the pattern does not bind"] = "SELECT ?x ?date WHERE { ?e <http://example.org/keyset/date> ?date }",
                ["ORDER BY"] = Focus + " ORDER BY ?date",
                ["LIMIT"] = Focus + " LIMIT 10",
                ["OFFSET"] = Focus + " OFFSET 10",
                ["GROUP BY"] = Focus + " GROUP BY ?e ?date",
                ["VALUES"] = Focus + " VALUES ?e { <http://example.org/keyset/e1> }",
                ["FROM"] = "SELECT ?e ?date FROM <http://example.org/keyset/model> WHERE { ?e <http://example.org/keyset/date> ?date }",
                ["FROM NAMED"] = "SELECT ?e ?date FROM NAMED <http://example.org/keyset/model> WHERE { ?e <http://example.org/keyset/date> ?date }"
            };

            foreach (KeyValuePair<string, string> query in focus)
            {
                var e = Assert.Throws<ArgumentException>(() => new KeysetView(new SparqlQuery(query.Value), new SparqlQuery(View), true), query.Key);

                Assert.AreEqual("focus", e.ParamName, query.Key);
            }

            var view = new Dictionary<string, string>
            {
                ["a SELECT"] = "SELECT ?e ?t WHERE { ?e <http://example.org/keyset/title> ?t }",
                ["the short form"] = "CONSTRUCT WHERE { ?e <http://example.org/keyset/title> ?t }",
                ["no focus variable"] = "CONSTRUCT { ?s ?p ?o } WHERE { ?s ?p ?o }",
                ["the focus variable in the template only"] = "CONSTRUCT { ?e ?p ?o } WHERE { ?s ?p ?o }",
                ["LIMIT"] = View + " LIMIT 10",
                ["FROM"] = "CONSTRUCT { ?e ?p ?o } FROM <http://example.org/keyset/model> WHERE { ?e ?p ?o }"
            };

            foreach (KeyValuePair<string, string> query in view)
            {
                var e = Assert.Throws<ArgumentException>(() => new KeysetView(new SparqlQuery(Focus), new SparqlQuery(query.Value), true), query.Key);

                Assert.AreEqual("view", e.ParamName, query.Key);
            }

            Assert.DoesNotThrow(() => new KeysetView(
                new SparqlQuery("SELECT $e ?date { $e <http://example.org/keyset/date> ?date }"),
                new SparqlQuery("CONSTRUCT { ?e ?p ?o } { ?e ?p ?o }"), true), "WHERE and the ? are optional");

            Assert.IsEmpty(_store.Queries);
        }

        /// <summary>
        /// A page size out of range, a cursor for the other direction and a layered model that is not materialized
        /// are refused before any query is sent.
        /// </summary>
        [Test]
        public void AnUnusablePageRequestIsRefusedBeforeAnyQuery()
        {
            var view = new KeysetView(new SparqlQuery(Focus), new SparqlQuery(View), true);

            Assert.Throws<ArgumentOutOfRangeException>(() => _model.GetPage(view, 0));
            Assert.Throws<ArgumentOutOfRangeException>(() => _model.GetPage(view, KeysetView.MaxPageSize + 1));
            Assert.Throws<ArgumentException>(() => _model.GetPage(view, 10, new KeysetCursor("x", new UriRef(Ex + "e1"), false)));

            var year = new KeysetCursor(new TypedLiteral("2026", new Uri("http://www.w3.org/2001/XMLSchema#gYear")), new UriRef(Ex + "e1"), true);
            var e = Assert.Throws<ArgumentException>(() => _model.GetPage(view, 10, year));

            Assert.AreEqual("after", e.ParamName);
            StringAssert.Contains("http://www.w3.org/2001/XMLSchema#gYear", e.Message);

            // A datatype a page can be cut after, but text that compares with nothing: NaN equals no value, itself
            // included, and text its datatype does not allow makes every comparison an error.
            foreach ((string text, string datatype) in new[]
            {
                ("NaN", "double"), ("NaN", "float"), ("abc", "int"), ("300", "byte"), ("1.5", "integer"),
                ("0", "positiveInteger"), ("1", "negativeInteger"), ("-1", "nonNegativeInteger"), ("1", "nonPositiveInteger"),
                ("1e3", "decimal"), ("2026-13-01", "date"), ("noon", "dateTime")
            })
            {
                var cursor = new KeysetCursor(new TypedLiteral(text, new Uri(Xsd + datatype)), new UriRef(Ex + "e1"), true);

                e = Assert.Throws<ArgumentException>(() => _model.GetPage(view, 10, cursor), $"{text} as xsd:{datatype}");

                Assert.AreEqual("after", e.ParamName);
                StringAssert.Contains($"\"{text}\"", e.Message);
            }

            Assert.Throws<ArgumentNullException>(() => _model.GetPage(null, 10));
            Assert.Throws<ArgumentNullException>(() => ((IModel)null).GetPage(view, 10));

            ILayeredModel layered = _store.CreateLayeredModel(_model.Uri, new Uri(Ex + "additions"), new Uri(Ex + "removals"));

            Assert.Throws<NotSupportedException>(() => layered.GetPage(view, 10));

            Assert.IsEmpty(_store.Queries);
        }

        /// <summary>
        /// A key is accepted whatever value its datatype allows, including integers and decimals larger than any
        /// .NET number type, and infinity, which compares with every number.
        /// </summary>
        [Test]
        public void AKeyIsAcceptedWhateverValueItsDatatypeAllows()
        {
            var view = new KeysetView(new SparqlQuery(Focus), new SparqlQuery(View), true);

            foreach ((string text, string datatype) in new[]
            {
                ("INF", "double"), ("-INF", "float"), ("1.0E0", "double"),
                ("123456789012345678901234567890", "integer"), ("+7", "integer"), ("-123456789012345678901234567890", "negativeInteger"),
                ("123456789012345678901234567890", "nonNegativeInteger"), ("1", "positiveInteger"), ("0", "nonPositiveInteger"),
                ("123456789012345678901234567890.5", "decimal"), ("-.5", "decimal"), ("7.", "decimal"),
                ("255", "unsignedByte"), ("-128", "byte"), ("2026-01-01", "date"), ("2026-01-01T10:00:00Z", "dateTime"),
                ("", "string")
            })
            {
                var cursor = new KeysetCursor(new TypedLiteral(text, new Uri(Xsd + datatype)), new UriRef(Ex + "e1"), true);

                Assert.DoesNotThrow(() => _model.GetPage(view, 10, cursor), $"{text} as xsd:{datatype}");
            }
        }

        /// <summary>
        /// A query that has been run is refused rather than copied with the model's graphs, which running it added
        /// as FROM clauses, and a parameter without a value is refused as an argument.
        /// </summary>
        [Test]
        public void AQueryThatWasRunOrLacksAValueIsRefused()
        {
            var ran = new SparqlQuery(Focus);

            _model.ExecuteQuery(ran).GetBindings().ToList();

            var e = Assert.Throws<ArgumentException>(() => new KeysetView(ran, new SparqlQuery(View), true));

            Assert.AreEqual("focus", e.ParamName);
            StringAssert.Contains("has been run against a model", e.Message);

            var unbound = new SparqlQuery("SELECT ?e ?date WHERE { ?e <http://example.org/keyset/project> @p ; <http://example.org/keyset/date> ?date }");

            e = Assert.Throws<ArgumentException>(() => new KeysetView(unbound, new SparqlQuery(View), true));

            Assert.AreEqual("focus", e.ParamName);
            StringAssert.Contains("@p", e.Message);

            e = Assert.Throws<ArgumentException>(() => new KeysetView(new SparqlQuery(Focus), new SparqlQuery("PREFIX ex: <http://example.org/keyset/> CONSTRUCT { ?e ex:title ?t } WHERE { ?e ex:title ?t FILTER(?t != @t) }"), true));

            Assert.AreEqual("view", e.ParamName);
        }

        /// <summary>
        /// The page query is the focus query's pattern, grouped by focus node and filtered after the cursor, and
        /// the view query binds the page's nodes with <c>VALUES</c>.
        /// </summary>
        /// <remarks>
        /// The text is pinned because each part of it is load-bearing: <c>MAX</c> for a descending view, the
        /// filters a SPARQL comparison failure cannot slip through, the key's text and datatype and then the IRI's
        /// text as the tie-breakers, in the same order in the condition and in the <c>ORDER BY</c>, one level with nothing but aggregates after <c>GROUP BY</c>, which is the one
        /// shape Virtuoso answers correctly, the cursor's IRI as <c>STR(&lt;iri&gt;)</c>, which Virtuoso compares
        /// correctly beyond ASCII, and one row more than the page.
        /// </remarks>
        [Test]
        public void ThePageQueryIsTheFocusPatternFilteredAfterTheCursor()
        {
            var focus = new SparqlQuery("PREFIX ex: <http://example.org/keyset/> SELECT ?e ?date WHERE { ?e ex:project @p ; ex:date ?date }")
                .Bind("@p", new UriRef(Ex + "p1"));

            var view = new KeysetView(focus, new SparqlQuery(View), true);

            var cursor = new KeysetCursor(new TypedLiteral("2026-01-04T10:00:00Z", new Uri(DateTime)), new UriRef(Ex + "e4"), true);

            string key = "\"2026-01-04T10:00:00Z\"^^<" + DateTime + ">";
            string text = "\"2026-01-04T10:00:00Z\"";
            string type = "\"" + DateTime + "\"";

            string expected =
                "prefix ex: <http://example.org/keyset/> " +
                "SELECT (MAX(?date) AS ?keysetKey) (MIN(STR(?e)) AS ?keysetIri) " +
                "WHERE { ?e ex:project <http://example.org/keyset/p1> ; ex:date ?date FILTER(isIRI(?e) && LANG(?date) = \"\") } " +
                "GROUP BY ?e " +
                "HAVING (MAX(?date) < " + key + " || (MAX(?date) = " + key + " && (" +
                "STR(MAX(?date)) < " + text + " || (STR(MAX(?date)) = " + text + " && (" +
                "STR(DATATYPE(MAX(?date))) < " + type + " || (STR(DATATYPE(MAX(?date))) = " + type + " && " +
                "MIN(STR(?e)) > STR(<http://example.org/keyset/e4>))))))) " +
                "ORDER BY DESC(?keysetKey) DESC(STR(MAX(?date))) DESC(STR(DATATYPE(MAX(?date)))) ?keysetIri LIMIT 3";

            Assert.AreEqual(expected, view.GetPageQuery(2, cursor));

            KeysetPage page = _model.GetPage(view, 1);

            Assert.AreEqual(2, _store.Queries.Count);
            StringAssert.Contains("LIMIT 2", _store.Queries[0]);
            StringAssert.Contains("VALUES ?e { <http://example.org/keyset/e2> }", _store.Queries[1]);

            CollectionAssert.AreEqual(new[] { Ex + "e2" }, page.Focus.Select(u => u.OriginalString));
            Assert.AreEqual(Ex + "e2", page.Next.Focus.OriginalString);
        }

        /// <summary>
        /// A string key is compared as the text of the aggregate, and written as a plain literal whether the store gave
        /// it as a string or as an <c>xsd:string</c>. Any other key is compared as a value.
        /// </summary>
        /// <remarks>
        /// Virtuoso finds no string <c>MAX</c> or <c>MIN</c> less than, greater than or equal to any literal, but
        /// compares its <c>STR</c> correctly. <c>STR</c> of a number would compare its text, and 10 would come before
        /// 7, so it is used for text only.
        /// </remarks>
        [TestCase("Ömega", "STR(MIN(?date)) > \"Ömega\"")]
        [TestCase("xsd:string", "STR(MIN(?date)) > \"Ömega\"")]
        [TestCase("xsd:integer", "MIN(?date) > \"10\"^^<http://www.w3.org/2001/XMLSchema#integer>")]
        public void AStringKeyIsComparedAsTheTextOfTheAggregate(string key, string comparison)
        {
            object value = key == "xsd:integer"
                ? new TypedLiteral("10", new Uri("http://www.w3.org/2001/XMLSchema#integer"))
                : key == "xsd:string"
                    ? new TypedLiteral("Ömega", new Uri("http://www.w3.org/2001/XMLSchema#string"))
                    : (object)"Ömega";

            var view = new KeysetView(new SparqlQuery(Focus), new SparqlQuery(View), false);

            string query = view.GetPageQuery(2, new KeysetCursor(value, new UriRef(Ex + "e4"), false));

            StringAssert.Contains("HAVING (" + comparison + " || (" + comparison.Replace(" > ", " = ") + " && ", query);
        }

        /// <summary>
        /// A focus query using the variable the page orders by gets another one, and an empty page sends no view
        /// query.
        /// </summary>
        [Test]
        public void TheOrderVariableIsNotOneOfTheFocusQuery()
        {
            var view = new KeysetView(
                new SparqlQuery("SELECT ?keysetKey ?keysetKey1 WHERE { ?keysetKey <http://example.org/keyset/date> ?keysetKey1 }"),
                new SparqlQuery("CONSTRUCT { ?keysetKey ?p ?o } WHERE { ?keysetKey ?p ?o }"), false);

            StringAssert.Contains("AS ?keysetKey2", view.GetPageQuery(1, null));

            KeysetPage page = new Model(_store, new UriRef(Ex + "empty")).GetPage(view, 10);

            Assert.IsEmpty(page.Focus);
            Assert.IsNull(page.Next);
            Assert.IsEmpty(page.GetStatements());
            Assert.AreEqual(1, _store.Queries.Count, "no view query for an empty page");
        }

        #endregion

        #region Helpers

        private static string Base64Url(byte[] bytes)
        {
            return Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        }

        #endregion
    }
}
