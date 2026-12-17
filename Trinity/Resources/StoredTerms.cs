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
    /// Keyed by the <c>predicate object</c> fragment Trinity writes for the value, which is how the commit
    /// delta names a value too (ADR-0039). Only a literal that differs from it is recorded, so a resource
    /// Trinity wrote has no records. They are never removed: after an edit away from a value and back, it is
    /// written as it was stored.
    /// </para>
    /// </remarks>
    internal sealed class StoredTerms
    {
        #region Members

        private sealed class Record
        {
            /// <summary>The stored terms, which are also what the value is written as.</summary>
            public readonly List<string> Written = new List<string>(1);

            /// <summary>Terms the store might hold instead, which the reader could not tell apart.</summary>
            public readonly List<string> Alternates = new List<string>(0);
        }

        private readonly Dictionary<string, Record> _records = new Dictionary<string, Record>(StringComparer.Ordinal);

        #endregion

        #region Methods

        /// <summary>
        /// Records a term the store holds for a value.
        /// </summary>
        /// <param name="own">The fragment Trinity writes for the value.</param>
        /// <param name="stored">The stored fragment.</param>
        public void Add(string own, string stored)
        {
            AddTo(GetOrAdd(own).Written, stored);
        }

        /// <summary>
        /// Records a term the store might hold for a value, which is deleted with it but never written.
        /// </summary>
        /// <param name="own">The fragment Trinity writes for the value.</param>
        /// <param name="alternate">The other fragment.</param>
        public void AddAlternate(string own, string alternate)
        {
            AddTo(GetOrAdd(own).Alternates, alternate);
        }

        /// <summary>
        /// The fragments a value is written as: what the store held for it, or Trinity's own.
        /// </summary>
        /// <param name="own">The fragment Trinity writes for the value.</param>
        public IEnumerable<string> GetWritten(string own)
        {
            return _records.TryGetValue(own, out Record record) && record.Written.Count > 0
                ? record.Written
                : (IEnumerable<string>)new[] { own };
        }

        /// <summary>
        /// The fragments to delete so that the store no longer holds a value.
        /// </summary>
        /// <remarks>
        /// Trinity's own is always among them: a store can hold 7 under two datatypes, and the value they both
        /// read as is one value.
        /// </remarks>
        /// <param name="own">The fragment Trinity writes for the value.</param>
        public IEnumerable<string> GetDeleted(string own)
        {
            yield return own;

            if (_records.TryGetValue(own, out Record record))
            {
                foreach (string term in record.Written) yield return term;
                foreach (string term in record.Alternates) yield return term;
            }
        }

        private Record GetOrAdd(string own)
        {
            if (!_records.TryGetValue(own, out Record record))
            {
                _records[own] = record = new Record();
            }

            return record;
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
