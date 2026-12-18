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
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;

namespace Semiodesk.Trinity.Store.Virtuoso
{
    /// <summary>
    /// Reads the N-Triples Virtuoso returns the result of a CONSTRUCT or DESCRIBE as, when it is asked for that.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The way to get exact terms, as <see cref="VirtuosoJson"/> is for a SELECT. Not RDF/JSON, which the server
    /// offers here as well: it writes a double with sixteen digits, so one that needs seventeen comes back as
    /// another number (measured on 7.2).
    /// </para>
    /// <para>
    /// Not with dotNetRDF's parser: it gives a plain string the datatype <c>xsd:string</c>. To Virtuoso those are
    /// two terms, and a <c>DELETE DATA</c> has to name the right one.
    /// </para>
    /// </remarks>
    internal static class VirtuosoNTriples
    {
        #region Members

        private const string Iri = @"<(?<iri>[^<>]*)>";

        private const string Blank = @"(?<iri>_:\S+)";

        private const string Literal = @"""(?<text>(?>[^""\\]+|\\.)*)""(?:@(?<language>[-A-Za-z0-9]+)|\^\^<(?<datatype>[^<>]*)>)?";

        private static readonly Regex Triple = new Regex(
            "^\\s*(?:" + Iri + "|" + Blank + ")\\s+" + Iri + "\\s+(?:" + Iri + "|" + Blank + "|" + Literal + ")\\s*\\.\\s*$",
            RegexOptions.ExplicitCapture | RegexOptions.CultureInvariant);

        private static readonly Regex Escape = new Regex(
            @"\\(?:u(?<code>[0-9A-Fa-f]{4})|U(?<code>[0-9A-Fa-f]{8})|(?<char>.))",
            RegexOptions.ExplicitCapture | RegexOptions.CultureInvariant);

        #endregion

        #region Methods

        /// <summary>
        /// Reads the statements of a result.
        /// </summary>
        /// <param name="text">The result in the N-Triples format.</param>
        /// <returns>The statements, with exact terms.</returns>
        /// <exception cref="FormatException">If a line is not a triple.</exception>
        public static IEnumerable<Statement> Read(string text)
        {
            using (var reader = new StringReader(text))
            {
                string line;

                while ((line = reader.ReadLine()) != null)
                {
                    // An empty result is a comment.
                    if (string.IsNullOrWhiteSpace(line) || line[0] == '#')
                    {
                        continue;
                    }

                    Match match = Triple.Match(line);

                    if (!match.Success)
                    {
                        throw new FormatException("Virtuoso returned a line that is not a triple: " + line);
                    }

                    CaptureCollection identifiers = match.Groups["iri"].Captures;

                    yield return new Statement(
                        VirtuosoCell.CreateIdentifier(Unescape(identifiers[0].Value)),
                        VirtuosoCell.CreateIdentifier(Unescape(identifiers[1].Value)),
                        identifiers.Count > 2 ? VirtuosoCell.CreateIdentifier(Unescape(identifiers[2].Value)) : ReadLiteral(match));
                }
            }
        }

        private static object ReadLiteral(Match match)
        {
            string text = Unescape(match.Groups["text"].Value);

            if (match.Groups["language"].Success)
            {
                return new LangString(text, match.Groups["language"].Value);
            }

            return match.Groups["datatype"].Success
                ? VirtuosoCell.CreateLiteral(text, Unescape(match.Groups["datatype"].Value))
                : (object)text;
        }

        private static string Unescape(string text)
        {
            return text.IndexOf('\\') < 0 ? text : Escape.Replace(text, ReplaceEscape);
        }

        private static string ReplaceEscape(Match match)
        {
            if (match.Groups["code"].Success)
            {
                int code = int.Parse(match.Groups["code"].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture);

                // Half of a surrogate pair is not a character, but it is a legal char, and two in a row make one.
                return code <= char.MaxValue ? ((char)code).ToString() : char.ConvertFromUtf32(code);
            }

            string escaped = match.Groups["char"].Value;

            switch (escaped)
            {
                case "t": return "\t";
                case "n": return "\n";
                case "r": return "\r";
                case "b": return "\b";
                case "f": return "\f";
                default: return escaped;
            }
        }

        #endregion
    }
}
