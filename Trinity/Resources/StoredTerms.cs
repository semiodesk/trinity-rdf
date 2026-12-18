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
using System.Linq;

namespace Semiodesk.Trinity
{
    /// <summary>
    /// Remembers, for a resource read from a store, the literals the store spells differently from Trinity.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A value keeps neither the text nor the datatype of the literal it was read from: an <c>int?</c> holding
    /// 7 can come from <c>"7"^^xsd:int</c>, <c>"7"^^xsd:integer</c> or <c>"007"^^xsd:int</c>. Those are three RDF
    /// terms, and only naming the right one deletes it, so a commit that deleted Trinity's own left the stored
    /// one behind, next to the new value (ADR-0056, #79).
    /// </para>
    /// <para>
    /// Keyed by <see cref="HeldValue"/>, which is how the commit delta names a value too (ADR-0039). A value
    /// gets a record only when one of its literals differs from what Trinity writes for it, so a resource
    /// Trinity wrote has none. They are never removed: after an edit away from a value and back, it is written
    /// as it was stored.
    /// </para>
    /// </remarks>
    internal sealed class StoredTerms
    {
        #region Members

        private sealed class Record
        {
            /// <summary>The stored terms, which are also what the value is written as.</summary>
            public readonly List<string> Written = new List<string>(1);

            /// <summary>The term each of <see cref="Written"/> was serialized from, at the same index.</summary>
            public readonly List<object> WrittenTerms = new List<object>(1);

            /// <summary>Terms the store might hold instead, which the reader could not tell apart.</summary>
            public readonly List<string> Alternates = new List<string>(0);
        }

        private readonly Dictionary<HeldValue, Record> _records = new Dictionary<HeldValue, Record>();

        #endregion

        #region Methods

        /// <summary>
        /// Records a term the store holds for a value.
        /// </summary>
        /// <param name="value">The value.</param>
        /// <param name="stored">The stored fragment.</param>
        /// <param name="term">The term it was serialized from.</param>
        public void Add(HeldValue value, string stored, object term)
        {
            AddWritten(GetOrAdd(value), stored, term);
        }

        /// <summary>
        /// Records that the store holds the term Trinity writes for a value, if it has a record.
        /// </summary>
        /// <remarks>
        /// Without one the term is the only one there is, and needs no remembering.
        /// </remarks>
        /// <param name="value">The value.</param>
        /// <param name="held">The value as the resource holds it.</param>
        public void AddOwn(HeldValue value, object held)
        {
            if (_records.TryGetValue(value, out Record record))
            {
                AddWritten(record, value.Fragment, held);
            }
        }

        /// <summary>
        /// Records a term the store might hold for a value, which is deleted with it but never written.
        /// </summary>
        /// <param name="value">The value.</param>
        /// <param name="alternate">The other fragment.</param>
        public void AddAlternate(HeldValue value, string alternate)
        {
            AddTo(GetOrAdd(value).Alternates, alternate);
        }

        /// <summary>
        /// The fragments a value is written as: what the store held for it, or Trinity's own.
        /// </summary>
        /// <param name="stored">The records of the resource, or <c>null</c> if it has none.</param>
        /// <param name="value">The value.</param>
        public static IEnumerable<string> GetWritten(StoredTerms stored, HeldValue value)
        {
            return stored != null && stored._records.TryGetValue(value, out Record record) && record.Written.Count > 0
                ? record.Written
                : (IEnumerable<string>)new[] { value.Fragment };
        }

        /// <summary>
        /// The terms a value is written as, for a writer that needs them as terms and not as SPARQL text:
        /// what the store held for it, or the value itself.
        /// </summary>
        /// <remarks>
        /// The same terms as <see cref="GetWritten"/>, so that a document states what a commit would store.
        /// </remarks>
        /// <param name="stored">The records of the resource, or <c>null</c> if it has none.</param>
        /// <param name="value">The value.</param>
        /// <param name="held">The value as the resource holds it.</param>
        public static IEnumerable<object> GetWrittenTerms(StoredTerms stored, HeldValue value, object held)
        {
            return stored != null && stored._records.TryGetValue(value, out Record record) && record.Written.Count > 0
                ? record.WrittenTerms
                : (IEnumerable<object>)new[] { held };
        }

        /// <summary>
        /// The fragments to delete so that the store no longer holds a value.
        /// </summary>
        /// <remarks>
        /// Trinity's own only if the store held it. Oxigraph and Virtuoso take <c>"7"^^xsd:int</c> in an update
        /// for <c>"7"^^xsd:integer</c>, so naming it without need can delete what the same commit keeps.
        /// </remarks>
        /// <param name="stored">The records of the resource, or <c>null</c> if it has none.</param>
        /// <param name="value">The value.</param>
        public static IEnumerable<string> GetDeleted(StoredTerms stored, HeldValue value)
        {
            IEnumerable<string> written = GetWritten(stored, value);

            return stored != null && stored._records.TryGetValue(value, out Record record)
                ? written.Concat(record.Alternates)
                : written;
        }

        /// <summary>
        /// Indicates whether a term is the one the store holds for a value, as far as its reader could tell.
        /// </summary>
        /// <param name="stored">The records of the resource, or <c>null</c> if it has none.</param>
        /// <param name="value">The value.</param>
        /// <param name="term">The fragment of the term.</param>
        public static bool IsHeldAs(StoredTerms stored, HeldValue value, string term)
        {
            return GetWritten(stored, value).Any(t => HeldValue.IsSameTerm(t, term))
                || (stored != null && stored._records.TryGetValue(value, out Record record) && record.Alternates.Contains(term));
        }

        private Record GetOrAdd(HeldValue value)
        {
            if (!_records.TryGetValue(value, out Record record))
            {
                _records[value] = record = new Record();
            }

            return record;
        }

        private static void AddWritten(Record record, string stored, object term)
        {
            if (!record.Written.Contains(stored))
            {
                record.Written.Add(stored);
                record.WrittenTerms.Add(term);
            }
        }

        private static void AddTo(List<string> terms, string term)
        {
            // A list: there is one, or on rare data a handful.
            if (!terms.Contains(term))
            {
                terms.Add(term);
            }
        }

        #endregion
    }
}
