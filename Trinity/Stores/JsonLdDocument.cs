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
using System.IO.Compression;
using System.Linq;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using VDS.RDF;
using VDS.RDF.JsonLd;
using VDS.RDF.Writing;

namespace Semiodesk.Trinity
{
    /// <summary>
    /// Writes a graph as JSON-LD with <see cref="JsonLdWriteOptions"/>: compacted against a context the caller
    /// supplies, in a stable order, and without fetching anything (ADR-0058).
    /// </summary>
    /// <remarks>
    /// <para>
    /// The expanded document comes from dotNetRDF's <see cref="JsonLdWriter"/> and the compaction from its
    /// <see cref="JsonLdProcessor"/>. Neither is given the defaults:
    /// </para>
    /// <list type="bullet">
    ///   <item>Native types are off, so <c>"07"^^xsd:integer</c> stays the text <c>07</c> with its datatype. On, it
    ///   would become the JSON number 7.</item>
    ///   <item>The processor's document loader serves only the documents in the options. Its default fetches every
    ///   URL a context names, over HTTP (#95).</item>
    /// </list>
    /// <para>
    /// The writer orders neither the values of a property nor the keys of a node, so the expanded document is
    /// sorted here before it is compacted. Blank nodes are relabeled by RDFC-1.0 first, because their labels come
    /// from the store and differ between two reads of the same graph. Where dotNetRDF cannot canonicalize them, they
    /// are numbered instead, and only then can two reads give different bytes.
    /// </para>
    /// </remarks>
    internal static class JsonLdDocument
    {
        #region Methods

        /// <summary>
        /// Writes the graph to a stream as JSON-LD, zipped if the format says so.
        /// </summary>
        /// <param name="stream">The stream to write to.</param>
        /// <param name="graph">The graph. Its name is not written.</param>
        /// <param name="format"><see cref="RdfSerializationFormat.JsonLd"/> or
        /// <see cref="RdfSerializationFormat.GZippedJsonLd"/>.</param>
        /// <param name="options">The context and how to write.</param>
        /// <param name="leaveOpen">Leaves the stream open after writing.</param>
        /// <exception cref="ArgumentException">The format is not JSON-LD, or the options cannot be used.</exception>
        public static void Write(Stream stream, IGraph graph, RdfSerializationFormat format, JsonLdWriteOptions options, bool leaveOpen)
        {
            if (stream == null)
            {
                throw new ArgumentNullException(nameof(stream));
            }

            RequireJsonLd(format);

            // Built before anything is written, so a refused context leaves the stream as it was.
            JToken document = Build(graph, options);

            if (StoreBase.GetUnzippedFormat(format) != format)
            {
                using (var zip = new GZipStream(stream, CompressionMode.Compress, leaveOpen))
                {
                    Save(zip, document, options, leaveOpen: true);
                }
            }
            else
            {
                Save(stream, document, options, leaveOpen);
            }
        }

        /// <summary>
        /// Refuses a format other than JSON-LD, before any query is sent for the triples.
        /// </summary>
        /// <param name="format">The requested format.</param>
        /// <exception cref="ArgumentException">The format is not JSON-LD.</exception>
        public static void RequireJsonLd(RdfSerializationFormat format)
        {
            if (StoreBase.GetUnzippedFormat(format) != RdfSerializationFormat.JsonLd)
            {
                throw new ArgumentException(
                    $"JSON-LD options apply to {nameof(RdfSerializationFormat.JsonLd)} and " +
                    $"{nameof(RdfSerializationFormat.GZippedJsonLd)}, not to {format}.", nameof(format));
            }
        }

        /// <summary>
        /// The JSON-LD document for a graph.
        /// </summary>
        /// <param name="graph">The graph.</param>
        /// <param name="options">The context and how to write.</param>
        /// <returns>The expanded document if no context is given, otherwise the compacted one.</returns>
        /// <exception cref="ArgumentException">The options cannot be used.</exception>
        public static JToken Build(IGraph graph, JsonLdWriteOptions options)
        {
            if (graph == null)
            {
                throw new ArgumentNullException(nameof(graph));
            }

            if (options == null)
            {
                throw new ArgumentNullException(nameof(options));
            }

            if (options.Context == null)
            {
                if (options.ContextUrl != null || options.Contexts.Count > 0)
                {
                    throw new ArgumentException(
                        $"{nameof(JsonLdWriteOptions.ContextUrl)} and {nameof(JsonLdWriteOptions.Contexts)} need a " +
                        $"{nameof(JsonLdWriteOptions.Context)}: the document is compacted against that context, which " +
                        "is not fetched.", nameof(options));
                }

                return Expand(graph);
            }

            // Each document is parsed before compaction starts. dotNetRDF wraps whatever a loader throws in a
            // message of its own, which would hide which document was not JSON.
            JObject published = ToContextDocument(options.Context, $"{nameof(JsonLdWriteOptions.Context)}");

            var documents = new Dictionary<string, JObject>(StringComparer.Ordinal);

            foreach (KeyValuePair<Uri, string> entry in options.Contexts)
            {
                documents[entry.Key.OriginalString] = ToContextDocument(entry.Value, $"The context for <{entry.Key.OriginalString}>");
            }

            if (options.ContextUrl != null)
            {
                documents[options.ContextUrl.OriginalString] = published;
            }

            string refused = null;

            RemoteDocument Load(Uri url, JsonLdLoaderOptions loaderOptions)
            {
                if (url != null && documents.TryGetValue(url.OriginalString, out JObject document))
                {
                    return new RemoteDocument { Document = document.DeepClone(), DocumentUrl = url };
                }

                refused = url?.OriginalString;

                throw new NotSupportedException($"<{refused}> was not supplied.");
            }

            var processorOptions = new JsonLdProcessorOptions
            {
                Ordered = true,
                CompactToRelative = false,
                DocumentLoader = Load
            };

            // Given as its URL, the context is named in the output by that URL, and loaded from the documents above.
            JToken context = options.ContextUrl != null
                ? (JToken)new JValue(options.ContextUrl.OriginalString)
                : published;

            JObject compacted;

            try
            {
                compacted = JsonLdProcessor.Compact(Expand(graph), context, processorOptions);
            }
            catch (JsonLdProcessorException e) when (refused != null)
            {
                throw new ArgumentException(
                    $"The JSON-LD context refers to <{refused}>, which is not among {nameof(JsonLdWriteOptions)}." +
                    $"{nameof(JsonLdWriteOptions.Contexts)}. Nothing is fetched over the network: add the document " +
                    "published at that URL.", nameof(options), e);
            }
            catch (JsonLdProcessorException e)
            {
                throw new ArgumentException($"The JSON-LD context cannot be used: {e.Message}", nameof(options), e);
            }

            return ContextFirst(compacted);
        }

        /// <summary>
        /// The graph as expanded JSON-LD, sorted, with canonical blank node labels.
        /// </summary>
        private static JArray Expand(IGraph graph)
        {
            // Unnamed, so the writer puts the nodes at the top rather than under the graph's name.
            var unnamed = new Graph();

            unnamed.Assert(graph.Triples);

            ITripleStore store = unnamed.Triples.Any(t => t.Nodes.Any(n => n.NodeType == NodeType.Blank))
                ? Relabel(unnamed)
                : Store(unnamed);

            var writer = new JsonLdWriter(new JsonLdWriterOptions
            {
                UseNativeTypes = false,
                UseRdfType = false,
                Ordered = true
            });

            return Sort(writer.SerializeStore(store));
        }

        /// <summary>
        /// The graph with its blank nodes relabeled: by RDFC-1.0 where dotNetRDF can, otherwise in order of
        /// appearance.
        /// </summary>
        /// <remarks>
        /// dotNetRDF gives up after 1000 recursions and throws a plain <see cref="Exception"/>. Blank nodes that look
        /// alike are what costs: a list of 100 equal items is enough, six blank nodes all linked to each other too.
        /// Such a graph is still written, because only the labels differ: the canonical ones are <c>c14n0</c>,
        /// <c>c14n1</c>, …, the fallback ones <c>b0</c>, <c>b1</c>, … The limit also bounds the work on a graph
        /// built to be expensive; it gave up within 60 ms on every shape measured.
        /// </remarks>
        private static ITripleStore Relabel(Graph graph)
        {
            var store = new TripleStore();

            try
            {
                foreach (IGraph canonical in new RdfCanonicalizer("SHA256").Canonicalize(Store(graph)).OutputDataset.Graphs)
                {
                    store.Add(canonical, true);
                }

                return store;
            }
            catch (Exception e) when (e.GetType() == typeof(Exception))
            {
                var numbered = new Graph();
                var labels = new Dictionary<INode, INode>();

                INode Label(INode node)
                {
                    if (node.NodeType != NodeType.Blank)
                    {
                        return node;
                    }

                    if (!labels.TryGetValue(node, out INode label))
                    {
                        label = numbered.CreateBlankNode("b" + labels.Count);

                        labels.Add(node, label);
                    }

                    return label;
                }

                foreach (Triple triple in graph.Triples)
                {
                    numbered.Assert(new Triple(Label(triple.Subject), triple.Predicate, Label(triple.Object)));
                }

                return Store(numbered);
            }
        }

        private static ITripleStore Store(IGraph graph)
        {
            var store = new TripleStore();

            store.Add(graph);

            return store;
        }

        /// <summary>
        /// Sorts the nodes by identifier, the keys of each node, and the values of each key.
        /// </summary>
        /// <remarks>
        /// The values of a key are a set in RDF, so their order carries nothing. The items of an
        /// <c>@list</c> are ordered and are not touched: the list object is sorted as one value.
        /// </remarks>
        private static JArray Sort(JArray expanded)
        {
            IEnumerable<JObject> nodes = expanded
                .Children<JObject>()
                .Select(SortNode)
                .OrderBy(n => (string)n["@id"], StringComparer.Ordinal);

            return new JArray(nodes);
        }

        private static JObject SortNode(JObject node)
        {
            var sorted = new JObject();

            foreach (JProperty property in node.Properties().OrderBy(p => p.Name, StringComparer.Ordinal))
            {
                if (property.Value is JArray values)
                {
                    sorted.Add(property.Name, new JArray(values.OrderBy(v => v.ToString(Formatting.None), StringComparer.Ordinal)));
                }
                else
                {
                    sorted.Add(property.Name, property.Value);
                }
            }

            return sorted;
        }

        /// <summary>
        /// The compacted document with its context first, where a reader expects it.
        /// </summary>
        private static JObject ContextFirst(JObject compacted)
        {
            if (!compacted.TryGetValue("@context", out JToken context))
            {
                return compacted;
            }

            var result = new JObject { ["@context"] = context };

            foreach (JProperty property in compacted.Properties().Where(p => p.Name != "@context"))
            {
                result.Add(property.Name, property.Value);
            }

            return result;
        }

        /// <summary>
        /// Parses a context, or a document holding one, into a document holding it under <c>@context</c>.
        /// </summary>
        /// <param name="text">JSON text.</param>
        /// <param name="what">Names the text in an error.</param>
        private static JObject ToContextDocument(string text, string what)
        {
            if (text == null)
            {
                throw new ArgumentException($"{what} is null.");
            }

            JToken token;

            // Neither dates nor numbers are converted: a context is copied into the output as it is.
            using (var reader = new JsonTextReader(new StringReader(text))
            {
                DateParseHandling = DateParseHandling.None,
                FloatParseHandling = FloatParseHandling.Decimal
            })
            {
                try
                {
                    token = JToken.ReadFrom(reader);

                    if (reader.Read())
                    {
                        throw new ArgumentException($"{what} holds more than one JSON value.");
                    }
                }
                catch (JsonReaderException e)
                {
                    throw new ArgumentException($"{what} is not JSON: {e.Message}", e);
                }
            }

            switch (token)
            {
                case JObject document when document.ContainsKey("@context"):
                    return document;

                case JObject _:
                case JArray _:
                    return new JObject { ["@context"] = token };

                default:
                    throw new ArgumentException(
                        $"{what} must be a JSON object or a list, not {token.Type}. A context named by its URL goes " +
                        $"in {nameof(JsonLdWriteOptions.Contexts)}.");
            }
        }

        /// <summary>
        /// Writes the document as UTF-8 without a byte order mark.
        /// </summary>
        private static void Save(Stream stream, JToken document, JsonLdWriteOptions options, bool leaveOpen)
        {
            // The line break is fixed, or Windows and Linux would write the same graph as different bytes.
            var writer = new StreamWriter(stream, new UTF8Encoding(false), 4096, leaveOpen) { NewLine = "\n" };

            try
            {
                using (var json = new JsonTextWriter(writer) { CloseOutput = false })
                {
                    json.Formatting = options.Indented ? Formatting.Indented : Formatting.None;

                    document.WriteTo(json);
                }

                writer.Flush();
            }
            finally
            {
                writer.Dispose();
            }
        }

        #endregion
    }
}
