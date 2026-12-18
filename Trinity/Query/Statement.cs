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
using System.Collections.Generic;
using System.Diagnostics;

namespace Semiodesk.Trinity
{
    /// <summary>
    /// A triple of a query result, with its terms exactly as the store holds them.
    /// </summary>
    /// <remarks>
    /// Read-only: it is what <see cref="ISparqlQueryResult.GetStatements"/> returns. Trinity still reads and
    /// writes whole resources (ADR-0016), and this is for passing query results on without converting them.
    /// </remarks>
    [DebuggerDisplay("{Subject,nq} {Predicate,nq} {Object}")]
    public sealed class Statement : IEquatable<Statement>
    {
        #region Members

        /// <summary>
        /// The subject: an IRI, or a blank node if its <see cref="UriRef.IsBlankId"/> is set.
        /// </summary>
        public UriRef Subject { get; }

        /// <summary>
        /// The predicate.
        /// </summary>
        public UriRef Predicate { get; }

        /// <summary>
        /// The object, as <see cref="ISparqlQueryResult.GetBindings(bool)"/> returns an exact term: a
        /// <see cref="UriRef"/>, <see cref="string"/>, <see cref="LangString"/> or <see cref="TypedLiteral"/>.
        /// </summary>
        public object Object { get; }

        #endregion

        #region Constructors

        /// <summary>
        /// Creates a statement from its three terms.
        /// </summary>
        /// <param name="subject">The subject.</param>
        /// <param name="predicate">The predicate.</param>
        /// <param name="obj">The object: a <see cref="UriRef"/>, <see cref="string"/>, <see cref="LangString"/>
        /// or <see cref="TypedLiteral"/>.</param>
        /// <exception cref="ArgumentNullException">An argument is <c>null</c>.</exception>
        /// <exception cref="ArgumentException"><paramref name="obj"/> is not an RDF term.</exception>
        public Statement(UriRef subject, UriRef predicate, object obj)
        {
            Subject = subject ?? throw new ArgumentNullException(nameof(subject));
            Predicate = predicate ?? throw new ArgumentNullException(nameof(predicate));
            Object = obj ?? throw new ArgumentNullException(nameof(obj));

            if (!(obj is UriRef || obj is string || obj is LangString || obj is TypedLiteral))
            {
                throw new ArgumentException(
                    $"A {obj.GetType().Name} is not an RDF term. Pass a UriRef, string, LangString or TypedLiteral.", nameof(obj));
            }
        }

        #endregion

        #region Methods

        /// <summary>
        /// Returns the three terms for display. Nothing is escaped, so it is no RDF syntax.
        /// </summary>
        public override string ToString()
        {
            return $"{Subject.OriginalString} {Predicate.OriginalString} {Object}";
        }

        #endregion

        #region Equality

        /// <summary>
        /// Indicates whether another statement has the same three terms.
        /// </summary>
        /// <param name="other">The statement to compare with.</param>
        /// <returns><c>true</c> if all three terms are equal.</returns>
        public bool Equals(Statement other)
        {
            return !ReferenceEquals(other, null)
                && Subject.Equals(other.Subject)
                && Predicate.Equals(other.Predicate)
                && Object.Equals(other.Object);
        }

        /// <summary>
        /// Indicates whether this statement equals another object.
        /// </summary>
        /// <param name="obj">The object to compare with.</param>
        /// <returns><c>true</c> if <paramref name="obj"/> is an equal <see cref="Statement"/>.</returns>
        public override bool Equals(object obj)
        {
            return Equals(obj as Statement);
        }

        /// <summary>
        /// Returns a hash code consistent with <see cref="Equals(Statement)"/>.
        /// </summary>
        public override int GetHashCode()
        {
            unchecked
            {
                return (((Subject.GetHashCode() * 397) ^ Predicate.GetHashCode()) * 397) ^ Object.GetHashCode();
            }
        }

        /// <summary>
        /// Indicates whether two statements have the same three terms.
        /// </summary>
        public static bool operator ==(Statement left, Statement right)
        {
            return EqualityComparer<Statement>.Default.Equals(left, right);
        }

        /// <summary>
        /// Indicates whether two statements differ in a term.
        /// </summary>
        public static bool operator !=(Statement left, Statement right)
        {
            return !(left == right);
        }

        #endregion
    }
}
