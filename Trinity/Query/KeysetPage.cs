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
using System.IO;
using VDS.RDF;

namespace Semiodesk.Trinity
{
    /// <summary>
    /// One page of a <see cref="KeysetView"/>: its focus nodes, the subgraph the view shows for them, and where the
    /// next page starts (ADR-0059).
    /// </summary>
    /// <remarks>
    /// A page is read in full when it is made, and does not query the store again.
    /// </remarks>
    public sealed class KeysetPage
    {
        #region Members

        private readonly IReadOnlyList<Statement> _statements;

        /// <summary>
        /// The focus nodes of the page, in page order.
        /// </summary>
        public IReadOnlyList<UriRef> Focus { get; }

        /// <summary>
        /// Where the next page starts, or <c>null</c> if this is the last.
        /// </summary>
        public KeysetCursor Next { get; }

        #endregion

        #region Constructors

        internal KeysetPage(IReadOnlyList<UriRef> focus, KeysetCursor next, IReadOnlyList<Statement> statements)
        {
            Focus = focus;
            Next = next;
            _statements = statements;
        }

        #endregion

        #region Methods

        /// <summary>
        /// The triples the view query constructed for the page's focus nodes, with their exact RDF terms.
        /// </summary>
        /// <remarks>
        /// The object of a statement is an exact term, as <see cref="ISparqlQueryResult.GetBindings(bool)"/>
        /// describes it.
        /// </remarks>
        public IEnumerable<Statement> GetStatements()
        {
            return _statements;
        }

        /// <summary>
        /// Writes the page's triples, with their terms as they are.
        /// </summary>
        /// <param name="stream">The stream to write to.</param>
        /// <param name="format">The serialization format.</param>
        /// <param name="leaveOpen">Leaves the stream open after writing.</param>
        public void Write(Stream stream, RdfSerializationFormat format, bool leaveOpen = false)
        {
            if (stream == null)
            {
                throw new ArgumentNullException(nameof(stream));
            }

            using (Graph graph = StoreBase.ToGraph(_statements))
            {
                StoreBase.WriteGraph(stream, graph, format, leaveOpen);
            }
        }

        /// <summary>
        /// Writes the page's triples as JSON-LD, compacted against a context the caller supplies (ADR-0058).
        /// </summary>
        /// <param name="stream">The stream to write to.</param>
        /// <param name="format"><see cref="RdfSerializationFormat.JsonLd"/> or
        /// <see cref="RdfSerializationFormat.GZippedJsonLd"/>.</param>
        /// <param name="options">The context and how to write.</param>
        /// <param name="leaveOpen">Leaves the stream open after writing.</param>
        /// <exception cref="ArgumentException">The format is not JSON-LD, or the options cannot be used.</exception>
        public void Write(Stream stream, RdfSerializationFormat format, JsonLdWriteOptions options, bool leaveOpen = false)
        {
            JsonLdExtensions.Require(stream, format, options);

            using (Graph graph = StoreBase.ToGraph(_statements))
            {
                JsonLdDocument.Write(stream, graph, format, options, leaveOpen);
            }
        }

        #endregion
    }
}
