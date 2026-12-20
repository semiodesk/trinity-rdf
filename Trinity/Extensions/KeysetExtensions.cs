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

namespace Semiodesk.Trinity
{
    /// <summary>
    /// Paging a view by key (ADR-0059).
    /// </summary>
    public static class KeysetExtensions
    {
        /// <summary>
        /// Reads a page of a view: the focus nodes after the cursor, and the subgraph the view shows for them.
        /// </summary>
        /// <remarks>
        /// A page does not shift when nodes are added or removed before the cursor between two requests, as a page
        /// read by offset does. It takes two queries, or one if the page is empty.
        /// </remarks>
        /// <param name="model">The model to read. A layered model must be materialized.</param>
        /// <param name="view">The view.</param>
        /// <param name="size">The most focus nodes on the page, from 1 to <see cref="KeysetView.MaxPageSize"/>.</param>
        /// <param name="after">Where the page starts: the <see cref="KeysetPage.Next"/> of the page before it, or
        /// <c>null</c> for the first page.</param>
        /// <returns>The page.</returns>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="size"/> is out of range.</exception>
        /// <exception cref="ArgumentException">The cursor was made for the other direction.</exception>
        /// <exception cref="NotSupportedException">The model is a layered model that is not materialized.</exception>
        public static KeysetPage GetPage(this IModel model, KeysetView view, int size, KeysetCursor after = null)
        {
            if (view == null)
            {
                throw new ArgumentNullException(nameof(view));
            }

            return view.GetPage(model, size, after);
        }
    }
}
