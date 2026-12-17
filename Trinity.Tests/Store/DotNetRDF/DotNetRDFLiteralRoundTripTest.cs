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
using Semiodesk.Trinity.Tests.Store;

namespace Semiodesk.Trinity.Tests.DotNetRDF
{
    /// <summary>
    /// Runs the literal round-trip suite against DotNetRDF (ADR-0053).
    /// </summary>
    [TestFixture]
    public class DotNetRDFLiteralRoundTripTest : LiteralRoundTripTest<DotNetRDFTestSetup>
    {
        /// <remarks>
        /// Measured on 3.5.2 with plain SPARQL: in
        /// <c>{ ?s :p ?v FILTER EXISTS { ?s :q ?w FILTER(?w = ?v) } }</c>, <c>?v</c> has no value in the inner
        /// filter, so nothing is found.
        /// </remarks>
        [Test]
        public override void TwoTypedLiteralMembersCompareInLinqAsInDotNet()
        {
            Assert.Inconclusive("dotNetRDF does not see an outer variable in a filter inside EXISTS.");
        }
    }
}
