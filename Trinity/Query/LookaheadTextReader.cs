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

using System.IO;
using VDS.RDF.Parsing;

namespace Semiodesk.Trinity
{
    /// <summary>
    /// A text reader that can tell what follows, more than one character ahead.
    /// </summary>
    /// <remarks>
    /// dotNetRDF's tokeniser sees one character ahead, which does not tell <c>&lt;&lt;(</c> from an IRI or from a
    /// less-than sign. It takes a <see cref="ParsingTextReader"/> as it is and wraps every other reader in a
    /// buffered one of its own, whose position is ahead of the tokeniser's. So this has to be a
    /// <see cref="ParsingTextReader"/>, or <see cref="StartsWith"/> would answer for a later place in the text.
    /// </remarks>
    internal sealed class LookaheadTextReader : ParsingTextReader
    {
        private readonly string _text;

        private int _position;

        /// <summary>
        /// Reads the whole input, which for a query is a string already.
        /// </summary>
        public LookaheadTextReader(TextReader input)
        {
            _text = input.ReadToEnd();
        }

        /// <inheritdoc/>
        public override bool EndOfStream => _position >= _text.Length;

        /// <summary>
        /// Indicates if the text that has not been read yet starts with the given text.
        /// </summary>
        public bool StartsWith(string value)
        {
            return string.CompareOrdinal(_text, _position, value, 0, value.Length) == 0;
        }

        /// <inheritdoc/>
        public override int Peek()
        {
            return EndOfStream ? -1 : _text[_position];
        }

        /// <inheritdoc/>
        public override int Read()
        {
            return EndOfStream ? -1 : _text[_position++];
        }
    }
}
