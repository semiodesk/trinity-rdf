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
using System.Linq;
using System.Numerics;
using System.Text;
using System.Text.RegularExpressions;
using VDS.RDF.Parsing.Tokens;

namespace Semiodesk.Trinity
{
    /// <summary>
    /// A view paged by key rather than by offset: which nodes it shows, in which order, and the subgraph shown for
    /// each (ADR-0059).
    /// </summary>
    /// <remarks>
    /// <para>
    /// The <b>focus query</b> is a <c>SELECT</c> of two variables: the focus node, then its key. A page holds the
    /// focus nodes after the cursor, ordered by key and then by the text of their IRI. A node with several keys is
    /// placed by its latest key when the view is descending, and by its earliest otherwise.
    /// </para>
    /// <para>
    /// The <b>view query</b> is a <c>CONSTRUCT</c> whose <c>WHERE</c> clause uses the focus variable. For a page,
    /// the focus variable is bound to the page's nodes with <c>VALUES</c>, and the constructed triples are the
    /// page's subgraph.
    /// </para>
    /// <code>
    /// var view = new KeysetView(
    ///     new SparqlQuery("SELECT ?e ?date WHERE { ?e a ex:Event ; ex:date ?date }"),
    ///     new SparqlQuery("CONSTRUCT { ?e ?p ?o } WHERE { ?e ?p ?o }"),
    ///     descending: true);
    ///
    /// KeysetPage page = model.GetPage(view, 20, token == null ? null : KeysetCursor.Parse(token));
    /// </code>
    /// <para>
    /// A view is checked when it is made and copies both queries then, parameters included: binding either query
    /// afterwards does not change it. It holds no state and can be shared between threads.
    /// </para>
    /// <para>What a page does not do:</para>
    /// <list type="bullet">
    ///   <item>The two queries are not one transaction. A node can change between them.</item>
    ///   <item>A node whose key is unbound, an IRI, a blank node or a literal with a language tag is not in the
    ///   view.</item>
    ///   <item>Keys must be numbers, strings, <c>xsd:date</c> or <c>xsd:dateTime</c> values: a page refuses any
    ///   other key, which the stores do not compare as they order it. They must also be comparable with each other:
    ///   SPARQL cannot compare a string with a number, or an <c>xsd:dateTime</c> with a zone with one without, and a
    ///   node whose key cannot be compared with the cursor's is missing from the pages after it.</item>
    /// </list>
    /// </remarks>
    public sealed class KeysetView
    {
        #region Members

        /// <summary>
        /// The most nodes a page can hold: as many as one <c>VALUES</c> block binds (ADR-0046).
        /// </summary>
        public const int MaxPageSize = SparqlSerializer.SubjectBindingBatchSize;

        /// <summary>
        /// Whether pages run from the latest key to the earliest.
        /// </summary>
        public bool Descending { get; }

        private readonly string _prologue;

        private readonly string _pattern;

        private readonly string _focusVariable;

        private readonly string _keyVariable;

        /// <summary>
        /// The variable the page query binds the key it orders by to: not one of the focus query's.
        /// </summary>
        private readonly string _orderVariable;

        /// <summary>
        /// The variable the page query binds the text of the focus node's IRI to: not one of the focus query's.
        /// </summary>
        private readonly string _iriVariable;

        private const string Xsd = "http://www.w3.org/2001/XMLSchema#";

        /// <summary>
        /// The datatypes of the keys a page can be cut after: those every store compares with <c>&lt;</c> and
        /// <c>=</c> as it orders them. A string without a datatype is one too.
        /// </summary>
        /// <remarks>
        /// Measured, with another key the stores lose the nodes after the first page, or Virtuoso repeats one
        /// forever: <c>xsd:anyURI</c>, <c>xsd:token</c> and a datatype of one's own on every store, a boolean on
        /// Oxigraph and <c>xsd:gYear</c> in memory (ADR-0059).
        /// </remarks>
        private static readonly HashSet<string> OrderedDatatypes = new HashSet<string>(new[]
        {
            "string", "dateTime", "date",
            "decimal", "float", "double",
            "integer", "long", "int", "short", "byte",
            "nonNegativeInteger", "positiveInteger", "nonPositiveInteger", "negativeInteger",
            "unsignedLong", "unsignedInt", "unsignedShort", "unsignedByte"
        }.Select(name => Xsd + name), StringComparer.Ordinal);

        private readonly bool _focusInference;

        private readonly string _view;

        private readonly bool _viewInference;

        #endregion

        #region Constructors

        /// <summary>
        /// Makes a view from its two queries.
        /// </summary>
        /// <param name="focus">A <c>SELECT</c> of the focus node and its key, in that order, without
        /// <c>ORDER BY</c>, <c>LIMIT</c>, <c>OFFSET</c>, <c>GROUP BY</c> or <c>HAVING</c>: the page adds those.</param>
        /// <param name="view">A <c>CONSTRUCT</c> whose <c>WHERE</c> clause uses the focus node's variable.</param>
        /// <param name="descending"><c>true</c> to page from the latest key to the earliest.</param>
        /// <exception cref="ArgumentNullException">A query is <c>null</c>.</exception>
        /// <exception cref="ArgumentException">A query does not have the form described here, has a parameter
        /// without a value, or has been run against a model.</exception>
        public KeysetView(ISparqlQuery focus, ISparqlQuery view, bool descending)
        {
            if (focus == null)
            {
                throw new ArgumentNullException(nameof(focus));
            }

            if (view == null)
            {
                throw new ArgumentNullException(nameof(view));
            }

            Descending = descending;

            // Copies: a caller's query is changed by running it, which adds the model's graphs to it.
            SparqlQuery f = Copy(focus, nameof(focus));
            SparqlQuery v = Copy(view, nameof(view));

            SparqlQueryPreprocessor fp = f.Preprocessor;

            if (f.QueryType != SparqlQueryType.Select)
            {
                throw Refuse(nameof(focus), "must be a SELECT.");
            }

            if (fp.OutermostIndex(Token.ALL) >= 0)
            {
                throw Refuse(nameof(focus), "must name its two variables, the focus node and then its key, not SELECT *.");
            }

            string[] variables = f.GetGlobalScopeVariableNames();

            if (variables.Length != 2)
            {
                throw Refuse(nameof(focus),
                    "must select exactly two variables, the focus node and then its key, and no expression. It selects "
                    + string.Join(", ", variables.Select(n => "?" + n)) + ".");
            }

            // The page reads both from the pattern, where a variable only an expression or nothing binds is unbound:
            // every node would drop out of the view, without an error.
            if (fp.OutermostIndex(Token.AS) >= 0)
            {
                throw Refuse(nameof(focus), "must select its two variables as its pattern binds them, not an expression.");
            }

            foreach (string variable in variables)
            {
                if (!fp.IsUsedInWhereClause(variable))
                {
                    throw Refuse(nameof(focus), $"must bind ?{variable} in its WHERE clause, or no node is in the view.");
                }
            }

            foreach (var clause in new[]
            {
                (Token.ORDERBY, "ORDER BY"), (Token.LIMIT, "LIMIT"), (Token.OFFSET, "OFFSET"),
                (Token.GROUPBY, "GROUP BY"), (Token.HAVING, "HAVING"), (Token.VALUES, "VALUES")
            })
            {
                if (fp.OutermostIndex(clause.Item1) >= 0)
                {
                    throw Refuse(nameof(focus), $"must not have a {clause.Item2} clause of its own: the page groups, orders and limits it.");
                }
            }

            RequireNoDatasetClause(f, nameof(focus));

            _prologue = fp.GetPrologue();
            _pattern = f.GetRootGraphPattern();
            _focusVariable = variables[0];
            _keyVariable = variables[1];
            _focusInference = focus.IsInferenceEnabled;

            ISet<string> used = fp.GetVariableNames();

            _orderVariable = Unused(used, "keysetKey");
            _iriVariable = Unused(used, "keysetIri");

            SparqlQueryPreprocessor vp = v.Preprocessor;

            if (v.QueryType != SparqlQueryType.Construct)
            {
                throw Refuse(nameof(view), "must be a CONSTRUCT.");
            }

            if (vp.GetWhereClauseIndex() < 0)
            {
                throw Refuse(nameof(view),
                    "must write its template out. In the short form CONSTRUCT WHERE { … }, the VALUES block the page adds "
                    + "to the WHERE clause would be part of the template.");
            }

            if (!vp.IsUsedInWhereClause(_focusVariable))
            {
                throw Refuse(nameof(view), $"must use ?{_focusVariable}, the focus node, in its WHERE clause, or each page would hold the whole view.");
            }

            foreach (var clause in new[] { (Token.LIMIT, "LIMIT"), (Token.OFFSET, "OFFSET") })
            {
                if (vp.OutermostIndex(clause.Item1) >= 0)
                {
                    throw Refuse(nameof(view), $"must not have a {clause.Item2} clause: it would cut a page's subgraph short.");
                }
            }

            RequireNoDatasetClause(v, nameof(view));

            _view = v.ToString();
            _viewInference = view.IsInferenceEnabled;
        }

        #endregion

        #region Methods

        /// <summary>
        /// Reads a page of the view.
        /// </summary>
        internal KeysetPage GetPage(IModel model, int size, KeysetCursor after)
        {
            if (model == null)
            {
                throw new ArgumentNullException(nameof(model));
            }

            if (size < 1 || size > MaxPageSize)
            {
                throw new ArgumentOutOfRangeException(nameof(size), size, $"A page holds from 1 to {MaxPageSize} nodes.");
            }

            if (after != null && after.Descending != Descending)
            {
                throw new ArgumentException(
                    $"The cursor was made for a view paged {Direction(after.Descending)}, and this one is paged {Direction(Descending)}.",
                    nameof(after));
            }

            if (after != null && !IsOrdered(after.Key))
            {
                throw new ArgumentException(
                    $"The cursor's key has the datatype {DatatypeOf(after.Key)}, after which no page can be cut. {OrderedKeys}",
                    nameof(after));
            }

            if (after != null && !IsComparable(after.Key))
            {
                throw new ArgumentException(
                    $"The cursor's key, {SparqlSerializer.SerializeValue(after.Key)}, compares with no value, so no page can follow it. "
                    + Incomparable,
                    nameof(after));
            }

            if (model is ILayeredModel layered && !layered.IsMaterialized)
            {
                throw new NotSupportedException(
                    "A layered model refuses the view's CONSTRUCT query unless it is materialized. Create it with a graph "
                    + "for its effective triples (ADR-0042).");
            }

            var rows = model.ExecuteQuery(new SparqlQuery(GetPageQuery(size, after)), _focusInference)
                .GetBindings(exactTerms: true)
                .ToList();

            var nodes = new List<UriRef>(rows.Count);
            var keys = new List<object>(rows.Count);

            // Every row, the one after the page included: a key the page cannot be cut after is refused before a
            // client holds a cursor, rather than the next page coming back short.
            foreach (BindingSet row in rows)
            {
                if (!row.TryGetValue(_iriVariable, out object iri))
                {
                    throw new InvalidOperationException("The store gave no IRI for a node of the page.");
                }

                var node = new UriRef(TextOf(iri));

                // A store gives no aggregate where it cannot compare a node's keys with each other.
                if (!row.TryGetValue(_orderVariable, out object key))
                {
                    throw new NotSupportedException(
                        $"The store gave no key for {SparqlSerializer.SerializeIriRef(node)}: it cannot compare that node's "
                        + "keys with each other, so the node has no latest or earliest one.");
                }

                if (!IsOrdered(key))
                {
                    throw new NotSupportedException(
                        $"The key of {SparqlSerializer.SerializeIriRef(node)} has the datatype {DatatypeOf(key)}, after which no page can "
                        + $"be cut. {OrderedKeys}");
                }

                if (!IsComparable(key))
                {
                    throw new NotSupportedException(
                        $"The key of {SparqlSerializer.SerializeIriRef(node)}, {SparqlSerializer.SerializeValue(key)}, compares with no value, "
                        + $"so the node has no place in the view. {Incomparable}");
                }

                nodes.Add(node);
                keys.Add(key);
            }

            List<UriRef> focus = nodes.Take(size).ToList();

            KeysetCursor next = null;

            if (rows.Count > size)
            {
                next = new KeysetCursor(keys[size - 1], focus[size - 1], Descending);
            }

            var statements = new List<Statement>();

            if (focus.Count > 0)
            {
                statements.AddRange(model.ExecuteQuery(GetViewQuery(focus), _viewInference).GetStatements());
            }

            return new KeysetPage(focus, next, statements);
        }

        /// <summary>
        /// The query for the nodes of a page, and one more, which tells whether there is a next page.
        /// </summary>
        /// <remarks>
        /// <para>
        /// The focus query's pattern is grouped by its focus node, which takes the latest or earliest key. Only an IRI
        /// is a focus node, and only a key without a language tag counts: <c>LANG</c> is an error for a non-literal,
        /// which a filter takes for false. Not <c>isLiteral</c>, <c>isBlank</c> or <c>sameTerm</c>: Oxigraph cannot
        /// parse those as the preprocessor writes them (#78).
        /// </para>
        /// <para>
        /// The page is ordered by four things in turn: the key's value, the key's text, the key's datatype and the
        /// text of the focus node's IRI. After a cursor, a node comes if it comes after the cursor in that order,
        /// which <c>HAVING</c> spells out, so the order and the filter agree on every store. The cursor's values are
        /// written by <see cref="SparqlSerializer"/> (ADR-0052).
        /// </para>
        /// <para>
        /// The text and the datatype are there for keys equal in value but written as different terms: 7 as an
        /// <c>xsd:int</c> and as an <c>xsd:integer</c>, or one instant in two time zones. Jena orders those by their
        /// text and then their datatype before it reaches the next condition, where the other stores take them for
        /// equal. With the IRI next, Fuseki's pages lost nodes; with these two levels, every store orders such keys as
        /// Jena does.
        /// </para>
        /// <para>
        /// The focus node is read as <c>STR</c> of its IRI, not as the IRI. dotNetRDF's result parsers give an IRI
        /// outside ASCII back percent-encoded, while the store compares and sorts the text it holds, so a cursor
        /// holding the parsed spelling let the same nodes through again, and a view query binding it found nothing.
        /// </para>
        /// <para>
        /// The query has one level, and everything after its <c>GROUP BY</c> is an aggregate: <c>MIN(STR(?e))</c>
        /// rather than <c>STR(?e)</c>, which is the same for a group of one node. Virtuoso 7.2 answers the other shapes
        /// wrongly or not at all. It ignores an <c>ORDER BY</c> on an aggregate a sub-select returns, and a sub-select
        /// returning <c>STR(?e)</c> lost its rows. A <c>HAVING</c> mixing an aggregate with <c>STR(?e)</c> stops its
        /// compiler (<c>SQI01: loop in dfe_next</c>, and <c>SQ156</c> for an <c>IF</c>).
        /// </para>
        /// <para>
        /// Two comparisons are spelled for Virtuoso, and mean the same on every other store. The cursor's IRI is
        /// compared as <c>STR(&lt;iri&gt;)</c>: against a string literal, Virtuoso compares the text of an IRI
        /// wrongly beyond ASCII. A string key is compared as <c>STR</c> of the aggregate: Virtuoso finds no string
        /// <c>MAX</c> or <c>MIN</c> less than, greater than or equal to any literal, but compares its <c>STR</c>
        /// correctly. Only a string key: <c>STR</c> of a number or a date would compare its text, and 10 would come
        /// before 7.
        /// </para>
        /// </remarks>
        internal string GetPageQuery(int size, KeysetCursor after)
        {
            string e = "?" + _focusVariable;
            string key = (Descending ? "MAX" : "MIN") + "(?" + _keyVariable + ")";
            string text = "STR(" + key + ")";
            string type = "STR(DATATYPE(" + key + "))";
            string iri = "MIN(STR(" + e + "))";
            string direction = Descending ? "DESC" : "ASC";

            var query = new StringBuilder();

            query.Append(_prologue).Append(' ');
            query.Append("SELECT (").Append(key).Append(" AS ?").Append(_orderVariable).Append(") ")
                .Append('(').Append(iri).Append(" AS ?").Append(_iriVariable).Append(") ");
            query.Append("WHERE { ").Append(_pattern).Append(" FILTER(isIRI(").Append(e).Append(") && LANG(?").Append(_keyVariable).Append(") = \"\") } ");
            query.Append("GROUP BY ").Append(e).Append(' ');

            if (after != null)
            {
                string op = Descending ? " < " : " > ";
                string compared = key;
                string afterKey;

                if (IsText(after.Key, out string afterText))
                {
                    compared = text;
                    afterKey = SparqlSerializer.SerializeString(afterText);
                }
                else
                {
                    afterKey = SparqlSerializer.SerializeValue(after.Key);
                    afterText = ((TypedLiteral)after.Key).Value;
                }

                string afterTextLiteral = SparqlSerializer.SerializeString(afterText);
                string afterType = SparqlSerializer.SerializeString(DatatypeOf(after.Key));
                string afterIri = "STR(" + SparqlSerializer.SerializeIriRef(after.Focus) + ")";

                query.Append("HAVING (")
                    .Append(compared).Append(op).Append(afterKey).Append(" || (").Append(compared).Append(" = ").Append(afterKey).Append(" && (")
                    .Append(text).Append(op).Append(afterTextLiteral).Append(" || (").Append(text).Append(" = ").Append(afterTextLiteral).Append(" && (")
                    .Append(type).Append(op).Append(afterType).Append(" || (").Append(type).Append(" = ").Append(afterType).Append(" && ")
                    .Append(iri).Append(" > ").Append(afterIri)
                    .Append(")))))) ");
            }

            // The text and the datatype are ordered by as expressions: projected beside the key, dotNetRDF leaves
            // the datatype unbound, and its ordering of the nodes that tie on the key then goes wrong.
            query.Append("ORDER BY ")
                .Append(direction).Append("(?").Append(_orderVariable).Append(") ")
                .Append(direction).Append('(').Append(text).Append(") ")
                .Append(direction).Append('(').Append(type).Append(") ")
                .Append('?').Append(_iriVariable).Append(' ');
            query.Append("LIMIT ").Append(size + 1);

            return query.ToString();
        }

        /// <summary>
        /// The view query, with the focus variable bound to the nodes of a page.
        /// </summary>
        internal SparqlQuery GetViewQuery(IEnumerable<UriRef> focus)
        {
            var query = new SparqlQuery(_view);

            query.Preprocessor.InsertIntoWhereClause(string.Concat(SparqlSerializer.GenerateSubjectBindings("?" + _focusVariable, focus)));

            return query;
        }

        /// <summary>
        /// A copy of a caller's query, with its parameters bound.
        /// </summary>
        private static SparqlQuery Copy(ISparqlQuery query, string parameter)
        {
            if (query.Model != null)
            {
                throw Refuse(parameter,
                    "has been run against a model, which added the model's graphs to it as FROM clauses. Make the view "
                    + "from a query that has not been run.");
            }

            string text;

            try
            {
                text = query.ToString();
            }
            catch (KeyNotFoundException e)
            {
                throw new ArgumentException($"The {parameter} query of a keyset view has a parameter without a value. {e.Message}", parameter, e);
            }

            return new SparqlQuery(text);
        }

        /// <summary>
        /// The keys a page can be cut after, for a message.
        /// </summary>
        private const string OrderedKeys = "Keys must be numbers, strings, xsd:date or xsd:dateTime values, because those are the "
            + "ones every store compares as it orders them (ADR-0059).";

        /// <summary>
        /// Whether a page can be cut after a key: one of <see cref="OrderedDatatypes"/>.
        /// </summary>
        private static bool IsOrdered(object key)
        {
            return key is string || (key is TypedLiteral literal && OrderedDatatypes.Contains(literal.Datatype.OriginalString));
        }

        /// <summary>
        /// Why a key that compares with no value is refused, for a message.
        /// </summary>
        private const string Incomparable = "NaN equals no value, itself included, and text its datatype does not allow makes every "
            + "comparison an error, so such a key has no place before or after any other (ADR-0059).";

        /// <summary>
        /// The integer datatypes without a fixed range, each with the signs it allows.
        /// </summary>
        /// <remarks>
        /// Checked as text, because the mapper reads them into .NET numbers, which a valid value can overflow.
        /// </remarks>
        private static readonly Dictionary<string, Func<int, bool>> UnboundedIntegers = new Dictionary<string, Func<int, bool>>(StringComparer.Ordinal)
        {
            [Xsd + "integer"] = sign => true,
            [Xsd + "nonNegativeInteger"] = sign => sign >= 0,
            [Xsd + "positiveInteger"] = sign => sign > 0,
            [Xsd + "nonPositiveInteger"] = sign => sign <= 0,
            [Xsd + "negativeInteger"] = sign => sign < 0
        };

        /// <summary>
        /// The lexical form of an <c>xsd:decimal</c>, which has no fixed range either.
        /// </summary>
        private static readonly Regex DecimalText = new Regex(@"^[ \t\r\n]*[+-]?([0-9]+(\.[0-9]*)?|\.[0-9]+)[ \t\r\n]*$", RegexOptions.CultureInvariant);

        /// <summary>
        /// Whether a key of a datatype a page can be cut after is a value that compares with other values: not NaN,
        /// and not text its datatype does not allow.
        /// </summary>
        /// <remarks>
        /// The datatype alone does not decide it. Measured in memory, after a cursor holding <c>"abc"^^xsd:int</c>
        /// the next page was empty and the view ended there, and paging from the earliest key never reached the
        /// node holding it. The in-memory engine orders NaN below every number, but a comparison with NaN is false
        /// by the rules SPARQL follows, so where it is placed depends on the store.
        /// </remarks>
        private static bool IsComparable(object key)
        {
            if (!(key is TypedLiteral literal))
            {
                return true;
            }

            string datatype = literal.Datatype.OriginalString;

            if (UnboundedIntegers.TryGetValue(datatype, out Func<int, bool> allows))
            {
                return BigInteger.TryParse(literal.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out BigInteger value)
                    && allows(value.Sign);
            }

            if (datatype == Xsd + "decimal")
            {
                return DecimalText.IsMatch(literal.Value);
            }

            switch (XsdTypeMapper.DeserializeTerm(literal))
            {
                case TypedLiteral _:
                    return false;
                case double d:
                    return !double.IsNaN(d);
                case float f:
                    return !float.IsNaN(f);
                default:
                    return true;
            }
        }

        /// <summary>
        /// The datatype of a key: <c>xsd:string</c> for a string.
        /// </summary>
        private static string DatatypeOf(object key)
        {
            return key is TypedLiteral literal ? literal.Datatype.OriginalString : TypedLiteral.XsdString.OriginalString;
        }

        /// <summary>
        /// Whether a key is text: a string, or a literal of the datatype <c>xsd:string</c>, which is the same term.
        /// </summary>
        private static bool IsText(object key, out string text)
        {
            switch (key)
            {
                case string s:
                    text = s;
                    return true;
                case TypedLiteral literal when literal.Datatype.Equals(TypedLiteral.XsdString):
                    text = literal.Value;
                    return true;
                default:
                    text = null;
                    return false;
            }
        }

        /// <summary>
        /// The text of a literal binding, which Virtuoso gives as an <c>xsd:string</c> when it says so.
        /// </summary>
        private static string TextOf(object term)
        {
            switch (term)
            {
                case string text:
                    return text;
                case TypedLiteral literal:
                    return literal.Value;
                default:
                    throw new InvalidOperationException($"The store gave {term?.GetType().Name ?? "nothing"} for the text of a focus node's IRI.");
            }
        }

        private static string Unused(ISet<string> used, string name)
        {
            string result = name;

            for (int i = 1; used.Contains(result); i++)
            {
                result = name + i;
            }

            return result;
        }

        private static void RequireNoDatasetClause(SparqlQuery query, string parameter)
        {
            if (query.GetDefaultModels().Any() || query.Preprocessor.NamedGraphs.Count > 0)
            {
                throw Refuse(parameter, "must not name graphs with FROM or FROM NAMED: the model decides which graphs are read.");
            }
        }

        private static ArgumentException Refuse(string parameter, string reason)
        {
            return new ArgumentException($"The {parameter} query of a keyset view {reason}", parameter);
        }

        private static string Direction(bool descending)
        {
            return descending ? "from the latest key to the earliest" : "from the earliest key to the latest";
        }

        #endregion
    }
}
