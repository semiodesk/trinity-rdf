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
using System.IO;
using VDS.RDF;

namespace Semiodesk.Trinity
{
    /// <summary>
    /// Writes query results and models as JSON-LD compacted against a context (ADR-0058).
    /// </summary>
    /// <remarks>
    /// Extension methods rather than interface members, so that other implementations of
    /// <see cref="ISparqlQueryResult"/> and <see cref="IModel"/> are not broken. A single resource is written the
    /// same way by <see cref="ResourceExtensions.Write(IResource, Stream, RdfSerializationFormat, JsonLdWriteOptions, bool)"/>.
    /// </remarks>
    public static class JsonLdExtensions
    {
        #region Methods

        /// <summary>
        /// Writes the triples of a CONSTRUCT or DESCRIBE result as JSON-LD, compacted against the context in the
        /// options.
        /// </summary>
        /// <remarks>
        /// The triples are those <see cref="ISparqlQueryResult.GetStatements"/> returns, so every literal keeps
        /// the text, datatype and language it is stored with. Datatype IRIs are normalized, for example to a
        /// lower-case host, as by <see cref="ISparqlQueryResult.Write(Stream, RdfSerializationFormat, bool)"/>.
        /// </remarks>
        /// <param name="result">The query result.</param>
        /// <param name="stream">The stream to write to.</param>
        /// <param name="format"><see cref="RdfSerializationFormat.JsonLd"/> or
        /// <see cref="RdfSerializationFormat.GZippedJsonLd"/>.</param>
        /// <param name="options">The context, and how to write.</param>
        /// <param name="leaveOpen">Leaves the stream open after writing.</param>
        /// <exception cref="ArgumentException">The format is not JSON-LD, the query does not return triples, or
        /// the context refers to a URL whose document is not in <see cref="JsonLdWriteOptions.Contexts"/>.</exception>
        public static void Write(this ISparqlQueryResult result, Stream stream, RdfSerializationFormat format, JsonLdWriteOptions options, bool leaveOpen = false)
        {
            if (result == null)
            {
                throw new ArgumentNullException(nameof(result));
            }

            Require(stream, format, options);

            using (Graph graph = StoreBase.ToGraph(result.GetStatements()))
            {
                JsonLdDocument.Write(stream, graph, format, options, leaveOpen);
            }
        }

        /// <summary>
        /// Writes every triple of a model as JSON-LD, compacted against the context in the options.
        /// </summary>
        /// <remarks>
        /// <para>
        /// The triples are read with a CONSTRUCT query, so a literal keeps the text, datatype and language it is
        /// stored with, and a model group is written as the union of its models.
        /// </para>
        /// <para>
        /// A layered view refuses this unless it is materialized, as it refuses every CONSTRUCT query (ADR-0041).
        /// </para>
        /// </remarks>
        /// <param name="model">The model.</param>
        /// <param name="stream">The stream to write to.</param>
        /// <param name="format"><see cref="RdfSerializationFormat.JsonLd"/> or
        /// <see cref="RdfSerializationFormat.GZippedJsonLd"/>.</param>
        /// <param name="options">The context, and how to write.</param>
        /// <param name="leaveOpen">Leaves the stream open after writing.</param>
        /// <exception cref="ArgumentException">The format is not JSON-LD, or the context refers to a URL whose
        /// document is not in <see cref="JsonLdWriteOptions.Contexts"/>.</exception>
        public static void Write(this IModel model, Stream stream, RdfSerializationFormat format, JsonLdWriteOptions options, bool leaveOpen = false)
        {
            if (model == null)
            {
                throw new ArgumentNullException(nameof(model));
            }

            Require(stream, format, options);

            ISparqlQueryResult result = model.ExecuteQuery(new SparqlQuery("CONSTRUCT { ?s ?p ?o } WHERE { ?s ?p ?o }"));

            result.Write(stream, format, options, leaveOpen);
        }

        /// <summary>
        /// Checks the arguments every overload shares, before a query is sent.
        /// </summary>
        internal static void Require(Stream stream, RdfSerializationFormat format, JsonLdWriteOptions options)
        {
            if (stream == null)
            {
                throw new ArgumentNullException(nameof(stream));
            }

            if (options == null)
            {
                throw new ArgumentNullException(nameof(options));
            }

            JsonLdDocument.RequireJsonLd(format);
        }

        #endregion
    }
}
