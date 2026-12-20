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
    /// The context documents a JSON-LD document may refer to by URL when it is read.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Reading JSON-LD never fetches anything (ADR-0060). A document that names a remote context, such as
    /// <c>{ "@context": "https://schema.org/", … }</c>, is read only if that context is given here, and refused
    /// otherwise, naming the URL. Without that, a document from an untrusted source decided which addresses the
    /// reading machine sent requests to, and how the document was read.
    /// </para>
    /// <para>
    /// A document written with <see cref="JsonLdWriteOptions.ContextUrl"/> names the context by that URL. To read it
    /// back, give the same context under the same URL:
    /// </para>
    /// <code>
    /// var options = new JsonLdReadOptions();
    /// options.Contexts[writeOptions.ContextUrl] = writeOptions.Context;
    /// model.Read(stream, RdfSerializationFormat.JsonLd, false, options);
    /// </code>
    /// </remarks>
    public sealed class JsonLdReadOptions
    {
        #region Members

        /// <summary>
        /// The context documents, as JSON text, by the URL a document names them with.
        /// </summary>
        /// <remarks>
        /// Each is a context or a document holding one under <c>@context</c>, as
        /// <see cref="JsonLdWriteOptions.Context"/> takes it. A context that imports another by URL needs that one
        /// here as well. URLs are matched as they are spelled, fragment included (ADR-0025): <c>https://schema.org</c>
        /// and <c>https://schema.org/</c> are two entries.
        /// </remarks>
        public IDictionary<Uri, string> Contexts { get; } = new Dictionary<Uri, string>(JsonLdContextLoader.SpellingComparer.Instance);

        #endregion
    }
}
