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
using System.Text;
using VDS.RDF;
using VDS.RDF.Parsing.Handlers;

namespace Semiodesk.Trinity
{
    /// <summary>
    /// Writes query results and models as JSON-LD compacted against a context (ADR-0058), and reads JSON-LD with the
    /// contexts it refers to supplied rather than fetched (ADR-0060).
    /// </summary>
    /// <remarks>
    /// Extension methods rather than interface members, so that other implementations of
    /// <see cref="ISparqlQueryResult"/>, <see cref="IModel"/> and <see cref="IStore"/> are not broken. A single
    /// resource is written the same way by
    /// <see cref="ResourceExtensions.Write(IResource, Stream, RdfSerializationFormat, JsonLdWriteOptions, bool)"/>.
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
        /// Reads a JSON-LD document into a model, serving the remote contexts it names from the options.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Nothing is fetched. A context the document names by URL is read from
        /// <see cref="JsonLdReadOptions.Contexts"/>, and one that is not there is refused, naming the URL.
        /// </para>
        /// <para>
        /// The document is parsed here and its triples handed to the model as N-Triples, so the model reads them as
        /// it reads any document: it adds or replaces as <paramref name="update"/> says, the triples of every graph
        /// the document names go into it, and a model group or a layered view refuses.
        /// </para>
        /// </remarks>
        /// <param name="model">The model to read into.</param>
        /// <param name="stream">The document, as UTF-8.</param>
        /// <param name="format"><see cref="RdfSerializationFormat.JsonLd"/>.</param>
        /// <param name="update"><c>true</c> to add to the model, <c>false</c> to replace what it holds.</param>
        /// <param name="options">The contexts the document may refer to.</param>
        /// <param name="leaveOpen">Leaves the stream open after reading.</param>
        /// <returns>What <see cref="IModel.Read(string, RdfSerializationFormat, bool)"/> returns.</returns>
        /// <exception cref="ArgumentException">The format is not JSON-LD, or a context in the options is not one.</exception>
        /// <exception cref="NotSupportedException">The document refers to a context that is not in the options.</exception>
        public static bool Read(this IModel model, Stream stream, RdfSerializationFormat format, bool update, JsonLdReadOptions options, bool leaveOpen = false)
        {
            if (model == null)
            {
                throw new ArgumentNullException(nameof(model));
            }

            RequireReadable(format, options);

            return model.Read(ToNTriples(Open(stream, leaveOpen), model.Uri, options), RdfSerializationFormat.NTriples, update);
        }

        /// <summary>
        /// Reads a JSON-LD document into a model, serving the remote contexts it names from the options.
        /// </summary>
        /// <remarks>
        /// As <see cref="Read(IModel, Stream, RdfSerializationFormat, bool, JsonLdReadOptions, bool)"/>.
        /// </remarks>
        /// <param name="model">The model to read into.</param>
        /// <param name="content">The document.</param>
        /// <param name="format"><see cref="RdfSerializationFormat.JsonLd"/>.</param>
        /// <param name="update"><c>true</c> to add to the model, <c>false</c> to replace what it holds.</param>
        /// <param name="options">The contexts the document may refer to.</param>
        /// <returns>What <see cref="IModel.Read(string, RdfSerializationFormat, bool)"/> returns.</returns>
        /// <exception cref="ArgumentException">The format is not JSON-LD, or a context in the options is not one.</exception>
        /// <exception cref="NotSupportedException">The document refers to a context that is not in the options.</exception>
        public static bool Read(this IModel model, string content, RdfSerializationFormat format, bool update, JsonLdReadOptions options)
        {
            if (model == null)
            {
                throw new ArgumentNullException(nameof(model));
            }

            RequireReadable(format, options);

            return model.Read(ToNTriples(Open(content), model.Uri, options), RdfSerializationFormat.NTriples, update);
        }

        /// <summary>
        /// Reads a JSON-LD document into a graph of a store, serving the remote contexts it names from the options.
        /// </summary>
        /// <remarks>
        /// As <see cref="Read(IModel, Stream, RdfSerializationFormat, bool, JsonLdReadOptions, bool)"/>: the triples
        /// are handed to <see cref="IStore.Read(string, Uri, RdfSerializationFormat, bool)"/> as N-Triples.
        /// </remarks>
        /// <param name="store">The store to read into.</param>
        /// <param name="stream">The document, as UTF-8.</param>
        /// <param name="graphUri">The graph to read into.</param>
        /// <param name="format"><see cref="RdfSerializationFormat.JsonLd"/>.</param>
        /// <param name="update"><c>true</c> to add to the graph, <c>false</c> to replace what it holds.</param>
        /// <param name="options">The contexts the document may refer to.</param>
        /// <param name="leaveOpen">Leaves the stream open after reading.</param>
        /// <returns>What <see cref="IStore.Read(string, Uri, RdfSerializationFormat, bool)"/> returns.</returns>
        /// <exception cref="ArgumentException">The format is not JSON-LD, or a context in the options is not one.</exception>
        /// <exception cref="NotSupportedException">The document refers to a context that is not in the options.</exception>
        public static Uri Read(this IStore store, Stream stream, Uri graphUri, RdfSerializationFormat format, bool update, JsonLdReadOptions options, bool leaveOpen = false)
        {
            if (store == null)
            {
                throw new ArgumentNullException(nameof(store));
            }

            RequireReadable(format, options);

            return store.Read(ToNTriples(Open(stream, leaveOpen), graphUri, options), graphUri, RdfSerializationFormat.NTriples, update);
        }

        /// <summary>
        /// Reads a JSON-LD document into a graph of a store, serving the remote contexts it names from the options.
        /// </summary>
        /// <remarks>
        /// As <see cref="Read(IStore, Stream, Uri, RdfSerializationFormat, bool, JsonLdReadOptions, bool)"/>.
        /// </remarks>
        /// <param name="store">The store to read into.</param>
        /// <param name="content">The document.</param>
        /// <param name="graphUri">The graph to read into.</param>
        /// <param name="format"><see cref="RdfSerializationFormat.JsonLd"/>.</param>
        /// <param name="update"><c>true</c> to add to the graph, <c>false</c> to replace what it holds.</param>
        /// <param name="options">The contexts the document may refer to.</param>
        /// <returns>What <see cref="IStore.Read(string, Uri, RdfSerializationFormat, bool)"/> returns.</returns>
        /// <exception cref="ArgumentException">The format is not JSON-LD, or a context in the options is not one.</exception>
        /// <exception cref="NotSupportedException">The document refers to a context that is not in the options.</exception>
        public static Uri Read(this IStore store, string content, Uri graphUri, RdfSerializationFormat format, bool update, JsonLdReadOptions options)
        {
            if (store == null)
            {
                throw new ArgumentNullException(nameof(store));
            }

            RequireReadable(format, options);

            return store.Read(ToNTriples(Open(content), graphUri, options), graphUri, RdfSerializationFormat.NTriples, update);
        }

        /// <summary>
        /// Checks the options and the format before the document is opened, so a refused call leaves a stream as it
        /// was.
        /// </summary>
        private static void RequireReadable(RdfSerializationFormat format, JsonLdReadOptions options)
        {
            if (options == null)
            {
                throw new ArgumentNullException(nameof(options));
            }

            if (format != RdfSerializationFormat.JsonLd)
            {
                throw new ArgumentException(
                    $"JSON-LD read options apply to {nameof(RdfSerializationFormat.JsonLd)}, not to {format}.", nameof(format));
            }
        }

        private static TextReader Open(Stream stream, bool leaveOpen)
        {
            if (stream == null)
            {
                throw new ArgumentNullException(nameof(stream));
            }

            // leaveOpen has to reach the reader: a plain StreamReader closes the stream when it is disposed.
            return new StreamReader(stream, Encoding.UTF8, true, 1024, leaveOpen);
        }

        private static TextReader Open(string content)
        {
            if (content == null)
            {
                throw new ArgumentNullException(nameof(content));
            }

            return new StringReader(content);
        }

        /// <summary>
        /// Parses a JSON-LD document with the supplied contexts, and writes its triples as N-Triples.
        /// </summary>
        /// <remarks>
        /// Parsed into a graph named as the stores name the graph they parse a document into, so relative IRIs
        /// resolve as without options. Written by Trinity's own writer, which writes each term as it is (ADR-0057);
        /// dotNetRDF's would normalize IRIs.
        /// </remarks>
        private static string ToNTriples(TextReader reader, Uri graphUri, JsonLdReadOptions options)
        {
            using (reader)
            {
                JsonLdContextLoader loader = JsonLdContextLoader.For(options);

                using (var graph = new Graph(graphUri))
                using (var text = new StringWriter())
                {
                    loader.Parse(reader, new GraphHandler(graph));

                    RdfTextWriter.Write(text, graph.Triples, graph, RdfSerializationFormat.NTriples);

                    return text.ToString();
                }
            }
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
