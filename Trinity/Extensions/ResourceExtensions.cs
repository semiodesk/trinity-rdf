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
using System.Linq;
using Semiodesk.Trinity.Extensions;
using VDS.RDF;

namespace Semiodesk.Trinity
{
    /// <summary>
    /// Serializes a single resource in any of the supported RDF formats.
    /// </summary>
    public static class ResourceExtensions
    {
        /// <summary>
        /// Writes the resource's own triples to the given stream.
        /// </summary>
        /// <remarks>
        /// <para>
        /// The document holds what <see cref="IResource.ListValues(bool)"/> reports: mapped and unmapped
        /// values alike, as they are now, committed or not. A linked resource appears as a link and
        /// nothing more, the same rule <see cref="ITransactional.Commit"/> follows; write it as well if
        /// its values are needed. No store is queried.
        /// </para>
        /// <para>
        /// Blank nodes are written as blank nodes, under labels that mean something only inside the
        /// document.
        /// </para>
        /// <para>
        /// A literal is written as <see cref="ITransactional.Commit"/> would write it. A value read from the store
        /// and not changed since is written as the store held it, also where its .NET value would be written
        /// otherwise: an <c>xsd:integer</c> read into an <c>int</c> stays an <c>xsd:integer</c>. A value set or
        /// changed is written with the datatype of its .NET type.
        /// </para>
        /// <para>
        /// IRIs are written exactly as they are spelled. RDF/XML and RDF/JSON cannot do that for an IRI that
        /// is not in its normalized form, such as <c>http://example.org:80/a</c>, and refuse it.
        /// </para>
        /// </remarks>
        /// <param name="resource">The resource to serialize.</param>
        /// <param name="stream">The stream to write to.</param>
        /// <param name="format">The serialization format.</param>
        /// <param name="namespaces">Defines namespace to prefix mappings for the output.</param>
        /// <param name="baseUri">Base URI for shortening URIs in formats that support it.</param>
        /// <param name="leaveOpen">Indicates if the stream should be left open after writing completes.</param>
        /// <exception cref="ArgumentException">The resource holds a value of a type RDF has no term for.</exception>
        /// <exception cref="NotSupportedException">
        /// The resource holds an IRI that cannot be written verbatim, in any format or in this one; or, for
        /// RDF/XML, RDF/JSON and JSON-LD, two links that differ only in how the IRI is spelled.
        /// </exception>
        public static void Write(this IResource resource, Stream stream, RdfSerializationFormat format, INamespaceMap namespaces = null, Uri baseUri = null, bool leaveOpen = false)
        {
            if (stream == null)
            {
                throw new ArgumentNullException(nameof(stream));
            }

            ICollection<Triple> triples = resource.GetTriples();

            // The text formats write the triples themselves, the others from a graph.
            IGraph graph = RdfTextWriter.CanWrite(StoreBase.GetUnzippedFormat(format))
                ? new Graph()
                : ToGraph(triples, format);

            if (namespaces != null)
            {
                graph.NamespaceMap.ImportNamespaces(namespaces);
            }

            if (baseUri != null)
            {
                graph.BaseUri = baseUri;
            }

            StoreBase.WriteGraph(stream, graph, triples, format, leaveOpen);
        }

        /// <summary>
        /// Writes the resource's own triples as JSON-LD, compacted against the context in the options.
        /// </summary>
        /// <remarks>
        /// The triples are the ones <see cref="Write(IResource, Stream, RdfSerializationFormat, INamespaceMap, Uri, bool)"/>
        /// writes, with its refusals for JSON-LD: an IRI that cannot be written verbatim, and two links that differ
        /// only in how the IRI is spelled (ADR-0057). The context only decides how they are spelled in JSON
        /// (ADR-0058).
        /// </remarks>
        /// <param name="resource">The resource to serialize.</param>
        /// <param name="stream">The stream to write to.</param>
        /// <param name="format"><see cref="RdfSerializationFormat.JsonLd"/> or
        /// <see cref="RdfSerializationFormat.GZippedJsonLd"/>.</param>
        /// <param name="options">The context, and how to write.</param>
        /// <param name="leaveOpen">Leaves the stream open after writing.</param>
        /// <exception cref="ArgumentException">The format is not JSON-LD, the resource holds a value of a type RDF
        /// has no term for, or the context refers to a URL whose document is not in
        /// <see cref="JsonLdWriteOptions.Contexts"/>.</exception>
        /// <exception cref="NotSupportedException">The resource holds an IRI that cannot be written verbatim, or two
        /// links that differ only in how the IRI is spelled.</exception>
        public static void Write(this IResource resource, Stream stream, RdfSerializationFormat format, JsonLdWriteOptions options, bool leaveOpen = false)
        {
            JsonLdExtensions.Require(stream, format, options);

            IGraph graph = ToGraph(resource.GetTriples(), format);

            JsonLdDocument.Write(stream, graph, format, options, leaveOpen);
        }

        /// <summary>
        /// The triples as a graph, for a format dotNetRDF writes.
        /// </summary>
        /// <remarks>
        /// Refuses what would come out as another resource. The RDF/XML and RDF/JSON writers normalize
        /// every IRI. A graph compares IRIs in their normalized form, so of two links that differ only in
        /// spelling it keeps the first and drops the other without an error.
        /// </remarks>
        private static IGraph ToGraph(IEnumerable<Triple> triples, RdfSerializationFormat format)
        {
            const string advice = "Turtle, TriG, N3, N-Triples and N-Quads can hold it.";

            bool normalizes = StoreBase.GetUnzippedFormat(format) != RdfSerializationFormat.JsonLd;

            var graph = new Graph();

            foreach (Triple triple in triples)
            {
                foreach (IUriNode node in triple.Nodes.OfType<IUriNode>())
                {
                    if (normalizes && node.Uri.AbsoluteUri != node.Uri.OriginalString)
                    {
                        throw new NotSupportedException(
                            $"The IRI <{node.Uri.OriginalString}> cannot be written as {format}: the document would "
                            + $"name <{node.Uri.AbsoluteUri}>, which is another resource. {advice}");
                    }
                }

                if (!graph.Assert(triple))
                {
                    throw new NotSupportedException(
                        $"The resource cannot be written as {format}: the triple {triple} differs from another one "
                        + $"only in how an IRI is spelled, and one of the two would be lost. {advice}");
                }
            }

            return graph;
        }

        /// <summary>
        /// The resource's own triples, each one once.
        /// </summary>
        /// <remarks>
        /// Reads <c>ListValues()</c>, not <c>ListValues(forSerialization: true)</c>: despite its name the
        /// flag leaves the unmapped values out, and a resource is open (ADR-0017).
        /// </remarks>
        internal static ICollection<Triple> GetTriples(this IResource resource)
        {
            if (resource == null)
            {
                throw new ArgumentNullException(nameof(resource));
            }

            var triples = new SortedSet<Triple>(RdfTextWriter.ExactComparer.Instance);
            var factory = new NodeFactory();
            var blankNodes = new Dictionary<string, INode>(StringComparer.Ordinal);

            INode subject = CreateNode(factory, blankNodes, resource.Uri);

            // A literal the store holds in another form than Trinity's is written as it is stored, as Commit()
            // writes it (ADR-0056). Only a resource read from a store has such records.
            StoredTerms stored = (resource as Resource)?.StoredTerms;

            foreach (Tuple<Property, object> value in resource.ListValues())
            {
                if (value.Item2 == null)
                {
                    continue;
                }

                INode predicate = CreateNode(factory, blankNodes, value.Item1.Uri);

                IEnumerable<object> terms = stored == null
                    ? new[] { value.Item2 }
                    : StoredTerms.GetWrittenTerms(stored, new HeldValue(value.Item1, value.Item2), value.Item2);

                foreach (object term in terms)
                {
                    triples.Add(new Triple(subject, predicate, CreateNode(factory, blankNodes, term)));
                }
            }

            return triples;
        }

        /// <summary>
        /// The RDF term for a value.
        /// </summary>
        /// <remarks>
        /// The counterpart of <see cref="SparqlSerializer.SerializeValue"/>, which writes the same term as
        /// SPARQL text, and it must decide every value the same way, or a document says something other
        /// than what <c>Commit()</c> stores. <c>ResourceSerializationTest</c> compares the two for every
        /// type <see cref="XsdTypeMapper"/> knows.
        /// </remarks>
        private static INode CreateNode(INodeFactory factory, Dictionary<string, INode> blankNodes, object value)
        {
            switch (value)
            {
                case string text:
                    return factory.CreateLiteralNode(text);

                case LangString text:
                    return factory.CreateLiteralNode(text.Value, text.Language);

                case TypedLiteral literal:
                    SparqlSerializer.RequireWritableIri(literal.Datatype);

                    // Not the UriRef itself, for the reason StoreBase.Write gives for its statements.
                    return factory.CreateLiteralNode(literal.Value, new Uri(literal.Datatype.OriginalString));

                case Uri uri:
                    return CreateNode(factory, blankNodes, uri);

                case IResource resource:
                    return CreateNode(factory, blankNodes, resource.Uri);

                case IModel model:
                    return CreateNode(factory, blankNodes, model.Uri);
            }

            Type type = value.GetType();

            if (!XsdTypeMapper.HasXsdTypeUri(type))
            {
                throw new ArgumentException($"No serializer available for object of type {type}.", nameof(value));
            }

            return factory.CreateLiteralNode(XsdTypeMapper.SerializeObject(value), XsdTypeMapper.GetXsdTypeUri(type));
        }

        /// <summary>
        /// The node for an identifier: a blank node, or an IRI exactly as it is spelled.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Asks <see cref="UriExtensions.IsBlankId(Uri)"/>, where <see cref="SparqlSerializer.SerializeUri"/>
        /// goes by the spelling, because the two texts have different readers. A query is read by the store
        /// that issued the identifier, so Virtuoso's <c>nodeID://b10000</c> has to reach it in brackets. A
        /// document is read by anyone, and there the same text would be a global IRI naming nothing.
        /// </para>
        /// <para>
        /// An IRI holding a character an IRI may not contain is refused. dotNetRDF would percent-encode it,
        /// and the document would then describe a different resource (ADR-0052).
        /// </para>
        /// </remarks>
        private static INode CreateNode(INodeFactory factory, Dictionary<string, INode> blankNodes, Uri uri)
        {
            if (uri == null)
            {
                throw new ArgumentNullException(nameof(uri));
            }

            if (!uri.IsBlankId())
            {
                SparqlSerializer.RequireWritableIri(uri);

                return factory.CreateUriNode(uri);
            }

            if (!blankNodes.TryGetValue(uri.OriginalString, out INode node))
            {
                node = factory.CreateBlankNode();
                blankNodes.Add(uri.OriginalString, node);
            }

            return node;
        }
    }
}
