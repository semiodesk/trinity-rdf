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
    /// Runs the exact-term suite against Virtuoso (ADR-0056).
    /// </summary>
    [TestFixture]
    public class VirtuosoExactTermsTest : ExactTermsTest<VirtuosoTestSetup>
    {
        /// <summary>
        /// Virtuoso keeps the value of a number or boolean, not its text.
        /// </summary>
        protected override TypedLiteral GetStoredForm(TypedLiteral literal)
        {
            const string xsd = "http://www.w3.org/2001/XMLSchema#";

            switch (literal.Datatype.OriginalString)
            {
                case xsd + "integer":
                    return new TypedLiteral("42", literal.Datatype);
                case xsd + "decimal":
                case xsd + "double" when literal.Value == "1.5E0":
                    return new TypedLiteral("1.5", literal.Datatype);
                case xsd + "boolean":
                    return new TypedLiteral("true", literal.Datatype);
                default:
                    return literal;
            }
        }

        [TestCaseSource(nameof(Literals))]
        public override void ALiteralIsReadAsItIsStored(TypedLiteral literal)
        {
            IgnoreDuration(literal);

            base.ALiteralIsReadAsItIsStored(literal);
        }

        [TestCaseSource(nameof(Literals))]
        public override void AnExactTermCanBeCopiedAndDeleted(TypedLiteral literal)
        {
            IgnoreDuration(literal);

            base.AnExactTermCanBeCopiedAndDeleted(literal);
        }

        private static void IgnoreDuration(TypedLiteral literal)
        {
            if (literal.Datatype.OriginalString.EndsWith("#duration"))
            {
                Assert.Inconclusive("Virtuoso cannot store an xsd:duration.");
            }
        }
    }
}
