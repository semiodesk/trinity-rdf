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
    /// A literal exactly as it is written: its text and its datatype.
    /// </summary>
    /// <remarks>
    /// <para>
    /// What a literal reads as when no .NET type holds it: a datatype Trinity has no type for, such as
    /// <c>xsd:gYear</c> or one of your own, and text its datatype does not allow. It used to read as a
    /// <see cref="string"/>, which writes back as an <c>xsd:string</c>, so the datatype was lost on the first
    /// edit (ADR-0056).
    /// </para>
    /// <para>
    /// It is also the way to write a datatype Trinity does not choose by itself:
    /// <c>new TypedLiteral("7", xsd.integer)</c>, where an <see cref="int"/> writes <c>xsd:int</c>. A mapped
    /// property of this type receives every literal of its predicate that has no language tag.
    /// </para>
    /// <para>
    /// The text is kept verbatim and compared ordinally, as RDF compares literals: <c>7</c> and <c>007</c>
    /// are two different ones, although an <c>xsd:integer</c> gives both the same value. Nothing checks the
    /// text against the datatype.
    /// </para>
    /// <para>
    /// <b>There is deliberately no conversion to or from <see cref="string"/></b>, which would drop the
    /// datatype without a word. A language-tagged literal is a <see cref="LangString"/>, never one of these.
    /// </para>
    /// </remarks>
    [DebuggerDisplay("{Value,nq}^^{Datatype,nq}")]
    public sealed class TypedLiteral : IEquatable<TypedLiteral>
    {
        #region Members

        /// <summary>
        /// The text of the literal, without its quotes. Never <c>null</c>.
        /// </summary>
        public string Value { get; }

        /// <summary>
        /// The datatype of the literal. Never <c>null</c>.
        /// </summary>
        public UriRef Datatype { get; }

        #endregion

        #region Constructors

        /// <summary>
        /// Creates a literal from its text and its datatype.
        /// </summary>
        /// <param name="value">The text, kept verbatim.</param>
        /// <param name="datatype">The datatype.</param>
        /// <exception cref="ArgumentNullException">An argument is <c>null</c>.</exception>
        public TypedLiteral(string value, Uri datatype)
        {
            Value = value ?? throw new ArgumentNullException(nameof(value));

            if (datatype is null)
            {
                throw new ArgumentNullException(nameof(datatype));
            }

            Datatype = datatype.ToUriRef();
        }

        #endregion

        #region Methods

        /// <summary>
        /// The datatype of a literal without a language tag that is text.
        /// </summary>
        internal static readonly UriRef XsdString = new UriRef("http://www.w3.org/2001/XMLSchema#string");

        /// <summary>
        /// The literal a <see cref="string"/> stands for.
        /// </summary>
        /// <param name="text">The text.</param>
        internal static TypedLiteral FromString(string text)
        {
            return new TypedLiteral(text, XsdString);
        }

        /// <summary>
        /// Returns the text of the literal.
        /// </summary>
        public override string ToString()
        {
            return Value;
        }

        #endregion

        #region Equality

        /// <summary>
        /// Indicates whether this literal has the same text and datatype as another.
        /// </summary>
        /// <param name="other">The literal to compare with.</param>
        /// <returns><c>true</c> if both are equal.</returns>
        public bool Equals(TypedLiteral other)
        {
            return !ReferenceEquals(other, null)
                && string.Equals(Value, other.Value, StringComparison.Ordinal)
                && string.Equals(Datatype.OriginalString, other.Datatype.OriginalString, StringComparison.Ordinal);
        }

        /// <summary>
        /// Indicates whether this literal equals another object.
        /// </summary>
        /// <param name="obj">The object to compare with.</param>
        /// <returns><c>true</c> if <paramref name="obj"/> is an equal <see cref="TypedLiteral"/>.</returns>
        public override bool Equals(object obj)
        {
            return Equals(obj as TypedLiteral);
        }

        /// <summary>
        /// Returns a hash code consistent with <see cref="Equals(TypedLiteral)"/>.
        /// </summary>
        public override int GetHashCode()
        {
            unchecked
            {
                return (StringComparer.Ordinal.GetHashCode(Value) * 397)
                    ^ StringComparer.Ordinal.GetHashCode(Datatype.OriginalString);
            }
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
        public static bool operator ==(TypedLiteral left, TypedLiteral right)
        {
            return ReferenceEquals(left, null) ? ReferenceEquals(right, null) : left.Equals(right);
        }

        /// <summary>
        /// Indicates whether two literals are not equal.
        /// </summary>
        /// <param name="left">The first literal.</param>
        /// <param name="right">The second literal.</param>
        /// <returns><c>true</c> if they differ.</returns>
        public static bool operator !=(TypedLiteral left, TypedLiteral right)
        {
            return !(left == right);
        }

        #endregion
    }
}
