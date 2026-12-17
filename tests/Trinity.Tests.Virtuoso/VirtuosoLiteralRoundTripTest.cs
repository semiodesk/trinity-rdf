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

namespace Semiodesk.Trinity.Tests.Virtuoso
{
    /// <summary>
    /// Runs the literal round-trip suite against Virtuoso (ADR-0053).
    /// </summary>
    [TestFixture]
    public class VirtuosoLiteralRoundTripTest : LiteralRoundTripTest<VirtuosoTestSetup>
    {
        /// <summary>
        /// The provider reports a time stored with <c>Z</c> and one stored with no zone alike.
        /// </summary>
        /// <remarks>
        /// The server keeps them apart - <c>STR(?o)</c> returns the <c>Z</c> - but the cell does not (measured
        /// on 7.2), so the time reads without it. Every other form runs.
        /// </remarks>
        [TestCase("10:15:00")]
        [TestCase("10:15:00.25")]
        [TestCase("10:15:00+02:00")]
        [TestCase("10:15:00Z")]
        public override void ATimeReadsAsItsLexicalForm(string lexical)
        {
            if (lexical.EndsWith("Z"))
            {
                Assert.Inconclusive("Virtuoso's provider does not tell a time with Z from one with no zone.");
            }

            base.ATimeReadsAsItsLexicalForm(lexical);
        }
    }
}
