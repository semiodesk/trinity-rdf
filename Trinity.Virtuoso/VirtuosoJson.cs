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

using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Semiodesk.Trinity.Store.Virtuoso
{
    /// <summary>
    /// Reads the JSON Virtuoso returns the result of a SELECT as, when it is asked for that.
    /// </summary>
    /// <remarks>
    /// The way to get exact terms. The driver's own result cells do not tell <c>10:15:00Z</c> from
    /// <c>10:15:00</c> (see <see cref="VirtuosoCell.ParseTerm"/>), and the JSON does.
    /// </remarks>
    internal static class VirtuosoJson
    {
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
                return VirtuosoCell.CreateIdentifier(value);
            }

            string language = (string)term["xml:lang"];

            if (!string.IsNullOrEmpty(language))
            {
                return new LangString(value, language);
            }

            string datatype = (string)term["datatype"];

            return datatype == null ? (object)value : VirtuosoCell.CreateLiteral(value, datatype);
        }

        #endregion
    }
}
