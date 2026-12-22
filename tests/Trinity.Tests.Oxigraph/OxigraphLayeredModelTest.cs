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
using Semiodesk.Trinity.Query;
using Semiodesk.Trinity.Tests.Linq;
using Semiodesk.Trinity.Tests.Store;
using System.Linq;
using System.Text.RegularExpressions;

namespace Semiodesk.Trinity.Tests.Oxigraph
{
    /// <summary>
    /// Runs the store-independent layered-model suite against Oxigraph.
    /// </summary>
    [TestFixture]
    public class OxigraphLayeredModelTest : LayeredModelTest<OxigraphTestSetup>
    {
        /// <summary>
        /// Oxigraph is asked to look a page's removals up instead of subtracting them, up to 1,000 resources: it
        /// reads the whole baseline for a page whose overlay holds a <c>MINUS</c>.
        /// </summary>
        [TestCase(1000, true)]
        [TestCase(1001, false)]
        public void ASmallPageLooksItsRemovalsUp(int limit, bool lookedUp)
        {
            string sent = null;

            ((StoreBase)Store).Log = query => sent = query;

            try
            {
                View.AsQueryable<Agent>().Take(limit).ToList();
            }
            finally
            {
                ((StoreBase)Store).Log = null;
            }

            Assert.IsNotNull(sent, "the page's query is logged");

            string removals = @"\{\s*GRAPH\s+" + Regex.Escape(SparqlSerializer.SerializeIriRef(Removals.Uri)) + @"\s*\{\s*\?s0?\s+\?p\s+\?o\s*\}";

            // The additions branch always looks the removals up, so that one does not count.
            Assert.AreEqual(lookedUp ? 0 : 1, Regex.Matches(sent, @"MINUS\s*" + removals).Count, sent);
            Assert.AreEqual(lookedUp ? 2 : 1, Regex.Matches(sent, @"NOT\s+EXISTS\s*" + removals).Count, sent);
        }
    }
}
