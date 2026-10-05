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
using System.Diagnostics;

namespace Semiodesk.Trinity
{
    /// <summary>
    /// An <c>xsd:anyURI</c> literal: a URI written as a value, not an IRI naming a resource.
    /// </summary>
    /// <remarks>
    /// <para>
    /// An <c>xsd:anyURI</c> read as a <see cref="Uri"/>, and a <see cref="Uri"/> is written as an IRI, so a
    /// datasheet URL read and written back became a link to a resource (ADR-0053). It could not be told
    /// apart from an IRI either: the in-memory store's bindings returned both as a <see cref="Uri"/>. This
    /// type reads from <c>xsd:anyURI</c> and writes back as <c>"…"^^xsd:anyURI</c>, while
    /// <see cref="Uri"/> and <see cref="UriRef"/> keep meaning IRI.
    /// </para>
    /// <para>
    /// The lexical form is kept verbatim and compared ordinally. It is never parsed through
    /// <see cref="Uri"/>, which would normalize it and refuse a relative reference, both of which an
    /// <c>xsd:anyURI</c> may legitimately hold.
    /// </para>
    /// <para>
    /// <b>There is deliberately no conversion to or from <see cref="Uri"/> or <see cref="string"/>.</b> Either
    /// would let an anyURI and an IRI, or an anyURI and an <c>xsd:string</c>, compare equal or be written
    /// as one another without a word, which is the confusion this type exists to remove. A class rather
    /// than a struct for <see cref="LangString"/>'s reasons.
    /// </para>
    /// </remarks>
    [DebuggerDisplay("{Value,nq}")]
    public sealed class AnyUri : IEquatable<AnyUri>
    {
        #region Members

        /// <summary>
        /// The lexical form of the literal. Never <c>null</c>.
        /// </summary>
        public string Value { get; }

        #endregion

        #region Constructors

        /// <summary>
        /// Creates an <c>xsd:anyURI</c> literal from its lexical form.
        /// </summary>
        /// <param name="value">The lexical form, kept verbatim.</param>
        /// <exception cref="ArgumentNullException"><paramref name="value"/> is <c>null</c>.</exception>
        public AnyUri(string value)
        {
            Value = value ?? throw new ArgumentNullException(nameof(value));
        }

        #endregion

        #region Methods

        /// <summary>
        /// Returns the lexical form.
        /// </summary>
        public override string ToString()
        {
            return Value;
        }

        #endregion

        #region Equality

        /// <summary>
        /// Indicates whether this literal has the same lexical form as another.
        /// </summary>
        /// <param name="other">The literal to compare with.</param>
        /// <returns><c>true</c> if both are equal.</returns>
        public bool Equals(AnyUri other)
        {
            return !ReferenceEquals(other, null) && string.Equals(Value, other.Value, StringComparison.Ordinal);
        }

        /// <summary>
        /// Indicates whether this literal equals another object.
        /// </summary>
        /// <param name="obj">The object to compare with.</param>
        /// <returns><c>true</c> if <paramref name="obj"/> is an equal <see cref="AnyUri"/>.</returns>
        public override bool Equals(object obj)
        {
            return Equals(obj as AnyUri);
        }

        /// <summary>
        /// Returns a hash code consistent with <see cref="Equals(AnyUri)"/>.
        /// </summary>
        public override int GetHashCode()
        {
            return StringComparer.Ordinal.GetHashCode(Value);
        }

        /// <summary>
        /// Indicates whether two literals are equal.
        /// </summary>
        /// <remarks>
        /// Declared because operators bind statically: without it, <c>==</c> on two references would compare
        /// them by identity (ADR-0025).
        /// </remarks>
        /// <param name="left">The first literal.</param>
        /// <param name="right">The second literal.</param>
        /// <returns><c>true</c> if both are equal.</returns>
        public static bool operator ==(AnyUri left, AnyUri right)
        {
            return ReferenceEquals(left, null) ? ReferenceEquals(right, null) : left.Equals(right);
        }

        /// <summary>
        /// Indicates whether two literals are not equal.
        /// </summary>
        /// <param name="left">The first literal.</param>
        /// <param name="right">The second literal.</param>
        /// <returns><c>true</c> if they differ.</returns>
        public static bool operator !=(AnyUri left, AnyUri right)
        {
            return !(left == right);
        }

        #endregion
    }
}
