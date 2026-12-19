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
using System.Linq;
using System.Text;

namespace Semiodesk.Trinity
{
    /// <summary>
    /// Where the next page of a <see cref="KeysetView"/> starts: the key and the focus node of the last node on the
    /// page before it (ADR-0059).
    /// </summary>
    /// <remarks>
    /// <para>
    /// <see cref="ToString"/> gives a token to hand to a client, and <see cref="Parse"/> reads one back. The token
    /// holds the key, the IRI and the direction in base64url, behind a version prefix.
    /// </para>
    /// <para>
    /// It is neither signed nor encrypted, so a client can read it and make up its own. That only moves where a page
    /// starts within what the view returns anyway: the key and the IRI are written into the page query as a literal
    /// and an IRI, through <see cref="SparqlSerializer"/>, never as query text (ADR-0052).
    /// </para>
    /// <para>
    /// A client can read the key of the page's last node, which the page itself shows only if the view query
    /// includes it. For a view ordered by a value its client must not see, encrypt the token with authenticated
    /// encryption: a client that can alter a token it cannot read can still probe where a key falls.
    /// </para>
    /// </remarks>
    public sealed class KeysetCursor
    {
        #region Members

        /// <summary>
        /// Starts every token, so a later format can be told apart and refused.
        /// </summary>
        private const string Version = "k1.";

        /// <summary>
        /// Throws on bytes that are not UTF-8, rather than replacing them.
        /// </summary>
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);

        /// <summary>
        /// The key of the last node on the page: a <see cref="string"/> for a literal without a datatype or a
        /// language, otherwise a <see cref="TypedLiteral"/>, as the store holds it.
        /// </summary>
        public object Key { get; }

        /// <summary>
        /// The last node on the page.
        /// </summary>
        public UriRef Focus { get; }

        /// <summary>
        /// Whether the view pages from the latest key to the earliest.
        /// </summary>
        public bool Descending { get; }

        #endregion

        #region Constructors

        internal KeysetCursor(object key, UriRef focus, bool descending)
        {
            if (!(key is string) && !(key is TypedLiteral))
            {
                throw new ArgumentException($"A key is a string or a {nameof(TypedLiteral)}, not {key?.GetType().Name ?? "null"}.", nameof(key));
            }

            Key = key;
            Focus = focus ?? throw new ArgumentNullException(nameof(focus));
            Descending = descending;
        }

        #endregion

        #region Methods

        /// <summary>
        /// The cursor as a token for a client, made of the characters <c>A-Z a-z 0-9 - _ .</c> only.
        /// </summary>
        public override string ToString()
        {
            string datatype = Key is TypedLiteral literal ? literal.Datatype.OriginalString : "";
            string value = Key is TypedLiteral typed ? typed.Value : (string)Key;

            // The IRIs cannot hold a line break (ADR-0052), so the value, which can, goes last.
            string payload = (Descending ? "d" : "a") + "\n" + Focus.OriginalString + "\n" + datatype + "\n" + value;

            return Version + ToBase64Url(Utf8.GetBytes(payload));
        }

        /// <summary>
        /// Reads a cursor from its token.
        /// </summary>
        /// <param name="token">A token from <see cref="ToString"/>.</param>
        /// <returns>The cursor.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="token"/> is <c>null</c>.</exception>
        /// <exception cref="FormatException">The token is not one <see cref="ToString"/> writes.</exception>
        public static KeysetCursor Parse(string token)
        {
            if (token == null)
            {
                throw new ArgumentNullException(nameof(token));
            }

            if (!TryParse(token, out KeysetCursor cursor, out string error))
            {
                throw new FormatException("The keyset cursor is not valid: " + error);
            }

            return cursor;
        }

        /// <summary>
        /// Reads a cursor from its token, if it is one.
        /// </summary>
        /// <param name="token">A token from <see cref="ToString"/>.</param>
        /// <param name="cursor">The cursor, or <c>null</c>.</param>
        /// <returns><c>true</c> if the token is one <see cref="ToString"/> writes.</returns>
        public static bool TryParse(string token, out KeysetCursor cursor)
        {
            return TryParse(token, out cursor, out _);
        }

        private static bool TryParse(string token, out KeysetCursor cursor, out string error)
        {
            cursor = null;

            if (token == null || !token.StartsWith(Version, StringComparison.Ordinal))
            {
                error = $"it does not start with \"{Version}\".";
                return false;
            }

            string body = token.Substring(Version.Length);

            // Checked here, because Convert.FromBase64String skips white space and takes '+' and '/'.
            if (body.Length % 4 == 1 || !body.All(IsBase64UrlCharacter))
            {
                error = "it is not base64url.";
                return false;
            }

            byte[] bytes = Convert.FromBase64String(body.Replace('-', '+').Replace('_', '/') + new string('=', (4 - body.Length % 4) % 4));

            // Two tokens could otherwise give one cursor, differing in the unused bits of the last character.
            if (ToBase64Url(bytes) != body)
            {
                error = "it is not base64url as this class writes it.";
                return false;
            }

            string payload;

            try
            {
                payload = Utf8.GetString(bytes);
            }
            catch (DecoderFallbackException)
            {
                error = "it is not UTF-8.";
                return false;
            }

            string[] parts = payload.Split(new[] { '\n' }, 4);

            if (parts.Length != 4)
            {
                error = "it does not hold a direction, an IRI, a datatype and a key.";
                return false;
            }

            if (parts[0] != "d" && parts[0] != "a")
            {
                error = "its direction is neither \"d\" nor \"a\".";
                return false;
            }

            if (!IsIri(parts[1]))
            {
                error = "its focus node is not an IRI that can be written in SPARQL.";
                return false;
            }

            object key;

            if (parts[2].Length == 0)
            {
                key = parts[3];
            }
            else if (IsIri(parts[2]))
            {
                key = new TypedLiteral(parts[3], new Uri(parts[2]));
            }
            else
            {
                error = "its datatype is not an IRI that can be written in SPARQL.";
                return false;
            }

            cursor = new KeysetCursor(key, new UriRef(parts[1]), parts[0] == "d");
            error = null;

            return true;
        }

        private static bool IsIri(string value)
        {
            return Uri.TryCreate(value, UriKind.Absolute, out _) && SparqlSerializer.IsWritableIri(value);
        }

        private static bool IsBase64UrlCharacter(char c)
        {
            return c >= 'A' && c <= 'Z' || c >= 'a' && c <= 'z' || c >= '0' && c <= '9' || c == '-' || c == '_';
        }

        private static string ToBase64Url(byte[] bytes)
        {
            return Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        }

        #endregion
    }
}
