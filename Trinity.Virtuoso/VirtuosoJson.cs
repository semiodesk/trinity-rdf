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
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Semiodesk.Trinity.Store.Virtuoso
{
    /// <summary>
    /// Reads the JSON Virtuoso returns a query result as, when it is asked for that.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The way to get exact terms. The driver's own result cells do not tell <c>10:15:00Z</c> from
    /// <c>10:15:00</c> (see <see cref="VirtuosoCell.ParseTerm"/>), and the JSON does.
    /// </para>
    /// <para>
    /// Not N-Triples or Turtle, which the server offers for a CONSTRUCT as well: it writes a character outside
    /// the Basic Multilingual Plane with the wrong escape, so an emoji comes back as another character and four
    /// digits (measured on 7.2).
    /// </para>
    /// </remarks>
    internal static class VirtuosoJson
    {
        #region Members

        private const string Xsd = "http://www.w3.org/2001/XMLSchema#";

        /// <summary>
        /// Matches a whole JSON string, or a value written without quotes.
        /// </summary>
        private static readonly Regex StringOrBareValue = new Regex(@"""(?>[^""\\]+|\\.)*""|[-+.\w]+", RegexOptions.Singleline);

        #endregion

        #region Methods

        /// <summary>
        /// Reads the result of a SELECT query.
        /// </summary>
        /// <param name="json">The result in the SPARQL 1.1 JSON format.</param>
        /// <returns>The bindings, with exact terms.</returns>
        public static IEnumerable<BindingSet> ReadBindings(string json)
        {
            using (JsonTextReader reader = CreateReader(json))
            {
                foreach (JToken row in JObject.Load(reader)["results"]["bindings"])
                {
                    var bindings = new BindingSet();

                    foreach (JProperty binding in ((JObject)row).Properties())
                    {
                        bindings[binding.Name] = ReadTerm((JObject)binding.Value);
                    }

                    yield return bindings;
                }
            }
        }

        /// <summary>
        /// Reads the result of a CONSTRUCT or DESCRIBE query.
        /// </summary>
        /// <remarks>
        /// Token by token, because <see cref="JObject"/> keeps only the last of two properties with one name,
        /// and the server does not promise to group the triples by subject and predicate.
        /// </remarks>
        /// <param name="json">The result in the RDF/JSON format.</param>
        /// <returns>The statements, with exact terms.</returns>
        public static IEnumerable<Statement> ReadStatements(string json)
        {
            UriRef subject = null;
            UriRef predicate = null;

            // It writes a number as a JSON number, which would be read as a .NET one, and infinity as inf,
            // which is no JSON at all.
            using (JsonTextReader reader = CreateReader(StringOrBareValue.Replace(json, m => m.Value[0] == '"' ? m.Value : "\"" + m.Value + "\"")))
            {
                // { subject: { predicate: [ term, ... ] } }
                while (reader.Read())
                {
                    if (reader.TokenType == JsonToken.PropertyName && reader.Depth == 1)
                    {
                        subject = ReadIdentifier((string)reader.Value);
                    }
                    else if (reader.TokenType == JsonToken.PropertyName)
                    {
                        predicate = ReadIdentifier((string)reader.Value);
                    }
                    else if (reader.TokenType == JsonToken.StartObject && reader.Depth == 3)
                    {
                        yield return new Statement(subject, predicate, ReadTerm(JObject.Load(reader)));
                    }
                }
            }
        }

        private static JsonTextReader CreateReader(string json)
        {
            // Or a string that looks like a date would be read as a DateTime.
            return new JsonTextReader(new StringReader(json)) { DateParseHandling = DateParseHandling.None };
        }

        private static object ReadTerm(JObject term)
        {
            string type = (string)term["type"];
            string value = (string)term["value"];

            if (type == "uri" || type == "bnode")
            {
                return ReadIdentifier(value);
            }

            // SPARQL JSON names the language as the first, RDF/JSON as the second.
            string language = (string)(term["xml:lang"] ?? term["lang"]);

            if (!string.IsNullOrEmpty(language))
            {
                return new LangString(value, language);
            }

            string datatype = (string)term["datatype"];

            return datatype == null ? (object)value : new TypedLiteral(ReadText(value, datatype), new UriRef(datatype));
        }

        /// <summary>
        /// Reads an IRI or a blank node.
        /// </summary>
        /// <remarks>
        /// A SELECT names a blank node <c>nodeID://b1</c>, as the driver does, and a CONSTRUCT names the same one
        /// <c>_:vb1</c> (measured on 7.2). Only the first can be used in an update.
        /// </remarks>
        private static UriRef ReadIdentifier(string identifier)
        {
            if (identifier.StartsWith("_:v", StringComparison.Ordinal))
            {
                identifier = "nodeID://" + identifier.Substring(3);
            }

            return new UriRef(identifier, identifier.StartsWith("nodeID://", StringComparison.Ordinal));
        }

        /// <summary>
        /// The text of a typed literal.
        /// </summary>
        /// <remarks>
        /// The server holds a boolean and a floating-point number as a binary value, so there is no stored text
        /// to preserve, and the two formats write it differently. This gives it the text the driver's result
        /// cells get.
        /// </remarks>
        private static string ReadText(string value, string datatype)
        {
            switch (datatype)
            {
                case Xsd + "boolean":
                    return value == "1" ? "true" : value == "0" ? "false" : value;

                case Xsd + "double":
                    return TryReadDouble(value, out double number) ? XsdTypeMapper.SerializeObject(number) : value;

                case Xsd + "float":
                    return TryReadDouble(value, out double single) ? XsdTypeMapper.SerializeObject((float)single) : value;

                default:
                    return value;
            }
        }

        private static bool TryReadDouble(string value, out double number)
        {
            switch (value.ToUpperInvariant())
            {
                case "INF":
                    number = double.PositiveInfinity;
                    return true;

                case "-INF":
                    number = double.NegativeInfinity;
                    return true;

                case "NAN":
                    number = double.NaN;
                    return true;

                default:
                    return double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out number);
            }
        }

        #endregion
    }
}
