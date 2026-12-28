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
// Copyright (c) Semiodesk GmbH 2016

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using VDS.RDF.Parsing;
using VDS.RDF.Parsing.Tokens;

namespace Semiodesk.Trinity
{
    /// <summary>
    /// A simple SPARQL parser.
    /// </summary>
    /// <remarks>
    /// This class is primarily intended to support a limited range of query 
    /// preprocessing tasks such as setting the values of query parameters (@-variables)
    /// as quickly as possible. It does not aim to support the full SPARQL standard syntax.
    /// </remarks>
    public class SparqlPreprocessor : SparqlTokeniser
    {
        #region Members

        /// <summary>
        /// We use the list of tokens to generate the query string with bound parameters on demand.
        /// </summary>
        protected readonly List<IToken> Tokens = new List<IToken>();

        /// <summary>
        /// Type of the last read token.
        /// </summary>
        protected int PreviousTokenType;

        /// <summary>
        /// URIs of the graphs queried or manipulated by the query.
        /// </summary>
        /// <summary>
        /// Graphs named by a <c>FROM</c> operand, i.e. the query's default graph.
        /// </summary>
        public readonly HashSet<string> DefaultGraphs = new HashSet<string>();

        /// <summary>
        /// Graphs named by a <c>FROM NAMED</c> operand.
        /// </summary>
        /// <remarks>
        /// Kept apart from <see cref="DefaultGraphs"/> because the two clauses are independent:
        /// <c>FROM &lt;g&gt;</c> and <c>FROM NAMED &lt;g&gt;</c> may both appear for the same graph and
        /// mean different things. Conflating them makes <see cref="AddGraph"/> suppress a legitimate
        /// <c>FROM</c> as a duplicate of an unrelated <c>FROM NAMED</c>, which empties the default
        /// graph and silently returns no rows.
        /// </remarks>
        public readonly HashSet<string> NamedGraphs = new HashSet<string>();

        /// <summary>
        /// Namespace prefixes defined in the query.
        /// </summary>
        public readonly HashSet<string> DeclaredPrefixes = new HashSet<string>();

        /// <summary>
        /// Namespace prefixes referenced in the query.
        /// </summary>
        public readonly HashSet<string> UsedPrefixes = new HashSet<string>();

        /// <summary>
        /// The text to read, shared with the base class.
        /// </summary>
        private readonly LookaheadTextReader _input;

        /// <summary>
        /// The punctuation RDF 1.2 adds to SPARQL, the longer before the shorter one it starts with.
        /// </summary>
        /// <remarks>
        /// Each is one token. A store refuses <c>&lt;&lt; (</c> and <c>{ |</c>, so none may be written with a space
        /// inside.
        /// </remarks>
        private static readonly string[] TripleTermPunctuation = { "<<(", "<<", ")>>", ">>", "{|", "|}", "~" };

        /// <summary>
        /// Indicates if the query uses any of the punctuation RDF 1.2 adds to SPARQL.
        /// </summary>
        /// <remarks>
        /// A function such as <c>TRIPLE</c> does not count. A store that does not know one refuses it by name.
        /// </remarks>
        internal bool UsesTripleTerms { get; private set; }

        // PARAMETERS

        /// <summary>
        /// Names of the bindable query parameters starting with '@'.
        /// </summary>
        public readonly HashSet<string> Parameters = new HashSet<string>();

        /// <summary>
        /// Bound literal values of the query parameters.
        /// </summary>
        public readonly Dictionary<string, string> ParameterValues = new Dictionary<string, string>();

        /// <summary>
        /// Token types of the query parameters.
        /// </summary>
        public readonly Dictionary<string, int> ParameterTypes = new Dictionary<string, int>();

        /// <summary>
        /// The graph each graph parameter is bound to, as recorded in its clause's set, so that re-binding
        /// removes the entry it added.
        /// </summary>
        /// <remarks>
        /// Re-binding used to remove the bracketed serialization from <see cref="DefaultGraphs"/>, which
        /// holds the bare IRI, so the previous graph stayed recorded.
        /// </remarks>
        private readonly Dictionary<string, string> ParameterGraphs = new Dictionary<string, string>();

        /// <summary>
        /// The set a graph parameter's graph is recorded in: <see cref="NamedGraphs"/> after
        /// <c>FROM NAMED</c>, <see cref="DefaultGraphs"/> after <c>FROM</c>.
        /// </summary>
        private readonly Dictionary<string, HashSet<string>> ParameterGraphClauses = new Dictionary<string, HashSet<string>>();

        #endregion

        #region Constructors

        /// <summary>
        /// Creates a new instance of the <c>SparqlPreprocessor</c> class.
        /// </summary>
        /// <param name="input">A text reader.</param>
        /// <param name="syntax">SPARQL syntax level.</param>
        public SparqlPreprocessor(TextReader input, SparqlQuerySyntax syntax) :
            this(new LookaheadTextReader(input), syntax)
        {
        }

        private SparqlPreprocessor(LookaheadTextReader input, SparqlQuerySyntax syntax) :
            base(input, syntax)
        {
            _input = input;
        }

        #endregion

        #region Methods

        /// <summary>
        /// Starts analyzing the SPARQL query.
        /// </summary>
        /// <param name="declarePrefixes">Try to add prefix definitions for the namespaces used but not declared in the query.</param>
        public void Process(bool declarePrefixes)
        {
            IToken token;

            do
            {
                token = GetNextToken();

                Tokens.Add(token);
            }
            while (token.TokenType != Token.EOF);

            // Declare the globally registered RDF namespace prefixes used in the query.
            if (!declarePrefixes)
            {
                return;
            }

            foreach (string prefix in UsedPrefixes)
            {
                if (OntologyDiscovery.Namespaces.ContainsKey(prefix))
                {
                    Uri uri = OntologyDiscovery.Namespaces[prefix];

                    AddPrefix(prefix, uri);
                }
                else
                {
                    string msg = string.Format("The prefix '{0}' is not registered with any ontology in app.config", prefix);

                    throw new KeyNotFoundException(msg);
                }
            }
        }

        /// <summary>
        /// Gets the next parseable Token from the Input or raises an Error.
        /// </summary>
        /// <returns></returns>
        public override IToken GetNextToken()
        {
            IToken token;

            // We read all parameter tokens from the input before calling the base method.
            // This prevents the base method from throwing exceptions for invalid input.
            do
            {
                token = TryGetQueryParameter();

                if (token != null)
                {
                    Tokens.Add(token);
                }
            }
            while (token != null);

            // Sometimes the GetNextToken() function does not report the correct last (previous) token type.
            // We remeber the token type that has been read _before_ the current one.
            PreviousTokenType = LastTokenType;

            // Now proceed into the base class, unless the text is RDF 1.2 punctuation, which it does not know.
            token = TryGetTripleTermPunctuation() ?? base.GetNextToken();

            switch(token.TokenType)
            {
                case Token.PREFIX:
                    {
                        // We add the namespace prefix of the qualified name to the set of declared prefixes.
                        string prefix = token.Value.Split(':').FirstOrDefault();

                        if (!string.IsNullOrEmpty(prefix))
                        {
                            DeclaredPrefixes.Add(prefix);
                        }

                        break;
                    }
                case Token.QNAME:
                    {
                        // The function may substitute the token for a Parameter token..
                        token = ProcessQName(token);

                        break;
                    }
                case Token.URI:
                    {
                        token = ProcessUri(token);

                        break;
                    }
            }

            return token;
        }

        /// <summary>
        /// Reads the punctuation RDF 1.2 adds to SPARQL, if that is what comes next.
        /// </summary>
        /// <remarks>
        /// The base class throws at <c>&lt;&lt;</c> and <c>~</c>, and gives <c>{|</c> and <c>|}</c> tokens without
        /// text, so an annotation was sent without its brackets. Its RDF-star mode knows neither <c>&lt;&lt;(</c>
        /// nor <c>~</c>. Only the punctuation is taken here: an IRI, a literal or a parameter inside is a token like
        /// any other, serialized and checked as ADR-0052 requires. Whether the punctuation is well placed is for
        /// the store to say.
        /// </remarks>
        private IToken TryGetTripleTermPunctuation()
        {
            // After ^^ only a datatype can follow, and the base class says so. A character it handed back is not
            // in the reader anymore.
            if (LastTokenType == Token.HATHAT || HasBacktracked)
            {
                return null;
            }

            foreach (string punctuation in TripleTermPunctuation)
            {
                if (_input.StartsWith(punctuation))
                {
                    StartNewToken();

                    for (int i = 0; i < punctuation.Length; i++)
                    {
                        ConsumeCharacter();
                    }

                    LastTokenType = CustomToken.TRIPLETERM;
                    UsesTripleTerms = true;

                    return new TripleTermToken(punctuation, CurrentLine, StartPosition, EndPosition);
                }
            }

            return null;
        }

        private IToken TryGetQueryParameter()
        {
            // Get the next character.
            char next = Peek();

            while (Char.IsWhiteSpace(next))
            {
                this.DiscardWhiteSpace();

                next = Peek();
            }

            if(next == '@' && LastTokenType != Token.LITERAL && LastTokenType != Token.LONGLITERAL)
            {
                StartNewToken();

                while(next == '@' || Char.IsLetterOrDigit(next))
                {
                    ConsumeCharacter();

                    next = Peek();
                }

                // Add the parameter name to the list of parameters.
                Parameters.Add(Value);

                int parameterType = CustomToken.PARAMETER;

                switch (LastTokenType)
                {
                    case Token.FROM:
                    {
                        parameterType = CustomToken.GRAPHPARAMETER;
                        ParameterGraphClauses[Value] = DefaultGraphs;

                        break;
                    }
                    // NAMED as well as FROMNAMED: the tokeniser splits FROM NAMED into two tokens, so the
                    // one before the parameter is NAMED (see FollowsDatasetKeyword). Without this case a
                    // FROM NAMED parameter was bound as a plain value - a string as a literal, a blank
                    // node as a bare label - and its graph was recorded in no set.
                    case Token.FROMNAMED:
                    case Token.NAMED:
                    {
                        parameterType = CustomToken.GRAPHPARAMETER;
                        ParameterGraphClauses[Value] = NamedGraphs;

                        break;
                    }
                    case Token.OFFSET:
                    case Token.LIMIT:
                    {
                        parameterType = CustomToken.PLAINLITERALPARAMETER;

                        break;
                    }
                }

                // Remember the parameter type.
                ParameterTypes[Value] = parameterType;

                return new ParameterToken(parameterType, Value, CurrentLine, StartPosition, EndPosition);
            }

            return null;
        }

        private IToken ProcessQName(IToken token)
        {
            // We add the namespace prefix of the qualified name to the set of used prefixes.
            string prefix = token.Value.Split(':').FirstOrDefault();

            if (!string.IsNullOrEmpty(prefix) && !DeclaredPrefixes.Contains(prefix))
            {
                UsedPrefixes.Add(prefix);
            }

            if (FollowsDatasetKeyword)
            {
                // If the qualified name references a graph, record it under the clause it belongs to.
                DeclaredGraphsForCurrentClause.Add(token.Value);
            }

            return token;
        }

        private IToken ProcessUri(IToken token)
        {
            if (FollowsDatasetKeyword)
            {
                // If the URI references a graph, record it under the clause it belongs to.
                DeclaredGraphsForCurrentClause.Add(token.Value);
            }

            return token;
        }

        /// <summary>
        /// Indicates whether the token being processed is the graph operand of a dataset clause.
        /// </summary>
        /// <remarks>
        /// <c>Token.NAMED</c> has to be accepted, not just <c>Token.FROM</c> and
        /// <c>Token.FROMNAMED</c>: the tokeniser splits <c>FROM NAMED &lt;g&gt;</c> into three tokens
        /// (FROM, NAMED, URI), so the token preceding the URI of a <c>FROM NAMED</c> clause is NAMED
        /// and never FROMNAMED. Without this a <c>FROM NAMED</c> graph was recorded nowhere, and
        /// <see cref="AddGraph"/> - which skips a graph already recorded - would append a second,
        /// identical dataset clause. Only the layered read path emits <c>FROM NAMED</c>, which is why
        /// only it produced a duplicate. Virtuoso and GraphDB tolerate the repetition; Jena rejects it
        /// outright with "URI already in named graph set".
        /// <c>NAMED</c> appears nowhere else in the SPARQL grammar, so accepting it is unambiguous.
        /// </remarks>
        private bool FollowsDatasetKeyword =>
            PreviousTokenType == Token.FROM ||
            PreviousTokenType == Token.FROMNAMED ||
            PreviousTokenType == Token.NAMED;

        /// <summary>
        /// The set the graph operand currently being processed belongs to: <see cref="NamedGraphs"/>
        /// after a <c>NAMED</c> keyword, <see cref="DefaultGraphs"/> otherwise.
        /// </summary>
        private HashSet<string> DeclaredGraphsForCurrentClause =>
            PreviousTokenType == Token.NAMED || PreviousTokenType == Token.FROMNAMED
                ? NamedGraphs
                : DefaultGraphs;

        private void AddPrefix(string prefix, Uri uri)
        {
            // SerializeUri, not the raw Uri: interpolating one calls Uri.ToString(), which returns the
            // display form and unescapes percent-encoding. See SparqlSerializer.SerializeUri and ADR-0046.
            Tokens.Insert(0, new PrefixToken(string.Format("{0}: {1}", prefix, SparqlSerializer.SerializeIriRef(uri)), -1, -1, -1));
            Tokens.Insert(0, new PrefixDirectiveToken(-1, -1));
        }

        /// <summary>
        /// Add FROM definition to the query.
        /// </summary>
        /// <param name="uri">URI of the graph.</param>
        public void AddDefaultGraph(Uri uri)
        {
            AddGraph(uri, new FromKeywordToken(-1, -1));
        }

        /// <summary>
        /// Add a FROM NAMED definition to the query.
        /// </summary>
        /// <param name="uri">URI of the graph.</param>
        public void AddNamedGraph(Uri uri)
        {
            AddGraph(uri, new FromNamedKeywordToken(-1, -1));
        }

        private void AddGraph(Uri uri, IToken token)
        {
            string u = uri.OriginalString;

            // Dedupe within the clause being added, not across both: a graph already present as
            // FROM NAMED must not suppress a FROM for the same graph, or the default graph ends up
            // empty and the query silently returns nothing.
            var declared = token.TokenType == Token.FROMNAMED ? NamedGraphs : DefaultGraphs;

            if (declared.Contains(u))
            {
                return;
            }

            declared.Add(u);

            int i = GetDatasetClauseIndex();

            // SerializeIriRef rather than the raw OriginalString: a '>' in it ended the IRI and the rest
            // was read as part of the query (ADR-0052). Every model read passes through here.
            Tokens.Insert(i, new UriToken(SparqlSerializer.SerializeIriRef(uri), -1, -1, -1));
            Tokens.Insert(i, token);
        }

        /// <summary>
        /// The index of the token a dataset clause is inserted in front of.
        /// </summary>
        protected virtual int GetDatasetClauseIndex()
        {
            // The outermost WHERE. Outermost, not first: in ASK { { SELECT ... WHERE { ... } } } the first WHERE
            // is a sub-select's, where a dataset clause is illegal, and the outer form has none of its own.
            int i = OutermostIndex(Token.WHERE);

            if (i == -1)
            {
                // If there is none, the outermost left curly bracket.
                i = OutermostIndex(Token.LEFTCURLYBRACKET);

                if (i == -1)
                {
                    // If there is none, the end of the query.
                    i = Tokens.Count - 1;
                }
            }

            return i;
        }

        /// <summary>
        /// The index of the first token of the given type outside every brace, or -1.
        /// </summary>
        internal int OutermostIndex(int tokenType)
        {
            int depth = 0;

            for (int i = 0; i < Tokens.Count; i++)
            {
                if (Tokens[i].TokenType == tokenType && depth == 0)
                {
                    return i;
                }

                if (Tokens[i].TokenType == Token.LEFTCURLYBRACKET)
                {
                    depth++;
                }
                else if (Tokens[i].TokenType == Token.RIGHTCURLYBRACKET)
                {
                    depth--;
                }
            }

            return -1;
        }

        /// <summary>
        /// Set the value for a query parameter which is preceeded by '@'.
        /// </summary>
        /// <param name="parameter">The parameter name including the '@'.</param>
        /// <param name="value">The paramter value.</param>
        public void Bind(string parameter, object value)
        {
            if (string.IsNullOrEmpty(parameter))
            {
                throw new ArgumentException("Empty or null value for SPARQL query parameter.");
            }
            
            if (parameter[0] != '@')
            {
                throw new ArgumentException("SPARQL query parameters must start with '@'.");
            }
            
            if (value == null)
            {
                throw new ArgumentNullException("SPARQL query parameter values may not be null.");
            }
            
            if (ParameterTypes[parameter] == CustomToken.GRAPHPARAMETER)
            {
                // A graph after FROM or FROM NAMED is an IRIREF: written through SerializeIriRef, which
                // refuses a blank node label and an IRI it cannot write verbatim (ADR-0052). Anything that
                // is not a graph identifier is refused here rather than written as a literal the parser
                // then rejects.
                var graph = GraphIdentifier(parameter, value);
                var serialized = SparqlSerializer.SerializeIriRef(graph);
                var declared = ParameterGraphClauses[parameter];

                ParameterGraphs.TryGetValue(parameter, out var previous);

                // Checked before the previous graph is forgotten, so a refusal leaves every set as it was.
                // Removing first left the previous graph still bound and emitted but no longer recorded,
                // and a later AddGraph for it then wrote a second, identical dataset clause.
                if (graph.OriginalString != previous && declared.Contains(graph.OriginalString))
                {
                    throw new ArgumentException(
                        $"The graph {serialized} bound to {parameter} is already in the query's dataset. Has "
                        + "the query's Model property been set before?", nameof(value));
                }

                if (previous != null)
                {
                    declared.Remove(previous);
                }

                declared.Add(graph.OriginalString);

                ParameterGraphs[parameter] = graph.OriginalString;
                ParameterValues[parameter] = serialized;
            }
            else if (ParameterTypes[parameter] == CustomToken.PLAINLITERALPARAMETER)
            {
                ParameterValues[parameter] = SerializeSolutionModifier(parameter, value);
            }
            else
            {
                ParameterValues[parameter] = SparqlSerializer.SerializeValue(value);
            }
        }

        /// <summary>
        /// The graph a value bound after <c>FROM</c> or <c>FROM NAMED</c> identifies.
        /// </summary>
        private static Uri GraphIdentifier(string parameter, object value)
        {
            switch (value)
            {
                case Uri uri:
                    return uri;
                case IModel model:
                    return model.Uri;
                case IResource resource:
                    return resource.Uri;
                default:
                    throw new ArgumentException(
                        $"The parameter {parameter} follows FROM or FROM NAMED, which take a graph IRI, but was bound to the "
                        + $"{value.GetType().Name} '{value}'. Bind a Uri or a model.", nameof(value));
            }
        }

        /// <summary>
        /// Writes the value of a parameter bound after <c>LIMIT</c> or <c>OFFSET</c>.
        /// </summary>
        /// <remarks>
        /// The grammar takes a bare non-negative integer there, not a literal, so the value is written
        /// without quotes - which is why it is refused unless it is one. It used to be written with
        /// <c>ToString()</c>, whatever its type, so a string bound there was written into the query as
        /// text (ADR-0052). A numeric string is refused too: the caller says what it is binding, and a
        /// string is text.
        /// </remarks>
        private static string SerializeSolutionModifier(string parameter, object value)
        {
            if (!value.GetType().IsEnum)
            {
                switch (Type.GetTypeCode(value.GetType()))
                {
                    case TypeCode.Byte:
                    case TypeCode.SByte:
                    case TypeCode.Int16:
                    case TypeCode.UInt16:
                    case TypeCode.Int32:
                    case TypeCode.UInt32:
                    case TypeCode.Int64:
                    case TypeCode.UInt64:
                        decimal number = Convert.ToDecimal(value, CultureInfo.InvariantCulture);

                        if (number >= 0)
                        {
                            return number.ToString(CultureInfo.InvariantCulture);
                        }

                        break;
                }
            }

            throw new ArgumentException(
                $"The parameter {parameter} follows LIMIT or OFFSET, which take a non-negative integer, but "
                + $"was bound to the {value.GetType().Name} '{value}'.", nameof(value));
        }

        /// <summary>
        /// Return the query with all bound variables.
        /// </summary>
        /// <param name="outputLevel">Level of the sub graph to be returned (0 := entire query).</param>
        /// <param name="end">The index of the first token not to write; all tokens by default.</param>
        /// <returns></returns>
        protected string Serialize(int outputLevel = 0, int end = int.MaxValue)
        {
            var outputBuilder = new StringBuilder();

            // The current iteration depth.
            var level = 0;

            for (var i = 0; i < Tokens.Count && i < end; i++)
            {
                var token = Tokens[i];

                if (token.TokenType == Token.LEFTCURLYBRACKET)
                {
                    level += 1;

                    // Do not output the brackets at the output level.
                    if (level == outputLevel) continue;
                }
                else if (token.TokenType == Token.RIGHTCURLYBRACKET)
                {
                    level -= 1;
                }

                if (level < outputLevel)
                {
                    continue;
                }

                AppendToken(outputBuilder, i);
            }

            return outputBuilder.ToString().Trim();
        }

        /// <summary>
        /// Writes one token back as query text, followed by a space where the grammar allows one.
        /// </summary>
        /// <remarks>
        /// Literals and IRIs go through the serializer and are checked, because the tokenizer has decoded them
        /// (ADR-0052). Every part of a query that is written back goes through here.
        /// </remarks>
        /// <param name="outputBuilder">The text written so far.</param>
        /// <param name="i">The index of the token.</param>
        protected void AppendToken(StringBuilder outputBuilder, int i)
        {
            var token = Tokens[i];

            switch (token.TokenType)
            {
                default:
                    {
                        outputBuilder.Append(token.Value);
                        outputBuilder.Append(' ');

                        break;
                    }
                case Token.URI:
                    {
                        // The tokenizer has decoded the IRI's \u escapes, so <a\u003Eb> arrives as a
                        // raw '>' that would end it early: checked before it is written back (ADR-0052).
                        SparqlSerializer.RequireWritableIri(token.Value);

                        outputBuilder.AppendFormat("<{0}> ", token.Value);

                        break;
                    }
                case Token.DATATYPE:
                    {
                        // A datatype written as an IRIREF carries its brackets in the token value.
                        string value = token.Value;

                        if (value.Length >= 2 && value[0] == '<' && value[value.Length - 1] == '>')
                        {
                            SparqlSerializer.RequireWritableIri(value.Substring(1, value.Length - 2));
                        }
                        else
                        {
                            value = EscapeTilde(value);
                        }

                        outputBuilder.Append(value);
                        outputBuilder.Append(' ');

                        break;
                    }
                case Token.QNAME:
                    {
                        outputBuilder.Append(EscapeTilde(token.Value));
                        outputBuilder.Append(' ');

                        break;
                    }
                case Token.LITERAL:
                case Token.LONGLITERAL:
                    {
                        IToken next = i < Tokens.Count ? Tokens[i + 1] : null;

                        outputBuilder.Append(SparqlSerializer.SerializeString(token.Value));

                        if(next.TokenType != Token.LANGSPEC)
                        {
                            outputBuilder.Append(' ');
                        }

                        break;
                    }
                case Token.LANGSPEC:
                    {
                        outputBuilder.AppendFormat("@{0} ", token.Value);

                        break;
                    }
                case Token.HATHAT:
                    {
                        outputBuilder.Append(token.Value);

                        break;
                    }
                case CustomToken.PARAMETER:
                case CustomToken.GRAPHPARAMETER:
                case CustomToken.PLAINLITERALPARAMETER:
                {
                        var key = token.Value;

                        if (!ParameterValues.ContainsKey(key))
                        {
                            var msg = $"No value set for query parameter {key}.";

                            throw new KeyNotFoundException(msg);
                        }

                        outputBuilder.Append(ParameterValues[key]);
                        outputBuilder.Append(' ');

                        break;
                    }
            }
        }

        /// <summary>
        /// Puts back the backslash in front of a <c>~</c> in a prefixed name, which the base class has removed.
        /// </summary>
        /// <remarks>
        /// Without it, <c>ex:a\~</c> reached an RDF 1.2 store as <c>ex:a~</c>: the name <c>ex:a</c> followed by a
        /// reifier. Fuseki 6 and Oxigraph stored that, a different IRI and one triple too many, without an error.
        /// </remarks>
        private static string EscapeTilde(string prefixedName)
        {
            return prefixedName.Replace("~", "\\~");
        }

        /// <summary>
        /// Returns the entire query string.
        /// </summary>
        /// <returns></returns>
        public override string ToString()
        {
            return Serialize();
        }

        #endregion
    }

    internal class ParameterToken : BaseToken
    {
        #region Constructors

        public ParameterToken(IToken token)
            : base(CustomToken.PARAMETER, token.Value, token.StartLine, token.EndLine, token.StartPosition, token.EndPosition)
        {
        }

        public ParameterToken(int tokenType, string value, int startLine, int startPos, int endPos)
            : base(tokenType, value, startLine, startLine, startPos, endPos)
        {
        }

        #endregion
    }

    internal static class CustomToken
    {
        public const int PARAMETER = 1001;
        public const int GRAPHPARAMETER = 1002;
        public const int PLAINLITERALPARAMETER = 1003;
        public const int VERBATIM = 1004;
        public const int TRIPLETERM = 1005;
    }

    /// <summary>
    /// Query text Trinity wrote itself, through <see cref="SparqlSerializer"/>, and which is written back as it is.
    /// </summary>
    internal class VerbatimToken : BaseToken
    {
        public VerbatimToken(string text)
            : base(CustomToken.VERBATIM, text, -1, -1, -1, -1)
        {
        }
    }

    /// <summary>
    /// The punctuation of a triple term, a reified triple, a reifier or an annotation in RDF 1.2.
    /// </summary>
    internal class TripleTermToken : BaseToken
    {
        public TripleTermToken(string text, int line, int startPos, int endPos)
            : base(CustomToken.TRIPLETERM, text, line, line, startPos, endPos)
        {
        }
    }

    /// <summary>
    /// Graph pattern scope of variables defined in a SPARQL query.
    /// </summary>
    public enum SparqlQueryVariableScope
    {
        /// <summary>
        /// A variable accessible in all levels of the query.
        /// </summary>
        Global,
        /// <summary>
        /// A locally accessible variable.
        /// </summary>
        Default
    }
}
