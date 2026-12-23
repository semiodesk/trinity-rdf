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
//  Sebastian Faubel <sebastian@semiodesk.com>
//
// Copyright (c) Semiodesk GmbH 2015-2019

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Globalization;

namespace Semiodesk.Trinity
{
    /// <summary>
    /// Provides functionality to perform serialization of native .NET types into SPARQL strings.
    /// </summary>
    public class SparqlSerializer
    {
        #region Methods

        /// <summary>
        /// The characters a short double-quoted literal cannot hold raw, plus the tab, which is escaped
        /// for readability.
        /// </summary>
        private static readonly char[] LiteralEscaped = { '\\', '"', '\n', '\r', '\t' };

        /// <summary>
        /// Serializes a string as a SPARQL string literal, escaping what the grammar requires.
        /// </summary>
        /// <remarks>
        /// This is the one place a literal's syntax is decided; every other writer calls it (ADR-0052).
        /// The form is always the short double-quoted one, <c>STRING_LITERAL2</c>, which can hold any
        /// character except <c>"</c>, <c>\</c>, LF and CR raw - so those four are escaped, and the tab
        /// with them. The result is the same N-Triples needs, which is why
        /// <see cref="LangString.ToNTriples"/> uses it too.
        /// <para>
        /// Two escapes are never written. <c>\uXXXX</c>, because SPARQL 1.1 §19.2 decodes it before the
        /// query is parsed, so <c>\u0022</c> would arrive as a bare quote. And <c>\'</c>, because a
        /// single quote needs no escape inside double quotes and dotNetRDF's tokenizer refuses one there.
        /// </para>
        /// <para>
        /// The long form <c>'''…'''</c>, used for any value containing a newline until 2.0, is gone. It
        /// escaped no quotes at all, so a value containing a newline and three apostrophes ended the
        /// literal early and the rest of the value was read as part of the update.
        /// </para>
        /// <para>
        /// <see cref="SparqlPreprocessor"/> tokenizes every query and update and writes each literal
        /// back out through this method, so the output must be a fixed point: serializing the decoded
        /// value of a literal this method wrote must reproduce it exactly.
        /// </para>
        /// </remarks>
        /// <param name="str">A string literal.</param>
        /// <returns>The literal, quoted and escaped.</returns>
        public static string SerializeString(string str)
        {
            if (str == null)
            {
                throw new ArgumentNullException(nameof(str));
            }

            if (str.IndexOfAny(LiteralEscaped) < 0)
            {
                return "\"" + str + "\"";
            }

            var result = new StringBuilder(str.Length + 8);

            result.Append('"');

            foreach (char c in str)
            {
                switch (c)
                {
                    case '\\': result.Append("\\\\"); break;
                    case '"': result.Append("\\\""); break;
                    case '\n': result.Append("\\n"); break;
                    case '\r': result.Append("\\r"); break;
                    case '\t': result.Append("\\t"); break;
                    default: result.Append(c); break;
                }
            }

            return result.Append('"').ToString();
        }

        /// <summary>
        /// Serializes a string with a language tag.
        /// </summary>
        /// <remarks>
        /// A tag reaches SPARQL as syntax, not as escapable text - the grammar has no place for a quoted
        /// one - so it is validated, not escaped, by the same <see cref="LangString"/> rule every other
        /// tag passes, and lower-cased like them (ADR-0048). It used to be appended as given, which was
        /// safe only because every caller inside Trinity passed a tag a <see cref="LangString"/> had
        /// already validated (ADR-0052).
        /// </remarks>
        /// <param name="str">A string literal.</param>
        /// <param name="lang">A language tag, such as <c>de</c> or <c>en-GB</c>.</param>
        /// <returns>The tagged literal.</returns>
        /// <exception cref="ArgumentException"><paramref name="lang"/> is not a language tag.</exception>
        public static string SerializeTranslatedString(string str, string lang)
        {
            return SerializeString(str) + "@" + LangString.NormalizeLanguage(lang, nameof(lang));
        }

        /// <summary>
        /// Serializes a typed literal.
        /// </summary>
        /// <remarks>
        /// The lexical form goes through <see cref="SerializeString"/> like any other literal. It used to
        /// be placed between quotes unescaped, which was harmless for the lexical forms Trinity's own
        /// writes produce - numbers, dates, base64 - but not for a string: <c>XsdTypeMapper</c> wrapped
        /// one in quotes of its own, so <c>"abc"^^xsd:anyURI</c> stored the lexical form with the quotes,
        /// and an apostrophe ended the literal early (ADR-0052). The datatype goes through
        /// <see cref="SerializeIriRef"/>, never the raw <see cref="Uri"/>, whose <c>ToString()</c> returns
        /// the display form and unescapes percent-encoding (ADR-0046).
        /// </remarks>
        /// <param name="obj">A value; a string is taken as the lexical form itself.</param>
        /// <param name="typeUri">A type URI.</param>
        /// <returns></returns>
        public static string SerializeTypedLiteral(object obj, Uri typeUri)
        {
            return SerializeString(XsdTypeMapper.SerializeObject(obj)) + "^^" + SerializeIriRef(typeUri);
        }

        /// <summary>
        /// Serializes a value depdening on its type.
        /// </summary>
        /// <param name="obj">An object.</param>
        /// <returns></returns>
        /// <exception cref="ArgumentException">There is no serializer for the value's type.</exception>
        /// <exception cref="NotSupportedException">The value holds an IRI or blank node label that
        /// cannot be written verbatim.</exception>
        /// <remarks>
        /// Only a type with no serializer is reported as such. A refusal of the value itself passes
        /// through unchanged: it used to be wrapped, so a mapped property holding an unwritable IRI made
        /// <c>Commit()</c> report a <c>UriRef</c> as having no serializer, and a caller catching the
        /// <see cref="NotSupportedException"/> the direct paths throw missed it (ADR-0052).
        /// </remarks>
        public static string SerializeValue(object obj)
        {
            if (obj == null)
            {
                throw new ArgumentNullException(nameof(obj));
            }

            if (obj is string)
            {
                return SerializeString(obj as string);
            }
            else if (obj is LangString langString)
            {
                // One branch, because there is now one representation of a tagged literal (ADR-0048).
                // This replaced three - string[], Tuple<string,CultureInfo> and Tuple<string,string> -
                // which carried the identical comment and did not agree on the type.
                return SerializeTranslatedString(langString.Value, langString.Language);
            }
            else if (obj is TypedLiteral literal)
            {
                return SerializeTypedLiteral(literal.Value, literal.Datatype);
            }
            else if (obj is Uri uri)
            {
                // Not also typeof(Uri).IsSubclassOf(obj.GetType()), which tested the wrong way round and
                // was true for a plain object, so one was written as a null Uri.
                return SerializeUri(uri);
            }
            else if (obj.GetType().GetInterface("IResource") != null)
            {
                return SerializeUri((obj as IResource).Uri);
            }
            else if (obj.GetType().GetInterface("IModel") != null)
            {
                return SerializeUri((obj as IModel).Uri);
            }
            else if (XsdTypeMapper.HasXsdTypeUri(obj.GetType()))
            {
                return SerializeTypedLiteral(obj, XsdTypeMapper.GetXsdTypeUri(obj.GetType()));
            }
            else
            {
                throw new ArgumentException($"No serializer available for object of type {obj.GetType()}.", nameof(obj));
            }
        }

        /// <summary>
        /// Serializes a DateTime object.
        /// </summary>
        /// <param name="date">A date time object.</param>
        /// <returns></returns>
        public static string SerializeDateTime(DateTime date)
        {
            return SerializeTypedLiteral(date, XsdTypeMapper.GetXsdTypeUri(typeof(DateTime)));
        }

        /// <summary>
        /// The characters SPARQL forbids inside an <c>IRIREF</c>.
        /// </summary>
        /// <remarks>
        /// From the grammar: <c>IRIREF ::= '&lt;' ([^&lt;&gt;"{}|^`\]-[#x00-#x20])* '&gt;'</c>. The
        /// control-and-space range is checked separately below.
        /// </remarks>
        private static readonly char[] IriRefForbidden = { '<', '>', '"', '{', '}', '|', '^', '`', '\\' };

        /// <summary>
        /// Rejects an identifier that cannot be written into a SPARQL query.
        /// </summary>
        /// <remarks>
        /// Trinity serializes from <c>OriginalString</c> rather than <c>AbsoluteUri</c>, so an IRI is
        /// emitted exactly as the caller spelled it. That is deliberate and load-bearing — see
        /// <see cref="SerializeUri"/> — but it means nothing escapes a character the grammar forbids,
        /// and an unescaped one is a parse error that takes every other term in the same query down
        /// with it. Failing here names the offending identifier instead.
        /// </remarks>
        internal static void RequireWritableIri(Uri uri)
        {
            RequireWritableIri(uri.OriginalString);
        }

        /// <summary>
        /// Indicates whether the text of an identifier can be written between <c>&lt;</c> and <c>&gt;</c>.
        /// </summary>
        /// <param name="value">The text of the identifier.</param>
        /// <returns><c>true</c> if it holds no character the grammar forbids there.</returns>
        internal static bool IsWritableIri(string value)
        {
            if (value.IndexOfAny(IriRefForbidden) >= 0)
            {
                return false;
            }

            foreach (char c in value)
            {
                if (c <= '\u0020')
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// Indicates whether <see cref="SerializeIriRef"/> writes an identifier rather than refusing it.
        /// </summary>
        /// <param name="uri">A uniform resource identifier.</param>
        /// <returns><c>true</c> if it can be written where the grammar demands an <c>IRIREF</c>.</returns>
        internal static bool IsWritableIriRef(Uri uri)
        {
            return !uri.IsBlankNodeLabel() && IsWritableIri(uri.OriginalString);
        }

        /// <summary>
        /// Rejects the text of an identifier that cannot be written between <c>&lt;</c> and <c>&gt;</c>.
        /// </summary>
        /// <remarks>
        /// For IRI text that does not come from a <see cref="Uri"/>: the preprocessor writes back IRI
        /// tokens dotNetRDF has already decoded, and a <c>&lt;a\u003Eb&gt;</c> in the caller's query
        /// arrives as a raw <c>&gt;</c> (ADR-0052).
        /// </remarks>
        internal static void RequireWritableIri(string value)
        {
            if (IsWritableIri(value))
            {
                return;
            }

            throw new NotSupportedException(
                $"The IRI <{value}> cannot be written verbatim: it contains a character "
                + "that is not allowed in an IRIREF (one of <>\"{}|^`\\, a space, or a control "
                + "character). Percent-encode it before using it as a resource identifier.");
        }

        /// <summary>
        /// Serializes a URI as an RDF term: an <c>IRIREF</c>, or a bare label for a blank node.
        /// </summary>
        /// <remarks>
        /// <c>OriginalString</c>, never <c>AbsoluteUri</c>. <c>AbsoluteUri</c> normalizes
        /// percent-encoding case, dot-segments, default ports and host casing, so a resource stored
        /// under its original spelling could not be found by a query built from the very same
        /// <see cref="Uri"/>. That is not theoretical: <see cref="Resource"/> compares and hashes on
        /// the ordinal <c>OriginalString</c>, the LINQ provider joins two result sets on it, and
        /// <c>XsdTypeMapper</c> records that Virtuoso specifically cannot take the lower-cased host
        /// .NET would produce. <c>SparqlQueryWriter.WriteIri</c> makes the same choice on the read
        /// path. Anything that cannot be emitted verbatim is therefore refused, not rewritten.
        /// <para>
        /// A blank node label is emitted bare, which is only valid in the few positions that accept
        /// one. Use <see cref="SerializeIriRef"/> wherever the grammar demands an <c>IRIREF</c>.
        /// </para>
        /// </remarks>
        /// <param name="uri">A uniform resource identifier.</param>
        /// <returns></returns>
        public static string SerializeUri(Uri uri)
        {
            if (uri == null)
            {
                throw new ArgumentNullException(nameof(uri));
            }

            // The spelling decides, not the IsBlankId flag: Virtuoso's blank identifiers are
            // nodeID:// IRIs that must stay bracketed. See UriExtensions.IsBlankNodeLabel.
            if (uri.IsBlankNodeLabel())
            {
                RequireWritableBlankNodeLabel(uri.OriginalString);

                return uri.OriginalString;
            }

            RequireWritableIri(uri);

            return $"<{uri.OriginalString}>";
        }

        /// <summary>
        /// Rejects a blank node label that is not one: <c>_:</c> followed by letters, digits, <c>_</c>,
        /// <c>-</c> and inner dots.
        /// </summary>
        /// <remarks>
        /// A label is written bare, so it is the one identifier with no delimiter to keep it apart from
        /// what follows. It used to be written as given whenever it started with <c>_:</c>, so
        /// <c>_:x } ; DROP ALL ; #</c> was written into the query as text (ADR-0052).
        /// <para>
        /// The rule is <c>BLANK_NODE_LABEL</c>'s, checked by code point: <c>'_:' (PN_CHARS_U | [0-9])
        /// ((PN_CHARS | '.')* PN_CHARS)?</c>. None of its characters can end a label. It used to be
        /// approximated with <c>char.IsLetter</c>, which refused characters the grammar admits - combining
        /// marks such as U+094D, digits of other scripts such as U+0660, and every character outside the
        /// BMP - so a Turtle file giving a node a Devanagari label loaded, and committing a resource
        /// linking to that node threw.
        /// </para>
        /// <para>
        /// One departure: a leading <c>-</c> is accepted although the grammar has none, because dotNetRDF
        /// mints labels from integers that can be negative (<c>SELECT BNODE()</c> returned
        /// <c>_:-1928796361</c>) and its parser accepts them. It can only admit a label a store then
        /// refuses, never one that lets text through.
        /// </para>
        /// <para>
        /// Public because the Virtuoso adapter writes a node's id into SQL text itself, and must hold it
        /// to the same rule.
        /// </para>
        /// </remarks>
        /// <param name="label">The label, including its <c>_:</c>.</param>
        /// <exception cref="NotSupportedException">The text is not a blank node label.</exception>
        public static void RequireWritableBlankNodeLabel(string label)
        {
            if (label == null)
            {
                throw new ArgumentNullException(nameof(label));
            }

            bool valid = label.Length > 2 && label.StartsWith("_:", StringComparison.Ordinal);
            int last = -1;

            for (int i = 2; valid && i < label.Length; i++)
            {
                int c;

                if (char.IsHighSurrogate(label[i]) && i + 1 < label.Length && char.IsLowSurrogate(label[i + 1]))
                {
                    c = char.ConvertToUtf32(label[i], label[i + 1]);
                    i++;
                }
                else if (char.IsSurrogate(label[i]))
                {
                    // A lone surrogate is no character at all.
                    valid = false;
                    break;
                }
                else
                {
                    c = label[i];
                }

                bool first = last < 0;

                valid = IsBlankNodeLabelStart(c) || (c >= '0' && c <= '9') || c == '-'
                    || (!first && (IsBlankNodeLabelChar(c) || c == '.'));

                last = c;
            }

            // A '.' may only stand between two characters of the label.
            valid &= last != '.';

            if (!valid)
            {
                throw new NotSupportedException(
                    $"The blank node identifier '{label}' cannot be written into a SPARQL query: it is not "
                    + "'_:' followed by the characters SPARQL's BLANK_NODE_LABEL allows.");
            }
        }

        /// <summary>
        /// <c>PN_CHARS_U</c>: <c>PN_CHARS_BASE</c> or <c>_</c>.
        /// </summary>
        private static bool IsBlankNodeLabelStart(int c)
        {
            return (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') || c == '_'
                || (c >= 0x00C0 && c <= 0x00D6) || (c >= 0x00D8 && c <= 0x00F6) || (c >= 0x00F8 && c <= 0x02FF)
                || (c >= 0x0370 && c <= 0x037D) || (c >= 0x037F && c <= 0x1FFF) || (c >= 0x200C && c <= 0x200D)
                || (c >= 0x2070 && c <= 0x218F) || (c >= 0x2C00 && c <= 0x2FEF) || (c >= 0x3001 && c <= 0xD7FF)
                || (c >= 0xF900 && c <= 0xFDCF) || (c >= 0xFDF0 && c <= 0xFFFD) || (c >= 0x10000 && c <= 0xEFFFF);
        }

        /// <summary>
        /// The characters <c>PN_CHARS</c> adds to <c>PN_CHARS_U</c>, apart from <c>-</c> and the ASCII
        /// digits, which a label may also start with here.
        /// </summary>
        private static bool IsBlankNodeLabelChar(int c)
        {
            return c == 0x00B7 || (c >= 0x0300 && c <= 0x036F) || (c >= 0x203F && c <= 0x2040);
        }

        /// <summary>
        /// Serializes a URI in a position where the grammar demands an <c>IRIREF</c> — a
        /// <c>PREFIX</c> declaration, a datatype, a dataset clause.
        /// </summary>
        /// <remarks>
        /// Always bracketed. <see cref="SerializeUri"/> emits a blank node label bare, which is a
        /// syntax error in any of these positions, so this refuses one outright rather than
        /// producing a query that cannot parse. A graph name - after <c>GRAPH</c>, <c>WITH</c>,
        /// <c>FROM</c> or <c>INTO</c> - is such a position too.
        /// <para>
        /// Public because a store adapter writes these positions itself, and must write them through
        /// the same guard (ADR-0052).
        /// </para>
        /// </remarks>
        /// <param name="uri">A uniform resource identifier.</param>
        /// <exception cref="NotSupportedException">The IRI cannot be written verbatim, or is a blank
        /// node identifier.</exception>
        public static string SerializeIriRef(Uri uri)
        {
            if (uri == null)
            {
                throw new ArgumentNullException(nameof(uri));
            }

            if (uri.IsBlankNodeLabel())
            {
                throw new NotSupportedException(
                    $"A blank node identifier ({uri.OriginalString}) cannot be used where SPARQL "
                    + "requires an IRI, such as a PREFIX declaration, a datatype or a dataset clause.");
            }

            RequireWritableIri(uri);

            return $"<{uri.OriginalString}>";
        }

        /// <summary>
        /// The number of subjects bound by a single <c>VALUES</c> block before
        /// <see cref="GenerateSubjectBindings"/> starts a new one.
        /// </summary>
        /// <remarks>
        /// <c>VALUES</c> removes the nesting limit that sinks the equality chain, but it is not
        /// unbounded: Virtuoso compiles the block into one built-in call and refuses the 4095th
        /// operand with <c>SP030: Too many arguments for standard built-in function</c> (measured
        /// on 7.2.12 and 7.2.14 alike — a compile-time cap, not a query-text-length limit, and
        /// unmoved by <c>ThreadStackSize</c>). 1000 keeps a 4x margin under that, which matters
        /// because the ceiling is a property of the server build rather than of this code, and it
        /// is where the measured advantage already saturates: 1000 subjects answered in 83 ms
        /// against the chain's 957 ms. See <c>doc/adr/0046-bulk-subject-binding-with-values.md</c>.
        /// </remarks>
        internal const int SubjectBindingBatchSize = 1000;

        /// <summary>
        /// Binds a variable to one or more known subjects with <c>VALUES</c>.
        /// </summary>
        /// <remarks>
        /// This has to be emitted <b>before</b> the pattern it constrains. Restricting the
        /// subject afterwards with <c>FILTER (?s = ...)</c> instead leaves the engine to push the
        /// filter into a <c>UNION</c> containing an anti-join, which neither the in-memory engine
        /// nor GraphDB does — measured at 15x and 38x respectively, against 1.0x for the
        /// <c>VALUES</c> form. Binding up front turns every read into an indexed probe.
        /// <para>
        /// The equality chain it replaces is also a correctness problem, not only a slow one:
        /// Virtuoso parses <c>?s = &lt;a&gt; || ?s = &lt;b&gt; || ...</c> as nested binary pairs and
        /// its compiler caps the nesting depth, answering <c>SP031: The nesting depth of
        /// subexpressions exceed limits of SPARQL compiler</c> beyond it. The same subjects bound
        /// with <c>VALUES</c> compile fine.
        /// </para>
        /// </remarks>
        /// <param name="variable">The variable to bind, including its leading <c>?</c>.</param>
        /// <param name="uris">The subjects to bind it to.</param>
        private static string GenerateSubjectBinding(string variable, IEnumerable<Uri> uris)
        {
            var result = new StringBuilder();

            result.Append("VALUES ").Append(variable).Append(" { ");

            foreach (Uri uri in uris)
            {
                result.Append(SerializeUri(uri)).Append(' ');
            }

            result.Append("} ");

            return result.ToString();
        }

        /// <summary>
        /// The query every bulk resource read issues, for one batch of subjects.
        /// </summary>
        /// <remarks>
        /// Shared so the emitted shape cannot drift between implementations — three copies of this
        /// read are what let the equality chain survive (ADR-0046). The projection stays
        /// <c>?s ?p ?o</c> in that order and the triple pattern keeps its trailing <c>.</c>, because
        /// <c>ISparqlQuery.ProvidesStatements()</c> is a token-level heuristic that latches only when
        /// a pattern terminator is reached while exactly those three variables are in scope, in that
        /// order. If it returns false, resource materialization refuses the query outright — a
        /// failure that does not look like a query problem. <c>SparqlSerializerTest</c> pins both.
        /// </remarks>
        /// <param name="subjectBinding">A <c>VALUES</c> block from <see cref="GenerateSubjectBindings"/>.</param>
        /// <param name="distinct">Whether the query runs over several graphs; see <see cref="SelectStatements"/>.</param>
        internal static string GenerateResourceQuery(string subjectBinding, bool distinct)
        {
            return SelectStatements(distinct) + " WHERE { " + subjectBinding + "?s ?p ?o. }";
        }

        /// <summary>
        /// The query a single-resource read issues: <see cref="GenerateResourceQuery(string, bool)"/> with one subject
        /// in its <c>VALUES</c> block.
        /// </summary>
        /// <remarks>
        /// <c>Model.GetResource(Uri)</c> and both <c>ModelGroup.GetResource</c> overloads bound their subject with
        /// <c>FILTER (?s = &lt;u&gt;)</c> after <c>?s ?p ?o</c>, which Oxigraph answers by reading every triple of the
        /// graph: 1.1 ms at 1k resources and 46.7 ms at 100k (#66). The bulk read had left that shape for
        /// <c>VALUES</c> (ADR-0046); these three kept it.
        /// </remarks>
        /// <param name="subject">The subject, already checked with <c>QuerySubject.Require</c>. That is why it goes
        /// straight to <see cref="GenerateSubjectBinding"/>: <see cref="GenerateSubjectBindings"/> sizes its batch for a
        /// thousand subjects, an 8 KB array on every read of one.</param>
        /// <param name="distinct">Whether the query runs over several graphs; see <see cref="SelectStatements"/>.</param>
        internal static string GenerateResourceQuery(Uri subject, bool distinct)
        {
            return GenerateResourceQuery(GenerateSubjectBinding("?s", new[] { subject }), distinct);
        }

        /// <summary>
        /// The projection of a query for whole resources, <c>SELECT ?s ?p ?o</c>, with <c>DISTINCT</c> where the
        /// query reads several graphs.
        /// </summary>
        /// <remarks>
        /// Oxigraph, GraphDB and Virtuoso return a triple once for every <c>FROM</c> graph that holds it; Fuseki
        /// and the in-memory engine merge them, as SPARQL's default graph says. A mapped list adds every row it is
        /// given, so a resource in two models of a group read each value twice, or four times where the type
        /// pattern doubled the rows again. One model is one graph and keeps the plain form, so its cost does not
        /// change.
        /// </remarks>
        /// <param name="distinct"><c>true</c> for a query over a model group.</param>
        private static string SelectStatements(bool distinct)
        {
            return distinct ? "SELECT DISTINCT ?s ?p ?o" : "SELECT ?s ?p ?o";
        }

        /// <summary>
        /// The query for every resource of a mapped type, with all its triples.
        /// </summary>
        /// <remarks>
        /// Shared by a model and a model group, which run it through their own dataset. The group had no copy
        /// and threw (#56).
        /// </remarks>
        /// <param name="type">A mapped type with a constructor taking a URI.</param>
        /// <param name="distinct">Whether the query runs over several graphs; see <see cref="SelectStatements"/>.</param>
        internal static string GenerateTypedResourcesQuery(Type type, bool distinct)
        {
            var instance = (Resource)Activator.CreateInstance(type, new UriRef("urn:"));

            StringBuilder queryBuilder = new StringBuilder();
            queryBuilder.Append(SelectStatements(distinct));
            queryBuilder.Append(" WHERE { ?s ?p ?o . ");

            foreach (Class rdfClass in instance.GetTypes())
            {
                // SerializeUri, not the raw Uri: interpolating one calls Uri.ToString(), which returns
                // the display form and unescapes percent-encoding. See ADR-0046.
                queryBuilder.Append($"?s a {SerializeUri(rdfClass.Uri)} . ");
            }

            queryBuilder.Append("}");

            return queryBuilder.ToString();
        }

        /// <summary>
        /// Splits a set of subjects into <c>VALUES</c> blocks of at most
        /// <paramref name="batchSize"/> entries, dropping the ones SPARQL cannot address.
        /// </summary>
        /// <remarks>
        /// Blank node identifiers are <b>skipped rather than serialized</b>. A blank node label is
        /// not a legal <c>DataBlockValue</c> (<c>iri | RDFLiteral | NumericLiteral |
        /// BooleanLiteral | 'UNDEF'</c>) and is not legal in a <c>FILTER</c> expression either, so
        /// there is no query shape that can address one by label — a label in a query is an
        /// existential variable, not a reference. <see cref="SerializeUri"/> would happily emit a
        /// bare <c>_:b0</c> and the store would reject the whole query, taking the addressable
        /// subjects down with it. Callers that need the stricter contract reject blank ids before
        /// calling; <c>ResourceCache.LoadCachedValues</c> instead materializes whatever does not
        /// come back as an unresolved resource, which is the right outcome here.
        /// <para>
        /// Yields nothing for an empty, all-blank or <c>null</c> subject set, so a caller that
        /// iterates the result issues no query at all rather than an unconstrained one.
        /// </para>
        /// </remarks>
        /// <param name="variable">The variable to bind, including its leading <c>?</c>.</param>
        /// <param name="uris">The subjects to bind it to.</param>
        /// <param name="batchSize">The maximum number of subjects per block.</param>
        internal static IEnumerable<string> GenerateSubjectBindings(string variable, IEnumerable<Uri> uris, int batchSize = SubjectBindingBatchSize)
        {
            // Validated eagerly, outside the iterator below: a check inside one does not run until the
            // caller's foreach, which reports the bad argument at the consumer rather than at the call.
            if (string.IsNullOrEmpty(variable))
            {
                throw new ArgumentException("A subject binding needs a variable to bind.", nameof(variable));
            }

            if (batchSize < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(batchSize));
            }

            return GenerateSubjectBindingsCore(variable, uris, batchSize);
        }

        private static IEnumerable<string> GenerateSubjectBindingsCore(string variable, IEnumerable<Uri> uris, int batchSize)
        {
            if (uris == null)
            {
                yield break;
            }

            var batch = new List<Uri>(batchSize);

            foreach (Uri uri in uris)
            {
                // CanBeQuerySubject, which is broader than the IsBlankId property alone: a
                // consumer-built new UriRef("_:0", UriKind.RelativeOrAbsolute) does not set the
                // property, and letting that through puts a bare label into the block, where it is not
                // a legal DataBlockValue and fails the whole batch. Binding a blank node is futile in
                // any case -- a bound IRI term never matches a blank-node subject -- so the caller
                // gets it back unresolved, which is what ResourceCache already does for a link that
                // did not come back.
                if (!uri.CanBeQuerySubject())
                {
                    continue;
                }

                batch.Add(uri);

                if (batch.Count == batchSize)
                {
                    yield return GenerateSubjectBinding(variable, batch);

                    batch.Clear();
                }
            }

            if (batch.Count > 0)
            {
                yield return GenerateSubjectBinding(variable, batch);
            }
        }

        /// <summary>
        /// Serializes a resource.
        /// </summary>
        /// <param name="resource">A resource.</param>
        /// <param name="ignoreUnmappedProperties">Ignores all unmapped properties for serialization.</param>
        /// <returns></returns>
        public static string SerializeResource(IResource resource, bool ignoreUnmappedProperties=false)
        {
            var valueList = resource.ListValues(ignoreUnmappedProperties);

            if (!valueList.Any())
            {
                return string.Empty;
            }

            string subject = SerializeUri(resource.Uri);

            StringBuilder result = new StringBuilder(subject);
            result.Append(' ');

            // Every literal the store holds in another form than Trinity's is written as it is stored, so
            // replacing a whole resource does not change the datatypes of what nobody edited (ADR-0056).
            StoredTerms stored = (resource as Resource)?.StoredTerms;

            foreach (var value in valueList)
            {
                if (value.Item2 == null)
                {
                    continue;
                }

                foreach (string term in StoredTerms.GetWritten(stored, new HeldValue(value.Item1, value.Item2)))
                {
                    result.Append(term).Append("; ");
                }
            }

            result[result.Length - 2] = '.';

            return result.ToString();
        }

        /// <summary>
        /// Serializes a property and one of its values as a SPARQL <c>predicate object</c> fragment.
        /// </summary>
        /// <param name="property">The property.</param>
        /// <param name="value">The value.</param>
        /// <returns>A SPARQL fragment such as <c>&lt;http://…/name&gt; 'Alice'</c>.</returns>
        internal static string SerializePredicateObject(Property property, object value)
        {
            return string.Format("{0} {1}", SerializeUri(property.Uri), SerializeValue(value));
        }

        /// <summary>
        /// Computes the difference between a resource's current values and the values last known to be
        /// in the backing store, so that a commit writes only what the caller actually changed.
        /// </summary>
        /// <remarks>
        /// This is what keeps a commit from overwriting a whole resource. Two callers that each load the
        /// same resource and add a different value both keep their addition, because neither one's update
        /// mentions the other's triple. Without it, the second writer's full re-serialization — which
        /// never contained the first writer's value — silently erases it.
        ///
        /// Removals are computed against the resource's complete value list, never the filtered one, so
        /// <paramref name="ignoreUnmappedProperties"/> can only ever suppress a write, never cause a
        /// delete.
        /// </remarks>
        /// <param name="resource">The resource being committed.</param>
        /// <param name="ignoreUnmappedProperties">Set this to true to write only mapped properties.</param>
        /// <param name="deleteTriples">Receives the <c>predicate object</c> fragments to remove.</param>
        /// <param name="insertTriples">Receives the <c>predicate object</c> fragments to add.</param>
        /// <returns>
        /// False if the resource has never been synchronized, in which case no delta can be computed and
        /// the caller must fall back to replacing the resource wholesale.
        /// </returns>
        public static bool TrySerializeResourceDelta(Resource resource, bool ignoreUnmappedProperties, out List<string> deleteTriples, out List<string> insertTriples)
        {
            deleteTriples = null;
            insertTriples = null;

            var persisted = resource.PersistedValues;

            if (persisted == null)
            {
                return false;
            }

            var current = SerializeValueSet(resource, ignoreUnmappedProperties);

            // Removals are judged against everything the resource currently holds, so a value excluded
            // from the write by the filter is never mistaken for a deletion.
            var currentForRemoval = ignoreUnmappedProperties ? SerializeValueSet(resource, false) : current;

            var removed = persisted.Where(v => !currentForRemoval.Contains(v)).ToList();
            var added = current.Where(v => !persisted.Contains(v)).ToList();

            // The comparison above is between values. What the store holds for one can be another term than
            // Trinity writes, and then that is the one to delete: "7"^^xsd:int deletes nothing where the store
            // holds "7"^^xsd:integer, and both the old and the new value remained (ADR-0056, #79).
            StoredTerms stored = resource.StoredTerms;

            // Two values can share a term: an int and the TypedLiteral the caller replaced it with. It is not
            // deleted then. In one modify the insert would put it back, but a layered view stages the two in the
            // other order.
            deleteTriples = ExceptTerms(removed.SelectMany(v => StoredTerms.GetDeleted(stored, v)), removed, currentForRemoval, stored);

            // Nor is it inserted if it is all there is to write. Beside a delete it is, because the store may
            // take the two terms for one.
            insertTriples = deleteTriples.Count > 0
                ? added.SelectMany(v => StoredTerms.GetWritten(stored, v)).Distinct().ToList()
                : ExceptTerms(added.SelectMany(v => StoredTerms.GetWritten(stored, v)), added, persisted, stored);

            return true;
        }

        /// <summary>
        /// The terms of some values, without those that another set of values is written as too.
        /// </summary>
        private static List<string> ExceptTerms(IEnumerable<string> terms, List<HeldValue> values, HashSet<HeldValue> others, StoredTerms stored)
        {
            if (values.Count == 0)
            {
                return new List<string>();
            }

            var excluded = new HashSet<string>(
                others.SelectMany(v => StoredTerms.GetWritten(stored, v)).Select(HeldValue.Normalize), StringComparer.Ordinal);

            return terms.Distinct().Where(t => !excluded.Contains(HeldValue.Normalize(t))).ToList();
        }

        /// <summary>
        /// The triples a resource is written as, as <c>predicate object</c> fragments.
        /// </summary>
        /// <remarks>
        /// For a layered model, which stages a resource that has no snapshot yet - a newly created one - by
        /// treating every value it holds as an addition.
        /// </remarks>
        internal static IEnumerable<string> SerializeWrittenTerms(Resource resource, bool ignoreUnmappedProperties)
        {
            return SerializeValueSet(resource, ignoreUnmappedProperties)
                .SelectMany(v => StoredTerms.GetWritten(resource.StoredTerms, v));
        }

        /// <summary>
        /// The resource's values, for comparing two states of it.
        /// </summary>
        /// <remarks>
        /// What the store holds for a value can be another term than the one named here; see
        /// <see cref="StoredTerms"/>.
        /// </remarks>
        internal static HashSet<HeldValue> SerializeValueSet(IResource resource, bool ignoreUnmappedProperties)
        {
            var result = new HashSet<HeldValue>();

            foreach (var value in resource.ListValues(ignoreUnmappedProperties))
            {
                if (value.Item2 == null)
                {
                    continue;
                }

                result.Add(new HeldValue(value.Item1, value.Item2));
            }

            return result;
        }

        /// <summary>
        /// Generate the dataset clause for a given model.
        /// </summary>
        /// <param name="model">A model.</param>
        /// <returns></returns>
        public static string GenerateDatasetClause(IModel model)
        {
            if (model == null)
            {
                return "";
            }

            if (model is ILayeredModel layered)
            {
                // A materialized view holds its effective triples in one ordinary graph, so a plain
                // FROM is right. Otherwise FROM would merge the three layers into the default graph,
                // which is union - the overlay needs them addressable by name instead.
                return layered.IsMaterialized
                    ? "FROM " + SerializeIriRef(layered.Materialized.Uri) + " "
                    : LayeredModelSparql.NamedDatasetClause(layered);
            }

            if (model is IModelGroup)
            {
                return GenerateDatasetClause(model as IModelGroup);
            }

            return "FROM " + SerializeIriRef(model.Uri) + " ";
        }

        /// <summary>
        /// Generate a dataset clause for a model group.
        /// </summary>
        /// <param name="modelGroup">A model group.</param>
        /// <returns></returns>
        public static string GenerateDatasetClause(IModelGroup modelGroup)
        {
            if (modelGroup is ModelGroup)
            {
                return (modelGroup as ModelGroup).DatasetClause;
            }
            else
            {
                return GenerateDatasetClause(modelGroup as IEnumerable<IModel>);
            }
        }

        /// <summary>
        /// Generate a dataset clause for an enumeration of models.
        /// </summary>
        /// <param name="models">An enumeration of models.</param>
        /// <returns></returns>
        public static string GenerateDatasetClause(IEnumerable<IModel> models)
        {
            if (!models.Any())
            {
                return "";
            }

            StringBuilder resultBuilder = new StringBuilder();

            foreach (var model in models)
            {
                resultBuilder.Append("FROM ");
                resultBuilder.Append(SparqlSerializer.SerializeIriRef(model.Uri));
                resultBuilder.Append(" ");
            }

            return resultBuilder.ToString();
        }

        /// <summary>
        /// Serialize a count query for the given SPARQL query.
        /// </summary>
        /// <param name="model">The model to be queried.</param>
        /// <param name="query">The query which results should be counted.</param>
        /// <returns></returns>
        public static string SerializeCount(IModel model, ISparqlQuery query)
        {
            string variable = "?" + query.GetGlobalScopeVariableNames()[0];
            string from = GenerateDatasetClause(model);
            string where = query.GetRootGraphPattern();

            StringBuilder queryBuilder = new StringBuilder();

            // The caller's declarations: parsing this text again would read a prefix in the namespace registered
            // for it, or fail for one that is not registered, a default prefix or a base.
            queryBuilder.Append(query.GetPrologue());
            queryBuilder.Append("SELECT ( COUNT(DISTINCT ");
            queryBuilder.Append(variable);
            queryBuilder.Append(") AS ?count )");
            queryBuilder.Append(from);
            queryBuilder.Append(" WHERE { ");
            queryBuilder.Append(where);
            queryBuilder.Append(" }");

            return queryBuilder.ToString();
        }

        /// <summary>
        /// Generate a query which returns the URIs of all resources selected in a given query.
        /// </summary>
        /// <param name="model">The model to be queried.</param>
        /// <param name="query">The SPARQL query which provides resources.</param>
        /// <param name="offset">Offset solution modifier.</param>
        /// <param name="limit">Limit solution modifier.</param>
        /// <returns></returns>
        public static string SerializeFetchUris(IModel model, ISparqlQuery query, int offset = -1, int limit = -1)
        {
            string variable = "?" + query.GetGlobalScopeVariableNames()[0];
            string from = GenerateDatasetClause(model);
            string where = query.GetRootGraphPattern();
            string orderby = query.GetRootOrderByClause();

            StringBuilder queryBuilder = new StringBuilder();

            // The caller's declarations. GetDeclaredPrefixes() gives only the names, and the PREFIX <name> written
            // from them was a syntax error for any query that declared one (#73).
            queryBuilder.Append(query.GetPrologue());
            queryBuilder.Append("SELECT DISTINCT ");
            queryBuilder.Append(variable);

            // The dataset clause does not start with a space. Without one, Virtuoso read the variable and FROM as
            // one name, ?sFROM, and the model's IRI as a second column (#73).
            queryBuilder.Append(' ');
            queryBuilder.Append(from);
            queryBuilder.Append(" WHERE { ");
            queryBuilder.Append(where);
            queryBuilder.Append(" } ");
            queryBuilder.Append(orderby);

            if (offset != -1)
            {
                queryBuilder.Append(" OFFSET ");
                queryBuilder.Append(offset);
            }

            if (limit != -1)
            {
                queryBuilder.Append(" LIMIT ");
                queryBuilder.Append(limit);
            }

            return queryBuilder.ToString();
        }

        /// <summary>
        /// Add an offset or limit solution modifier to a given SPARQL query.
        /// </summary>
        /// <remarks>
        /// <para>
        /// The page is a sub-select of the subjects, and it comes <b>first</b>, ahead of the <c>?s ?p ?o</c> that
        /// reads their triples. Written the other way round, an engine that evaluates in written order reads every
        /// triple of the dataset before it joins the page: 219 ms against 2.7 ms on Fuseki at 400k triples (#102).
        /// The LINQ provider's paging has the same order for the same reason (ADR-0041).
        /// </para>
        /// <para>
        /// The sub-select carries the caller's <c>ORDER BY</c>, as <see cref="SerializeFetchUris"/> does, or the
        /// page would hold arbitrary members. That fixes which resources are on a page, not their order within it:
        /// SPARQL does not require the outer join to keep a sub-select's order.
        /// </para>
        /// </remarks>
        /// <param name="model">The model to be queried.</param>
        /// <param name="query">The SPARQL query to be executed.</param>
        /// <param name="offset">Offset solution modifier.</param>
        /// <param name="limit">Limit solution modifier.</param>
        /// <returns></returns>
        public static string SerializeOffsetLimit(IModel model, ISparqlQuery query, int offset = -1, int limit = -1)
        {
            string variable = "?" + query.GetGlobalScopeVariableNames()[0];
            string from = GenerateDatasetClause(model);
            string where = query.GetRootGraphPattern();
            string orderBy = query.GetRootOrderByClause();

            // The inner pattern already carries the overlay - it came from the query root graph
            // pattern - but the outer triple pattern this method adds does not, and unguarded it
            // would fetch the paged resources triples straight from the baseline, removals
            // included. Wrap it too.
            // A materialized view needs no guard here: its effective triples are already one graph,
            // which the dataset clause above selects.
            string outer = model is ILayeredModel layeredModel && !layeredModel.IsMaterialized
                ? LayeredModelSparql.OverlayOfPage(layeredModel, variable, "?p", "?o", limit == -1 ? (int?)null : limit)
                : string.Format("{0} ?p ?o .", variable);

            // A model group's graphs may hold the same triple, and three of the five stores return it once for each.
            string select = model is IModelGroup ? "SELECT DISTINCT" : "SELECT";

            StringBuilder resultBuilder = new StringBuilder();
            resultBuilder.Append(query.GetPrologue());
            resultBuilder.AppendFormat("{0} {1} ?p ?o {2} WHERE {{ ", select, variable, from);
            resultBuilder.AppendFormat("{{ SELECT DISTINCT {0} WHERE {{ {1} }}", variable, where);

            if (!string.IsNullOrEmpty(orderBy))
            {
                resultBuilder.Append(' ');
                resultBuilder.Append(orderBy);
            }

            if (offset != -1)
            {
                resultBuilder.Append(" OFFSET ");
                resultBuilder.Append(offset);
            }

            if (limit != -1)
            {
                resultBuilder.Append(" LIMIT ");
                resultBuilder.Append(limit);
            }

            resultBuilder.Append(" } ");
            resultBuilder.Append(outer);
            resultBuilder.Append(" }");

            return resultBuilder.ToString();
        }

        #endregion
    }
}
