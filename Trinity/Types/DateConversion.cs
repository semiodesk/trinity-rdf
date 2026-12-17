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
    /// Decides whether an <c>xsd:date</c>, read as a <c>DateOnly</c>, can land in a <see cref="DateTime"/>,
    /// and converts it to midnight UTC when it can.
    /// </summary>
    /// <remarks>
    /// <para>
    /// So a model that maps <c>DateTime</c> over <c>xsd:date</c> data keeps reading it. Writing the value back
    /// produces an <c>xsd:dateTime</c>, the trade-off ADR-0040 makes for a widened number; a property
    /// declared <c>DateOnly</c> keeps the datatype (ADR-0053).
    /// </para>
    /// <para>
    /// The single authority for the question, as <see cref="NumericConversion"/> is for numbers. The mapping
    /// knew the conversion alone at first: a LINQ projection reads the binding and not the mapping, so it
    /// threw, and a date that could be added to a property could not be found on it or removed again.
    /// </para>
    /// </remarks>
    internal static class DateConversion
    {
        /// <summary>
        /// Indicates whether a value of one type is a date that <see cref="TryConvert"/> converts into another.
        /// </summary>
        /// <param name="source">The type of the value that arrived.</param>
        /// <param name="target">The type it is wanted as; a nullable type counts as its underlying type.</param>
        /// <returns><c>true</c> if the value is converted.</returns>
        public static bool IsConvertible(Type source, Type target)
        {
#if NET6_0_OR_GREATER
            return source == typeof(DateOnly) && (Nullable.GetUnderlyingType(target) ?? target) == typeof(DateTime);
#else
            return false;
#endif
        }

        /// <summary>
        /// Converts a <c>DateOnly</c> into a <see cref="DateTime"/> at midnight UTC.
        /// </summary>
        /// <param name="value">The value that arrived.</param>
        /// <param name="target">The type it is wanted as.</param>
        /// <param name="converted">Receives the <see cref="DateTime"/>, or <c>null</c>.</param>
        /// <returns><c>true</c> if the value was converted.</returns>
        public static bool TryConvert(object value, Type target, out object converted)
        {
#if NET6_0_OR_GREATER
            if (value is DateOnly date && IsConvertible(typeof(DateOnly), target))
            {
                converted = date.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);

                return true;
            }
#endif
            converted = null;

            return false;
        }
    }
}
