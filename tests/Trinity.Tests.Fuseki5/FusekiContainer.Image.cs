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

using DotNet.Testcontainers.Builders;

namespace Semiodesk.Trinity.Tests.Fuseki
{
    public partial class FusekiContainer
    {
        /// <summary>
        /// The server this project tests: Apache Jena Fuseki 5, which implements RDF 1.1 and the RDF-star draft of 2021.
        /// </summary>
        /// <remarks>
        /// 5.1.0 is the oldest version Trinity works with. Jena 4 answers HTTP 500 "Not a valid UUID string" to
        /// any query naming a <c>urn:uuid:</c> IRI, which is what <c>Model.CreateResource()</c> mints by default
        /// (ADR-0043).
        /// </remarks>
        private static ContainerBuilder CreateBuilder()
        {
            return new ContainerBuilder("stain/jena-fuseki:5.1.0");
        }
    }
}
