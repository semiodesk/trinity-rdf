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
        /// A boolean or number has the text the driver's own result cells give it.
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

        #endregion
    }
}
