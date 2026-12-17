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
using NUnit.Framework;
using Semiodesk.Trinity.Tests.Store;

namespace Semiodesk.Trinity.Tests.Virtuoso
{
    /// <summary>
    /// Runs the stored-literal edit suite against Virtuoso (ADR-0056).
    /// </summary>
    [TestFixture]
    public class VirtuosoStoredTermEditTest : StoredTermEditTest<VirtuosoTestSetup>
    {
        /// <summary>
        /// Virtuoso takes an <c>xsd:time</c> in a <c>DATA</c> block only, and staging needs patterns.
        /// </summary>
        /// <remarks>
        /// Measured on 7.2: <c>DT011: Cannot convert T10:15:00 to time</c>. The commit has to say so, because the
        /// store swallows most server errors (#50) and the edit would be lost.
        /// </remarks>
        [TestCaseSource(nameof(Edits))]
        public override void AStagedEditReplacesTheStoredTerm(string property, string term, Action<StoredTermThing> edit, string expected)
        {
            if (property != "time")
            {
                base.AStagedEditReplacesTheStoredTerm(property, term, edit, expected);

                return;
            }

            var e = Assert.Throws<InvalidQueryException>(() => base.AStagedEditReplacesTheStoredTerm(property, term, edit, expected));

            StringAssert.Contains("DT011", e.Message);
        }
    }
}
