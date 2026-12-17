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
    /// Reads N-Triples as Virtuoso 7.2 writes it, without a server.
    /// </summary>
    /// <remarks>
    /// The texts are copied from its answers. <c>VirtuosoExactTermsTest</c> covers the rest against a server.
    /// </remarks>
    [TestFixture]
    public class VirtuosoNTriplesTest
    {
        #region Members

        private const string Xsd = "http://www.w3.org/2001/XMLSchema#";

        private const string Backslash = "\\";

        #endregion

        #region Methods

        /// <summary>
        /// A number is written with twenty digits, and reads as the shortest text that names the same one.
        /// </summary>
        [TestCase("0.30000000000000004441", "double", "0.30000000000000004")]
        [TestCase("1.7976931348623157081e+308", "double", "1.7976931348623157E+308")]
        [TestCase("INF", "double", "INF")]
        [TestCase("-INF", "double", "-INF")]
        [TestCase("NaN", "double", "NaN")]
        [TestCase("0.10000000149011611938", "float", "0.1")]
        [TestCase("123456789012345678901234567890.123456789", "decimal", "123456789012345678901234567890.123456789")]
        [TestCase("9223372036854775807", "integer", "9223372036854775807")]
        [TestCase("1", "boolean", "true")]
        [TestCase("10:15:00Z", "time", "10:15:00Z")]
        [TestCase("2026", "gYear", "2026")]
        public void ATypedLiteralKeepsItsText(string text, string datatype, string expected)
        {
            Assert.AreEqual(
                new Statement(new UriRef("http://e/s"), new UriRef("http://e/p"), new TypedLiteral(expected, new Uri(Xsd + datatype))),
                VirtuosoNTriples.Read("<http://e/s>\t<http://e/p>\t\"" + text + "\"^^<" + Xsd + datatype + "> .\n").Single());
        }

        /// <summary>
        /// Text is unescaped, and text that looks like the syntax is not taken for it.
        /// </summary>
        [Test]
        public void TextIsUnescaped()
        {
            string quoted = Backslash + "\"";

            AssertText("a \"b\"@de .", "a " + quoted + "b" + quoted + "@de .");
            AssertText("tab\tline\nreturn\rback\\slash", "tab" + Backslash + "tline" + Backslash + "nreturn" + Backslash + "rback" + Backslash + Backslash + "slash");
            AssertText(((char)1).ToString(), Backslash + "u0001");
            AssertText(char.ConvertFromUtf32(0x1F600), Backslash + "U0001F600");
            AssertText(char.ConvertFromUtf32(0x1F600), Backslash + "uD83D" + Backslash + "uDE00");
            AssertText("\\" + "u0001", Backslash + Backslash + "u0001");
            AssertText("", "");
        }

        private static void AssertText(string expected, string text)
        {
            Assert.AreEqual(expected, VirtuosoNTriples.Read("<http://e/s>\t<http://e/p>\t\"" + text + "\" .\n").Single().Object);
        }

        /// <summary>
        /// A blank node has the identifier that can be used in an update, the one a SELECT gives it.
        /// </summary>
        [Test]
        public void ABlankNodeHasOneIdentifier()
        {
            Statement statement = VirtuosoNTriples.Read("_:vb10003\t<http://e/p>\t_:vb10004 .\n").Single();

            var selected = (UriRef)VirtuosoJson.ReadBindings(
                "{ \"results\": { \"bindings\": [ { \"o\": { \"type\": \"bnode\", \"value\": \"nodeID://b10003\" }} ] } }").Single()["o"];

            Assert.AreEqual("nodeID://b10003", statement.Subject.OriginalString);
            Assert.IsTrue(statement.Subject.IsBlankId);
            Assert.AreEqual("nodeID://b10004", ((UriRef)statement.Object).OriginalString);
            Assert.AreEqual(selected, statement.Subject);
            Assert.IsTrue(selected.IsBlankId);
        }

        /// <summary>
        /// Each line is one statement, and an empty result is a comment.
        /// </summary>
        [Test]
        public void EachLineIsAStatement()
        {
            var subject = new UriRef("http://e/s");
            var predicate = new UriRef("http://e/p");

            CollectionAssert.AreEqual(
                new[]
                {
                    new Statement(subject, predicate, "a"),
                    new Statement(subject, predicate, new TypedLiteral("a", new Uri(Xsd + "string"))),
                    new Statement(subject, predicate, new LangString("b", "de-at")),
                    new Statement(subject, predicate, new UriRef("http://e/c#d"))
                },
                VirtuosoNTriples.Read("<http://e/s>\t<http://e/p>\t\"a\" .\n<http://e/s>\t<http://e/p>\t\"a\"^^<" + Xsd + "string> .\n"
                    + "<http://e/s>\t<http://e/p>\t\"b\"@de-at .\n<http://e/s>\t<http://e/p>\t<http://e/c#d> .\n"));

            CollectionAssert.IsEmpty(VirtuosoNTriples.Read("# Empty NT\n"));
        }

        /// <summary>
        /// A line that is no triple is an error. Skipping it would lose a statement without notice.
        /// </summary>
        [TestCase("<http://e/s>\t<http://e/p>\t\"a .")]
        [TestCase("<http://e/s>\t<http://e/p> .")]
        [TestCase("<http://e/s>\t\"p\"\t\"a\" .")]
        public void ALineThatIsNoTripleIsRefused(string line)
        {
            Assert.Throws<FormatException>(() => VirtuosoNTriples.Read(line).ToList());
        }

        #endregion
    }
}
