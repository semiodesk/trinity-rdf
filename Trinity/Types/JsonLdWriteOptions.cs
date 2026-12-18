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
    /// How a graph is written as JSON-LD: the context to compact it against, and where that context is published.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Without a <see cref="Context"/>, the document is expanded JSON-LD, as
    /// <see cref="RdfSerializationFormat.JsonLd"/> writes it without options, but in a stable order.
    /// </para>
    /// <para>
    /// The output is the same RDF, whatever the context: a literal keeps its text, its datatype and its language,
    /// and reading the document with the same context gives back the same graph. The same graph always gives the
    /// same bytes, whatever the order of its triples and the labels of its blank nodes (ADR-0058).
    /// </para>
    /// <para>
    /// Nothing is fetched over the network. Every context document the output depends on is given here, and a
    /// context that refers to any other URL is refused.
    /// </para>
    /// </remarks>
    public sealed class JsonLdWriteOptions
    {
        #region Members

        /// <summary>
        /// The context to compact against, as JSON text.
        /// </summary>
        /// <remarks>
        /// Either a context, such as <c>{ "name": "http://xmlns.com/foaf/0.1/name" }</c>, or a document holding one
        /// under <c>@context</c>, such as the file published at <see cref="ContextUrl"/>. A context that is a list
        /// is accepted in both forms as well. <c>null</c> for expanded output.
        /// </remarks>
        public string Context { get; set; }

        /// <summary>
        /// The URL at which <see cref="Context"/> is published, or <c>null</c>.
        /// </summary>
        /// <remarks>
        /// If set, the document names this URL as its <c>@context</c> and does not include the context itself.
        /// A reader then needs the context from that URL, so it must be the same as <see cref="Context"/>. It is
        /// not fetched.
        /// </remarks>
        public Uri ContextUrl { get; set; }

        /// <summary>
        /// The documents for every other URL the context refers to, by URL.
        /// </summary>
        /// <remarks>
        /// A context can import others by URL, for example <c>[ "https://schema.org/", { … } ]</c>. Each one must
        /// be given here, as JSON text. A URL that is missing is refused, and the message names it.
        /// URLs are matched as they are spelled, fragment included (ADR-0025).
        /// </remarks>
        public IDictionary<Uri, string> Contexts { get; } = new Dictionary<Uri, string>(SpellingComparer.Instance);

        /// <summary>
        /// Indents the document. <c>true</c> by default.
        /// </summary>
        public bool Indented { get; set; } = true;

        #endregion

        #region Types

        /// <summary>
        /// Compares URLs by their spelling. <see cref="Uri.Equals(object)"/> ignores the fragment.
        /// </summary>
        private sealed class SpellingComparer : IEqualityComparer<Uri>
        {
            public static readonly SpellingComparer Instance = new SpellingComparer();

            public bool Equals(Uri x, Uri y)
            {
                return string.Equals(x?.OriginalString, y?.OriginalString, StringComparison.Ordinal);
            }

            public int GetHashCode(Uri uri)
            {
                return uri == null ? 0 : StringComparer.Ordinal.GetHashCode(uri.OriginalString);
            }
        }

        #endregion
    }
}
