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
//  Sebastian Faubel <sebastian@semiodesk.com>
//
// Copyright (c) Semiodesk GmbH 2026

using NUnit.Framework;
using Semiodesk.Trinity.Tests.Store;

namespace Semiodesk.Trinity.Tests.Virtuoso
{
    [TestFixture]
    public class VirtuosoNumericRoundTripTest : NumericRoundTripTest<VirtuosoTestSetup>
    {
        /// <summary>
        /// Virtuoso wraps an integer beyond 64 bits on the server, so a valid number comes back (#81).
        /// </summary>
        /// <remarks>
        /// Measured on 7.2: <c>123456789012345678901234567890</c> is stored as <c>130719959515928</c>, and
        /// <c>STR(?o)</c> returns the wrapped form too, so nothing on the client can tell. The client half,
        /// that one such literal fails neither its resource nor the read, runs on every other store.
        /// </remarks>
        [Test]
        public override void IntegerBeyondDecimalFailsNeitherItsResourceNorTheRead()
        {
            Assert.Inconclusive("Virtuoso wraps an integer beyond 64 bits on the server (#81).");
        }

        /// <summary>
        /// Virtuoso wraps <c>long.MinValue</c> itself on the server (#81); <c>long.MaxValue</c> survives.
        /// </summary>
        [TestCase("9223372036854775807", long.MaxValue)]
        [TestCase("-9223372036854775808", long.MinValue)]
        public override void IntegerAtTheInt64BoundsReadsIntoALong(string lexical, long expected)
        {
            if (expected == long.MinValue)
            {
                Assert.Inconclusive("Virtuoso stores -9223372036854775808 as -130719959515928 (#81).");
            }

            base.IntegerAtTheInt64BoundsReadsIntoALong(lexical, expected);
        }

        /// <summary>
        /// Virtuoso wraps an integer beyond 64 bits on the server (#81).
        /// </summary>
        [Test]
        public override void IntegerBeyondInt64ReadsIntoADecimal()
        {
            Assert.Inconclusive("Virtuoso stores 9223372036854775808 as 130719959515912 (#81).");
        }
    }
}
