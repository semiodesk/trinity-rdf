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
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using VDS.RDF;
using VDS.RDF.JsonLd;
using VDS.RDF.Parsing;

namespace Semiodesk.Trinity
{
    /// <summary>
    /// Serves dotNetRDF's JSON-LD processor the context documents a caller supplied, and refuses every other URL, so
    /// that neither reading nor writing JSON-LD fetches anything (ADR-0058, ADR-0060).
    /// </summary>
    /// <remarks>
    /// Without a document loader, dotNetRDF fetches every remote context a document names over HTTP, up to ten per
    /// document, following redirects. A document from an untrusted source then decided where the reading machine
    /// sent requests, and how the document was read (#95).
    /// </remarks>
    internal sealed class JsonLdContextLoader
    {
        #region Members

        private readonly Dictionary<string, JObject> _documents = new Dictionary<string, JObject>(StringComparer.Ordinal);

        /// <summary>
        /// The URL the processor asked for and was refused, as it was spelled, or <c>null</c>.
        /// </summary>
        public string Refused { get; private set; }

        #endregion

        #region Methods

        /// <summary>
        /// A loader serving the contexts of read options, each parsed now, so a malformed one is named before reading.
        /// </summary>
        /// <param name="options">The options, or <c>null</c> for none.</param>
        /// <exception cref="ArgumentException">A context is not JSON, or not a context.</exception>
        public static JsonLdContextLoader For(JsonLdReadOptions options)
        {
            var loader = new JsonLdContextLoader();

            if (options != null)
            {
                foreach (KeyValuePair<Uri, string> entry in options.Contexts)
                {
                    loader.Add(entry.Key, ToContextDocument(entry.Value, $"The context for <{entry.Key.OriginalString}>"));
                }
            }

            return loader;
        }

        /// <summary>
        /// Serves a document at a URL, matched as it is spelled.
        /// </summary>
        public void Add(Uri url, JObject document)
        {
            _documents[url.OriginalString] = document;
        }

        /// <summary>
        /// The processor's document loader: a supplied document, or a refusal.
        /// </summary>
        /// <remarks>
        /// dotNetRDF wraps whatever a loader throws in an exception of its own, so the URL is kept in
        /// <see cref="Refused"/> for the caller's message.
        /// </remarks>
        public RemoteDocument Load(Uri url, JsonLdLoaderOptions options)
        {
            if (url != null && _documents.TryGetValue(url.OriginalString, out JObject document))
            {
                return new RemoteDocument { Document = document.DeepClone(), DocumentUrl = url };
            }

            Refused = url?.OriginalString;

            throw new NotSupportedException($"<{Refused}> was not supplied.");
        }

        /// <summary>
        /// Parses a JSON-LD document into a handler, with only the supplied contexts.
        /// </summary>
        /// <param name="reader">The document.</param>
        /// <param name="handler">Receives the triples of every graph in the document.</param>
        /// <exception cref="NotSupportedException">The document refers to a context that was not supplied.</exception>
        public void Parse(TextReader reader, IRdfHandler handler)
        {
            try
            {
                new JsonLdParser(new JsonLdProcessorOptions { DocumentLoader = Load }).Load(handler, reader);
            }
            catch (Exception e) when (Refused != null)
            {
                throw new NotSupportedException(
                    $"The JSON-LD document refers to the context <{Refused}>, which is not fetched: reading JSON-LD never " +
                    $"sends a request (ADR-0060). Supply the document published at that URL in {nameof(JsonLdReadOptions)}." +
                    $"{nameof(JsonLdReadOptions.Contexts)}.", e);
            }
        }

        /// <summary>
        /// Parses a context, or a document holding one, into a document holding it under <c>@context</c>.
        /// </summary>
        /// <param name="text">JSON text.</param>
        /// <param name="what">Names the text in an error.</param>
        /// <exception cref="ArgumentException">The text is not JSON, or not a context.</exception>
        public static JObject ToContextDocument(string text, string what)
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
                        "in the options' Contexts, under that URL.");
            }
        }

        #endregion

        #region Types

        /// <summary>
        /// Compares URLs by their spelling. <see cref="Uri.Equals(object)"/> ignores the fragment (ADR-0025).
        /// </summary>
        internal sealed class SpellingComparer : IEqualityComparer<Uri>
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
