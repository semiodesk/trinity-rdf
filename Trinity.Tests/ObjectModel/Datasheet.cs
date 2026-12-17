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

namespace Semiodesk.Trinity.Tests
{
    /// <summary>
    /// A generator-authored mapped class over <c>xsd:anyURI</c> data (ADR-0053): a URI held as a value,
    /// next to an IRI naming a resource.
    /// </summary>
    [RdfClass("semio:test:Datasheet")]
    public partial class Datasheet : Resource
    {
        public Datasheet(Uri uri) : base(uri) { }

        [RdfProperty("semio:test:location")]
        public partial AnyUri Location { get; set; }

        [RdfProperty("semio:test:mirror")]
        public partial List<AnyUri> Mirrors { get; set; }

        [RdfProperty("semio:test:publisher")]
        public partial UriRef Publisher { get; set; }

        [RdfProperty("semio:test:seeAlso")]
        public partial List<UriRef> SeeAlso { get; set; }
    }
}
