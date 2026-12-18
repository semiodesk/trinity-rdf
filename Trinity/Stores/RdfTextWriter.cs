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
using System.Text;
using VDS.RDF;
using VDS.RDF.Writing;

namespace Semiodesk.Trinity
{
    /// <summary>
    /// Writes triples as Turtle, N3, TriG, N-Triples or N-Quads, stating exactly the terms it is given.
    /// </summary>
    /// <remarks>
    /// <para>
    /// dotNetRDF's writers for these formats change terms, and offer no way to replace only the part that
    /// does (ADR-0057). They write an IRI from its normalized form, so <c>http://example.org:80/a</c>
    /// becomes another resource; a decimal without a fraction as a bare <c>5</c>, which is an integer; and
    /// a blank node that links to itself as two nodes. Their search for lists to abbreviate does not end,
    /// or ends the process, for a list that runs in a circle.
    /// </para>
    /// <para>
    /// So nothing is abbreviated here that could be read as something else: a typed value always carries
    /// its datatype, a blank node always its label, and a prefix is used only where it spells the IRI
    /// letter for letter.
    /// </para>
    /// </remarks>
    internal sealed class RdfTextWriter
    {
        #region Members

        private const string RdfType = "http://www.w3.org/1999/02/22-rdf-syntax-ns#type";

        private const string XsdString = "http://www.w3.org/2001/XMLSchema#string";

        private readonly TextWriter _writer;

        private readonly RdfSerializationFormat _format;

        /// <summary>
        /// Prefixes and the namespaces they stand for, the longest namespace first.
        /// </summary>
        private readonly KeyValuePair<string, string>[] _prefixes = { };

        private readonly Dictionary<string, string> _blankNodes = new Dictionary<string, string>(StringComparer.Ordinal);

        #endregion

        #region Constructors

        private RdfTextWriter(TextWriter writer, RdfSerializationFormat format, INamespaceMapper namespaces)
        {
            _writer = writer;
            _format = format;

            if (IsGrouped(format))
            {
                _prefixes = namespaces.Prefixes
                    .Where(IsPrefix)
                    .Select(p => new KeyValuePair<string, string>(p, namespaces.GetNamespaceUri(p).OriginalString))
                    .OrderByDescending(p => p.Value.Length)
                    .ThenBy(p => p.Key, StringComparer.Ordinal)
                    .ToArray();
            }
        }

        #endregion

        #region Methods

        /// <summary>
        /// Indicates if a format is one of the five this class writes.
        /// </summary>
        internal static bool CanWrite(RdfSerializationFormat format)
        {
            return IsGrouped(format) || format == RdfSerializationFormat.NTriples || format == RdfSerializationFormat.NQuads;
        }

        /// <summary>
        /// Indicates if a format states a subject once for all of its triples and knows prefixes.
        /// </summary>
        private static bool IsGrouped(RdfSerializationFormat format)
        {
            return format == RdfSerializationFormat.Turtle || format == RdfSerializationFormat.N3 || format == RdfSerializationFormat.Trig;
        }

        /// <summary>
        /// Writes the triples as one document.
        /// </summary>
        /// <param name="writer">Receives the document. It is neither flushed nor closed.</param>
        /// <param name="triples">The triples to write.</param>
        /// <param name="header">Supplies the prefixes, the base URI and the graph's name. Its triples are
        /// not read: a graph merges IRIs that differ only in spelling, so the caller may hold more.</param>
        /// <param name="format">One of the formats <see cref="CanWrite"/> accepts.</param>
        internal static void Write(TextWriter writer, IEnumerable<Triple> triples, IGraph header, RdfSerializationFormat format)
        {
            var document = new RdfTextWriter(writer, format, header.NamespaceMap);

            if (!IsGrouped(format))
            {
                string name = format == RdfSerializationFormat.NQuads && header.Name != null
                    ? document.Term(header.Name) + " ."
                    : ".";

                foreach (Triple triple in triples)
                {
                    document.WriteStatement(triple, name);
                }

                return;
            }

            // TriG is written without a base, as before. No IRI is shortened with it in any format.
            if (header.BaseUri != null && format != RdfSerializationFormat.Trig)
            {
                writer.Write($"@base {Iri(header.BaseUri.OriginalString)} .\n\n");
            }

            foreach (var prefix in document._prefixes.OrderBy(p => p.Key, StringComparer.Ordinal))
            {
                writer.Write($"@prefix {prefix.Key}: {Iri(prefix.Value)} .\n");
            }

            writer.Write("\n");

            if (format == RdfSerializationFormat.Trig)
            {
                writer.Write(header.Name != null ? document.Term(header.Name) + " {\n" : "{\n");
            }

            document.WriteGrouped(triples);

            if (format == RdfSerializationFormat.Trig)
            {
                writer.Write("}\n");
            }
        }

        private void WriteStatement(Triple triple, string end)
        {
            _writer.Write(Term(triple.Subject));
            _writer.Write(' ');
            _writer.Write(Term(triple.Predicate));
            _writer.Write(' ');
            _writer.Write(Term(triple.Object));
            _writer.Write(' ');
            _writer.Write(end);
            _writer.Write('\n');
        }

        private void WriteGrouped(IEnumerable<Triple> triples)
        {
            Triple[] sorted = triples.ToArray();

            Array.Sort(sorted, ExactComparer.Instance);

            Triple last = null;

            foreach (Triple triple in sorted)
            {
                bool sameSubject = last != null && ExactComparer.Instance.Compare(last.Subject, triple.Subject) == 0;
                bool samePredicate = sameSubject && ExactComparer.Instance.Compare(last.Predicate, triple.Predicate) == 0;

                if (!sameSubject)
                {
                    _writer.Write(last == null ? "" : " .\n\n");
                    _writer.Write(Term(triple.Subject));
                    _writer.Write(' ');
                }
                else if (!samePredicate)
                {
                    _writer.Write(" ;\n    ");
                }

                _writer.Write(samePredicate ? " ,\n        " : Verb(triple.Predicate) + " ");
                _writer.Write(Term(triple.Object));

                last = triple;
            }

            _writer.Write(last == null ? "" : " .\n");
        }

        private string Verb(INode predicate)
        {
            return predicate is IUriNode iri && iri.Uri.OriginalString == RdfType ? "a" : Term(predicate);
        }

        private string Term(INode node)
        {
            switch (node)
            {
                case IUriNode iri:
                    return PrefixedIri(iri.Uri.OriginalString);

                case ILiteralNode literal:
                    return Literal(literal);

                case IBlankNode blank:
                    return BlankNode(blank);

                case ITripleNode quoted when _format == RdfSerializationFormat.Trig:
                    return $"<< {Term(quoted.Triple.Subject)} {Term(quoted.Triple.Predicate)} {Term(quoted.Triple.Object)} >>";

                case IGraphLiteralNode formula when _format == RdfSerializationFormat.N3:
                    return "{ " + string.Concat(formula.SubGraph.Triples.Select(
                        t => $"{Term(t.Subject)} {Term(t.Predicate)} {Term(t.Object)} . ")) + "}";

                case IVariableNode variable when _format == RdfSerializationFormat.N3:
                    return "?" + variable.VariableName;

                default:
                    throw new RdfOutputException($"A term of the kind {node.NodeType} cannot be written as {_format}.");
            }
        }

        private string Literal(ILiteralNode literal)
        {
            string text = SparqlSerializer.SerializeString(literal.Value);

            if (!string.IsNullOrEmpty(literal.Language))
            {
                return text + "@" + LangString.NormalizeLanguage(literal.Language, nameof(literal));
            }

            string datatype = literal.DataType?.OriginalString ?? XsdString;

            return datatype == XsdString ? text : text + "^^" + PrefixedIri(datatype);
        }

        /// <summary>
        /// The label of a blank node, numbered in the order they appear.
        /// </summary>
        /// <remarks>
        /// Not the node's own identifier: that is whatever a parser or a store made up, and need not be
        /// allowed as a label.
        /// </remarks>
        private string BlankNode(IBlankNode node)
        {
            if (!_blankNodes.TryGetValue(node.InternalID, out string label))
            {
                label = "_:b" + _blankNodes.Count;
                _blankNodes.Add(node.InternalID, label);
            }

            return label;
        }

        private string PrefixedIri(string iri)
        {
            foreach (var prefix in _prefixes)
            {
                if (iri.StartsWith(prefix.Value, StringComparison.Ordinal) && IsName(iri, prefix.Value.Length))
                {
                    return prefix.Key + ":" + iri.Substring(prefix.Value.Length);
                }
            }

            return Iri(iri);
        }

        /// <summary>
        /// An IRI between angle brackets, spelled as it is.
        /// </summary>
        /// <remarks>
        /// A single resource is checked before it gets here, so an IRI with a character the grammar
        /// forbids comes from a whole graph: dotNetRDF's N-Triples parser accepts one. It is written with
        /// an escape rather than refused, because one such IRI would otherwise make the graph impossible to
        /// export, and an escape does not change the IRI. SPARQL has no such way out: there the escape is
        /// decoded before the query is parsed, which is why <see cref="SparqlSerializer.SerializeIriRef"/>
        /// has to refuse (ADR-0052).
        /// </remarks>
        private static string Iri(string iri)
        {
            if (SparqlSerializer.IsWritableIri(iri))
            {
                return "<" + iri + ">";
            }

            var text = new StringBuilder("<");

            foreach (char c in iri)
            {
                if (SparqlSerializer.IsWritableIri(c.ToString()))
                {
                    text.Append(c);
                }
                else
                {
                    text.Append("\\u").Append(((int)c).ToString("X4"));
                }
            }

            return text.Append('>').ToString();
        }

        private static bool IsPrefix(string prefix)
        {
            return prefix.Length == 0 || (prefix[0] != '_' && IsName(prefix, 0));
        }

        /// <summary>
        /// Indicates if the rest of a text is a name every one of the formats reads without an escape.
        /// </summary>
        /// <remarks>
        /// Narrower than Turtle's grammar, which also allows dots, colons and escapes. An IRI that does not
        /// qualify is written in full, so nothing is lost but a few characters.
        /// </remarks>
        private static bool IsName(string text, int start)
        {
            for (int i = start; i < text.Length; i++)
            {
                char c = text[i];

                bool letter = (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') || c == '_';

                if (!letter && (i == start || !((c >= '0' && c <= '9') || c == '-')))
                {
                    return false;
                }
            }

            return text.Length > start;
        }

        #endregion

        /// <summary>
        /// Orders triples so that equal subjects and predicates meet, and tells IRIs apart by their spelling.
        /// </summary>
        /// <remarks>
        /// dotNetRDF's own comparers normalize an IRI, so two resources would be written under the name of
        /// the first.
        /// </remarks>
        internal sealed class ExactComparer : IComparer<INode>, IComparer<Triple>
        {
            internal static readonly ExactComparer Instance = new ExactComparer();

            private ExactComparer() { }

            public int Compare(Triple x, Triple y)
            {
                int result = Compare(x.Subject, y.Subject);

                if (result == 0)
                {
                    result = Compare(x.Predicate, y.Predicate);
                }

                return result != 0 ? result : Compare(x.Object, y.Object);
            }

            public int Compare(INode x, INode y)
            {
                if (ReferenceEquals(x, y))
                {
                    return 0;
                }

                if (x.NodeType != y.NodeType)
                {
                    return x.NodeType.CompareTo(y.NodeType);
                }

                switch (x)
                {
                    case IUriNode iri:
                        return string.CompareOrdinal(iri.Uri.OriginalString, ((IUriNode)y).Uri.OriginalString);

                    case IBlankNode blank:
                        return string.CompareOrdinal(blank.InternalID, ((IBlankNode)y).InternalID);

                    case ILiteralNode literal:
                        return Compare(literal, (ILiteralNode)y);

                    default:
                        return x.CompareTo(y);
                }
            }

            private static int Compare(ILiteralNode x, ILiteralNode y)
            {
                int result = string.CompareOrdinal(x.Value, y.Value);

                if (result == 0)
                {
                    result = string.CompareOrdinal(x.Language, y.Language);
                }

                return result != 0
                    ? result
                    : string.CompareOrdinal(x.DataType?.OriginalString, y.DataType?.OriginalString);
            }
        }
    }
}
