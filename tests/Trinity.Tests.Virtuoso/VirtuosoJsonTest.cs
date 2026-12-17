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
using NUnit.Framework;
using Semiodesk.Trinity.Store.Virtuoso;

namespace Semiodesk.Trinity.Tests.Virtuoso
{
    /// <summary>
    /// Reads JSON as Virtuoso 7.2 writes it, without a server.
    /// </summary>
    /// <remarks>
    /// The texts are copied from its answers. <c>VirtuosoExactTermsTest</c> covers the rest against a server.
    /// </remarks>
    [TestFixture]
    public class VirtuosoJsonTest
    {
        #region Members

        private const string Xsd = "http://www.w3.org/2001/XMLSchema#";

        #endregion

        #region Methods

        /// <summary>
        /// A constructed graph holds numbers without quotes, and infinity as no JSON at all.
        /// </summary>
        [TestCase("1e+300", "double", "1E+300")]
        [TestCase("100000", "double", "100000")]
        [TestCase("inf", "double", "INF")]
        [TestCase("-inf", "double", "-INF")]
        [TestCase("nan", "double", "NaN")]
        [TestCase("0.1000000014901161", "float", "0.1")]
        [TestCase("123456789012345678901234567890.123456789", "decimal", "123456789012345678901234567890.123456789")]
        [TestCase("9223372036854775807", "integer", "9223372036854775807")]
        [TestCase("-5", "integer", "-5")]
        [TestCase("\"true\"", "boolean", "true")]
        [TestCase("\"2026\"", "gYear", "2026")]
        public void AConstructedValueKeepsItsText(string json, string datatype, string expected)
        {
            string text = "{\n  \"http://e/s\" : { \"http://e/p\" : [ { \"type\" : \"literal\", \"value\" : " + json
                + " , \"datatype\" : \"" + Xsd + datatype + "\" } ] }\n}\n";

            Assert.AreEqual(
                new Statement(new UriRef("http://e/s"), new UriRef("http://e/p"), new TypedLiteral(expected, new Uri(Xsd + datatype))),
                VirtuosoJson.ReadStatements(text).Single());
        }

        /// <summary>
        /// A selected boolean or number is written differently from a constructed one, and reads the same.
        /// </summary>
        [TestCase("1", "boolean", "true")]
        [TestCase("0", "boolean", "false")]
        [TestCase("0.10000000000000000555", "double", "0.1")]
        [TestCase("INF", "double", "INF")]
        [TestCase("0.10000000149011611938", "float", "0.1")]
        [TestCase("2026-09-21T10:15:00", "dateTime", "2026-09-21T10:15:00")]
        public void ASelectedValueKeepsItsText(string value, string datatype, string expected)
        {
            string text = "\n{ \"head\": { \"link\": [], \"vars\": [\"o\", \"u\"] },\n  \"results\": { \"distinct\": false, \"ordered\": true, \"bindings\": [\n"
                + "    { \"o\": { \"type\": \"typed-literal\", \"datatype\": \"" + Xsd + datatype + "\", \"value\": \"" + value + "\" }} ] } }";

            BindingSet row = VirtuosoJson.ReadBindings(text).Single();

            CollectionAssert.AreEqual(new[] { "o" }, row.Keys);
            Assert.AreEqual(new TypedLiteral(expected, new Uri(Xsd + datatype)), row["o"]);
        }

        /// <summary>
        /// A blank node has one identifier in both formats, the one that can be used in an update.
        /// </summary>
        [Test]
        public void ABlankNodeHasOneIdentifier()
        {
            Statement statement = VirtuosoJson.ReadStatements(
                "{ \"_:vb10003\" : { \"http://e/p\" : [ { \"type\" : \"bnode\", \"value\" : \"_:vb10004\" } ] } }").Single();

            var selected = (UriRef)VirtuosoJson.ReadBindings(
                "{ \"results\": { \"bindings\": [ { \"o\": { \"type\": \"bnode\", \"value\": \"nodeID://b10003\" }} ] } }").Single()["o"];

            Assert.AreEqual("nodeID://b10003", statement.Subject.OriginalString);
            Assert.IsTrue(statement.Subject.IsBlankId);
            Assert.AreEqual("nodeID://b10004", ((UriRef)statement.Object).OriginalString);
            Assert.AreEqual(selected, statement.Subject);
            Assert.IsTrue(selected.IsBlankId);
        }

        /// <summary>
        /// A subject or predicate that is listed twice keeps the triples of both.
        /// </summary>
        [Test]
        public void ARepeatedSubjectKeepsAllItsTriples()
        {
            const string a = "{ \"type\" : \"literal\", \"value\" : \"a\" }";
            const string b = "{ \"type\" : \"literal\", \"value\" : \"b\" , \"lang\" : \"de-at\" }";
            const string c = "{ \"type\" : \"uri\", \"value\" : \"http://e/c#d\" }";

            var statements = VirtuosoJson.ReadStatements(
                "{ \"http://e/s\" : { \"http://e/p\" : [ " + a + " , " + b + " ] , \"http://e/p\" : [ " + c + " ] } , \"http://e/s\" : { \"http://e/q\" : [ " + a + " ] } }");

            CollectionAssert.AreEqual(new[]
            {
                new Statement(new UriRef("http://e/s"), new UriRef("http://e/p"), "a"),
                new Statement(new UriRef("http://e/s"), new UriRef("http://e/p"), new LangString("b", "de-at")),
                new Statement(new UriRef("http://e/s"), new UriRef("http://e/p"), new UriRef("http://e/c#d")),
                new Statement(new UriRef("http://e/s"), new UriRef("http://e/q"), "a")
            }, statements);

            CollectionAssert.IsEmpty(VirtuosoJson.ReadStatements("{ }\n"));
        }

        #endregion
    }
}
