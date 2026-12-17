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

namespace Semiodesk.Trinity
{
    /// <summary>
    /// Identifies one value of a resource, for comparing two states of it.
    /// </summary>
    /// <remarks>
    /// The fragment alone does not identify it. An <c>int</c> read from <c>"7"^^xsd:integer</c> and a
    /// <c>"7"^^xsd:int</c> the caller added as a <see cref="TypedLiteral"/> have the same fragment, but the first
    /// is written as it was stored and the second exactly as given. Compared as one, replacing the first with
    /// the second, which is how a caller corrects a datatype, wrote nothing (ADR-0056).
    /// </remarks>
    internal readonly struct HeldValue : IEquatable<HeldValue>
    {
        #region Members

        private const string XsdStringSuffix = "^^<http://www.w3.org/2001/XMLSchema#string>";

        /// <summary>
        /// The <c>predicate object</c> fragment Trinity writes for the value.
        /// </summary>
        public readonly string Fragment;

        /// <summary>
        /// Indicates that the value is an RDF term itself, not a .NET value a term was read as, so there is
        /// only one way to write it.
        /// </summary>
        public readonly bool IsExact;

        #endregion

        #region Constructors

        /// <summary>
        /// Create a new instance of the struct.
        /// </summary>
        /// <param name="property">The property.</param>
        /// <param name="value">One of its values.</param>
        public HeldValue(Property property, object value)
        {
            Fragment = SparqlSerializer.SerializePredicateObject(property, value);
            IsExact = value is TypedLiteral;
        }

        #endregion

        #region Methods

        /// <summary>
        /// Indicates whether two fragments name the same RDF term.
        /// </summary>
        /// <remarks>
        /// <c>"a"</c> and <c>"a"^^xsd:string</c> are one term (RDF 1.1 Concepts, section 3.3). Virtuoso stores
        /// them apart, but every other store deletes the one when told to delete the other.
        /// </remarks>
        public static bool IsSameTerm(string a, string b)
        {
            return string.Equals(a, b, StringComparison.Ordinal) || string.Equals(Normalize(a), Normalize(b), StringComparison.Ordinal);
        }

        /// <summary>
        /// The fragment with the datatype <c>xsd:string</c> left out, so that equal terms have equal text.
        /// </summary>
        public static string Normalize(string fragment)
        {
            return fragment.EndsWith(XsdStringSuffix, StringComparison.Ordinal)
                ? fragment.Substring(0, fragment.Length - XsdStringSuffix.Length)
                : fragment;
        }

        /// <inheritdoc/>
        public bool Equals(HeldValue other)
        {
            return IsExact == other.IsExact && string.Equals(Fragment, other.Fragment, StringComparison.Ordinal);
        }

        /// <inheritdoc/>
        public override bool Equals(object obj)
        {
            return obj is HeldValue other && Equals(other);
        }

        /// <inheritdoc/>
        public override int GetHashCode()
        {
            return Fragment.GetHashCode();
        }

        #endregion
    }
}
