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
    /// A generator-authored mapped class over <c>xsd:date</c> and <c>xsd:dateTime</c> data (ADR-0053).
    /// </summary>
    /// <remarks>
    /// <see cref="Day"/>, <see cref="MaybeDay"/> and <see cref="Days"/> are the shapes that keep the
    /// datatype. <see cref="DayAsDateTime"/> and <see cref="DaysAsDateTimes"/> are the older shape, a
    /// <c>DateTime</c> over an <c>xsd:date</c> predicate, which must keep reading the date.
    /// <see cref="Stamp"/> is an <c>xsd:dateTime</c>.
    /// </remarks>
    [RdfClass("semio:test:DatedThing")]
    public partial class DatedThing : Resource
    {
        public DatedThing(Uri uri) : base(uri) { }

        [RdfProperty("semio:test:day")]
        public partial DateOnly Day { get; set; }

        [RdfProperty("semio:test:maybeDay")]
        public partial DateOnly? MaybeDay { get; set; }

        [RdfProperty("semio:test:days")]
        public partial List<DateOnly> Days { get; set; }

        [RdfProperty("semio:test:dayAsDateTime")]
        public partial DateTime DayAsDateTime { get; set; }

        [RdfProperty("semio:test:daysAsDateTimes")]
        public partial List<DateTime> DaysAsDateTimes { get; set; }

        [RdfProperty("semio:test:stamp")]
        public partial DateTime Stamp { get; set; }
    }
}
