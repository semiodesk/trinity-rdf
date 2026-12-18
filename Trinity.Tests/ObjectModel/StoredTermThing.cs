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
    /// A generator-authored mapped class with a property for each way a stored literal can differ from what
    /// Trinity writes for the value it reads as, and for each .NET type ADR-0056 added.
    /// </summary>
    [RdfClass("semio:test:StoredTermThing")]
    public partial class StoredTermThing : Resource
    {
        public StoredTermThing(Uri uri) : base(uri) { }

        [RdfProperty("semio:test:term:number")]
        public partial int? Number { get; set; }

        [RdfProperty("semio:test:term:numbers")]
        public partial List<int> Numbers { get; set; }

        [RdfProperty("semio:test:term:amount")]
        public partial decimal? Amount { get; set; }

        [RdfProperty("semio:test:term:count")]
        public partial ulong? Count { get; set; }

        [RdfProperty("semio:test:term:stamp")]
        public partial DateTime Stamp { get; set; }

        [RdfProperty("semio:test:term:day")]
        public partial DateOnly Day { get; set; }

        [RdfProperty("semio:test:term:dayAsDateTime")]
        public partial DateTime DayAsDateTime { get; set; }

        [RdfProperty("semio:test:term:text")]
        public partial string Text { get; set; }

        [RdfProperty("semio:test:term:link")]
        public partial UriRef Link { get; set; }

        [RdfProperty("semio:test:term:title")]
        public partial LocalizedString Title { get; }

        [RdfProperty("semio:test:term:literal")]
        public partial TypedLiteral Literal { get; set; }

        [RdfProperty("semio:test:term:literals")]
        public partial List<TypedLiteral> Literals { get; set; }

        [RdfProperty("semio:test:term:time")]
        public partial TimeOnly Time { get; set; }

        [RdfProperty("semio:test:term:maybeTime")]
        public partial TimeOnly? MaybeTime { get; set; }

        [RdfProperty("semio:test:term:times")]
        public partial List<TimeOnly> Times { get; set; }

        [RdfProperty("semio:test:term:unsignedByte")]
        public partial byte? UnsignedByte { get; set; }

        [RdfProperty("semio:test:term:signedByte")]
        public partial sbyte? SignedByte { get; set; }

        [RdfProperty("semio:test:term:duration")]
        public partial TimeSpan? Duration { get; set; }

        [RdfProperty("semio:test:term:note")]
        public partial string Note { get; set; }
    }
}
