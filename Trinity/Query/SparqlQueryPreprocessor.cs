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
using System.IO;
using System.Linq;
using System.Text;
using VDS.RDF.Parsing;
using VDS.RDF.Parsing.Tokens;

namespace Semiodesk.Trinity
{
    /// <summary>
    /// A preprocsesor for SPARQL queries.
    /// </summary>
    public class SparqlQueryPreprocessor : SparqlPreprocessor
    {
        #region Members

        /// <summary>
        /// The SPARQL query form, i.e. ASK, DESCRIBE, SELECT, CONSTRUCT.
        /// </summary>
        public SparqlQueryType QueryType { get; protected set; }

        private int _nestingLevel;

        // STATEMENT VARIABLES

        private bool _parseVariables;

        private SparqlQueryVariableScope _variableScope = SparqlQueryVariableScope.Default;

        // RDF 1.2 PUNCTUATION

        // Only the variables of the outer triple can make a query one of statements. The triple in <<( )>> or
        // << >> is named, not stated. What {| |} says has the reifier as its subject, and the reifier itself is the
        // term after ~.

        /// <summary>
        /// How many of <c>&lt;&lt;(</c>, <c>&lt;&lt;</c> and <c>{|</c> are open.
        /// </summary>
        private int _innerLevel;

        /// <summary>
        /// The last token was a <c>~</c>, so a variable now is the reifier.
        /// </summary>
        private bool _expectsReifier;

        /// <summary>
        /// A triple is named ahead of the pattern's first variable, so that variable is not the subject.
        /// </summary>
        private bool _patternStartsWithTriple;

        /// <summary>
        /// A variable that is not one of an outer triple occurs in the query.
        /// </summary>
        private bool _hasInnerVariables;

        /// <summary>
        /// Indicates if the query returns triples.
        /// </summary>
        public bool QueryProvidesStatements { get; protected set; }

        /// <summary>
        /// Variables visible in the query root scope.
        /// </summary>
        public readonly List<string> GlobalScopeVariables = new List<string>();

        /// <summary>
        /// Variables only visible in local scope.
        /// </summary>
        public readonly List<string> InScopeVariables = new List<string>();

        // SOLUTION MODIFIERS

        private IToken _offsetValueToken;

        private IToken _limitValueToken;

        /// <summary>
        /// Indicates if the query has an ORDER BY solution modifier.
        /// </summary>
        public bool IsOrdered { get; protected set; }

        #endregion

        #region Constructors

        /// <summary>
        /// Create a new instance of the <c>SparqlQueryPreprocessor</c> class.
        /// </summary>
        /// <param name="input">A text reader.</param>
        /// <param name="syntax">SPARQL syntax level.</param>
        public SparqlQueryPreprocessor(TextReader input, SparqlQuerySyntax syntax)
            : base(input, syntax)
        {
            QueryType = SparqlQueryType.Unknown;
        }

        #endregion

        #region Methods

        /// <summary>
        /// Gets the next token in the query and advance the reader position.
        /// </summary>
        /// <returns>A SPARQL token.</returns>
        public override IToken GetNextToken()
        {
            IToken token = base.GetNextToken();

            bool isReifier = _expectsReifier;

            _expectsReifier = false;

            switch (token.TokenType)
            {
                // The form is the outermost keyword's. A sub-select used to overwrite it, so an
                // ASK { { SELECT ... } } was taken for a SELECT and its answer could not be read.
                case Token.ASK:
                    {
                        if (_nestingLevel == 0)
                        {
                            QueryType = SparqlQueryType.Ask;
                            _parseVariables = false;
                            QueryProvidesStatements = false;
                        }

                        break;
                    }
                case Token.DESCRIBE:
                    {
                        if (_nestingLevel == 0)
                        {
                            QueryType = SparqlQueryType.Describe;
                            _parseVariables = false;
                            QueryProvidesStatements = true;
                        }

                        break;
                    }
                case Token.SELECT:
                    {
                        if (_nestingLevel == 0)
                        {
                            QueryType = SparqlQueryType.Select;
                            _parseVariables = true;
                            QueryProvidesStatements = false;
                        }

                        break;
                    }
                case Token.CONSTRUCT:
                    {
                        if (_nestingLevel == 0)
                        {
                            QueryType = SparqlQueryType.Construct;
                            _parseVariables = false;
                            QueryProvidesStatements = true;
                        }

                        break;
                    }
                case Token.EOF:
                    {
                        if (_variableScope == SparqlQueryVariableScope.Global && GlobalScopeVariables.Count == 3)
                        {
                            // NOTE: This does not yet take into account that all variables need to be in S|P|O positions,
                            // unless some are inside RDF 1.2 punctuation. The last pattern may still be unprocessed then.
                            QueryProvidesStatements |= !_hasInnerVariables || PatternProvidesStatements();
                        }

                        break;
                    }
                case Token.LEFTCURLYBRACKET:
                    {
                        _nestingLevel += 1;

                        if (_parseVariables)
                        {
                            ProcessInScopeVariables(token);
                        }

                        break;
                    }
                case Token.RIGHTCURLYBRACKET:
                    {
                        _nestingLevel -= 1;

                        // Do not parse variables which are being used in solution modifiers.
                        _parseVariables &= _nestingLevel > 0;

                        if (_parseVariables)
                        {
                            ProcessInScopeVariables(token);
                        }

                        break;
                    }
                case Token.DOT:
                    {
                        if (_parseVariables)
                        {
                            ProcessInScopeVariables(token);
                        }

                        break;
                    }
                case Token.ALL:
                    {
                        // The query has a wild-card selector. We collect all in-scope variables of
                        // the query to determine if it provides triples/statements.
                        _variableScope = SparqlQueryVariableScope.Global;

                        break;
                    }
                case Token.VARIABLE:
                    {
                        if(_parseVariables)
                        {
                            if (_nestingLevel == 0)
                            {
                                if (!GlobalScopeVariables.Contains(token.Value))
                                {
                                    // Do not add global scope variables twice.
                                    GlobalScopeVariables.Add(token.Value);
                                }
                            }
                            else
                            {
                                if (_innerLevel == 0 && !isReifier)
                                {
                                    InScopeVariables.Add(token.Value);
                                }
                                else
                                {
                                    _hasInnerVariables = true;
                                }

                                if (_variableScope == SparqlQueryVariableScope.Global)
                                {
                                    // If we have a wildcard selector '*', we accumulate all variables of 
                                    // the query as global variables. After parsing, there must only be 
                                    // three for providing triples.
                                    if (!GlobalScopeVariables.Contains(token.Value))
                                    {
                                        // Do not add global scope variables twice.
                                        GlobalScopeVariables.Add(token.Value);
                                    }
                                }
                            }
                        }

                        break;
                    }
                case Token.ORDERBY:
                    {
                        IsOrdered = true;

                        break;
                    }
                case CustomToken.TRIPLETERM:
                    {
                        switch (token.Value)
                        {
                            case "~":
                                _expectsReifier = true;
                                break;

                            case "<<(":
                            case "<<":
                                _patternStartsWithTriple |= _innerLevel == 0 && InScopeVariables.Count == 0;
                                _innerLevel += 1;
                                break;

                            case "{|":
                                _innerLevel += 1;
                                break;

                            default:
                                _innerLevel -= 1;
                                break;
                        }

                        break;
                    }
                case Token.LITERAL:
                    {
                        if (_nestingLevel == 0)
                        {
                            switch (PreviousTokenType)
                            {
                                case Token.OFFSET:
                                    {
                                        _offsetValueToken = token;
                                        break;
                                    }
                                case Token.LIMIT:
                                    {
                                        _limitValueToken = token;
                                        break;
                                    }
                            }
                        }

                        break;
                    }
            }

            return token;
        }

        private void ProcessInScopeVariables(IToken token)
        {
            if(GlobalScopeVariables.Count == 3)
            {
                if (!QueryProvidesStatements)
                {
                    QueryProvidesStatements = PatternProvidesStatements();
                }
            }
            else
            {
                QueryProvidesStatements = false;
            }

            // After parsing a triple pattern, clear the in-scope variable cache.
            InScopeVariables.Clear();
            _patternStartsWithTriple = false;
        }

        /// <summary>
        /// Indicates if the triple pattern read last contains the global variables.
        /// </summary>
        private bool PatternProvidesStatements()
        {
            // We compare the in-scope variables with the global variables. The query only
            // provides statements if there is one triple pattern that contains the global
            // variables in exactly the same order.
            return !_patternStartsWithTriple && Enumerable.SequenceEqual(GlobalScopeVariables, InScopeVariables);
        }

        /// <summary>
        /// Adds a LIMIT clause to the query in order to restrict it to put an upper bound on the number of solutions returned. 
        /// </summary>
        /// <param name="limit">The number of return values.</param>
        public void SetLimit(int limit)
        {
            string value = limit.ToString();

            if (_limitValueToken == null)
            {
                Tokens.Insert(Tokens.Count - 1, new LimitKeywordToken(-1, -1));
                Tokens.Insert(Tokens.Count - 1, new PlainLiteralToken(value, -1, -1, -1));
            }
            else
            {
                int i = Tokens.IndexOf(_limitValueToken);

                _limitValueToken = new PlainLiteralToken(value, -1, -1, -1);

                Tokens[i] = _limitValueToken;
            }
        }

        /// <summary>
        /// Adds an OFFSET clause to the query which causes the solutions generated to start after the specified number of solutions. 
        /// </summary>
        /// <param name="offset">The number of return values.</param>
        public void SetOffset(int offset)
        {
            string value = offset.ToString();

            if (_offsetValueToken == null)
            {
                Tokens.Insert(Tokens.Count - 1, new OffsetKeywordToken(-1, -1));
                Tokens.Insert(Tokens.Count - 1, new PlainLiteralToken(value, -1, -1, -1));
            }
            else
            {
                int i = Tokens.IndexOf(_offsetValueToken);

                _offsetValueToken = new PlainLiteralToken(value, -1, -1, -1);

                Tokens[i] = _offsetValueToken;
            }
        }

        /// <summary>
        /// Get the entire SPARQL query string.
        /// </summary>
        /// <returns>A SPARQL query string.</returns>
        public string GetRootGraphPattern()
        {
            return Serialize(1);
        }

        /// <summary>
        /// Get the ORDER BY clause.
        /// </summary>
        /// <returns>A string.</returns>
        public string GetOrderByClause()
        {
            // We want the next token after the last closing curly bracket.
            int i = Tokens.FindLastIndex(t => t.TokenType == Token.RIGHTCURLYBRACKET) + 1;

            // If i == 0, then FindLastIndex returned -1;
            if (i == 0)
            {
                return "";
            }

            int start = Tokens.FindIndex(i, t => t.TokenType == Token.ORDERBY);

            if (start < 0)
            {
                return "";
            }

            // Every condition up to the next solution modifier, written back as the rest of the query is. Only
            // ORDER BY and bare variables were kept, so ORDER BY DESC(?s) became a bare ORDER BY (#73).
            StringBuilder resultBuilder = new StringBuilder();

            for (int j = start; j < Tokens.Count; j++)
            {
                int type = Tokens[j].TokenType;

                if (type == Token.LIMIT || type == Token.OFFSET || type == Token.VALUES || type == Token.EOF)
                {
                    break;
                }

                AppendToken(resultBuilder, j);
            }

            return resultBuilder.ToString();
        }

        /// <summary>
        /// The <c>PREFIX</c> and <c>BASE</c> declarations before the query form, including the prefixes declared
        /// for registered vocabularies.
        /// </summary>
        /// <remarks>
        /// A query rebuilt from this one, such as its count, a page of it or a keyset page, must start with these.
        /// Parsing the rebuilt text declares only registered prefixes, so a prefix the caller declared with another
        /// namespace was read in the registered one, and any other declaration was lost. The IRIs are written
        /// through <see cref="SparqlPreprocessor.AppendToken"/>, and so checked like the rest of the query
        /// (ADR-0052).
        /// </remarks>
        /// <returns>The declarations as query text, or an empty string.</returns>
        internal string GetPrologue()
        {
            int form = GetQueryFormIndex();

            return form < 0 ? "" : Serialize(0, form);
        }

        /// <summary>
        /// The names of all variables in the query, at any depth, without their <c>?</c> or <c>$</c>.
        /// </summary>
        internal ISet<string> GetVariableNames()
        {
            return new HashSet<string>(
                Tokens.Where(t => t.TokenType == Token.VARIABLE).Select(t => t.Value.Substring(1)),
                StringComparer.Ordinal);
        }

        /// <summary>
        /// The index of the <c>{</c> that opens the query's <c>WHERE</c> clause.
        /// </summary>
        /// <remarks>
        /// The <c>WHERE</c> keyword is optional, so the clause is found by position: the first group at the outer
        /// level, or for a <c>CONSTRUCT</c> the one after its template. The short form <c>CONSTRUCT WHERE { … }</c>
        /// has no separate template, so its clause is the template too, and -1 is returned for it.
        /// </remarks>
        /// <returns>An index into the tokens, or -1.</returns>
        internal int GetWhereClauseIndex()
        {
            int form = GetQueryFormIndex();

            if (form < 0 || form + 1 >= Tokens.Count)
            {
                return -1;
            }

            bool template = QueryType == SparqlQueryType.Construct;

            if (template && Tokens[form + 1].TokenType != Token.LEFTCURLYBRACKET)
            {
                return -1;
            }

            int level = 0;

            for (int i = form + 1; i < Tokens.Count; i++)
            {
                switch (Tokens[i].TokenType)
                {
                    case Token.LEFTCURLYBRACKET:
                        if (level == 0)
                        {
                            if (!template)
                            {
                                return i;
                            }

                            template = false;
                        }

                        level++;
                        break;

                    case Token.RIGHTCURLYBRACKET:
                        level--;
                        break;
                }
            }

            return -1;
        }

        /// <summary>
        /// The index of the token a dataset clause is inserted in front of: the <c>WHERE</c> clause.
        /// </summary>
        /// <remarks>
        /// In a <c>CONSTRUCT</c> written without the optional <c>WHERE</c> keyword, the first outer group is the
        /// template, and a dataset clause in front of it is a syntax error.
        /// </remarks>
        protected override int GetDatasetClauseIndex()
        {
            if (QueryType == SparqlQueryType.Construct && OutermostIndex(Token.WHERE) == -1)
            {
                int where = GetWhereClauseIndex();

                if (where >= 0)
                {
                    return where;
                }
            }

            return base.GetDatasetClauseIndex();
        }

        /// <summary>
        /// Indicates if a variable appears in the query's <c>WHERE</c> clause.
        /// </summary>
        /// <param name="name">The variable's name, without <c>?</c> or <c>$</c>.</param>
        internal bool IsUsedInWhereClause(string name)
        {
            int start = GetWhereClauseIndex();

            if (start < 0)
            {
                return false;
            }

            int level = 0;

            for (int i = start; i < Tokens.Count; i++)
            {
                IToken token = Tokens[i];

                if (token.TokenType == Token.LEFTCURLYBRACKET)
                {
                    level++;
                }
                else if (token.TokenType == Token.RIGHTCURLYBRACKET && --level == 0)
                {
                    break;
                }
                else if (token.TokenType == Token.VARIABLE && token.Value.Substring(1) == name)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Inserts query text at the start of the <c>WHERE</c> clause.
        /// </summary>
        /// <param name="text">Query text written by <see cref="SparqlSerializer"/>, which is not checked again
        /// here.</param>
        /// <exception cref="InvalidOperationException">The query has no separate <c>WHERE</c> clause.</exception>
        internal void InsertIntoWhereClause(string text)
        {
            int start = GetWhereClauseIndex();

            if (start < 0)
            {
                throw new InvalidOperationException("The query has no WHERE clause apart from its template.");
            }

            Tokens.Insert(start + 1, new VerbatimToken(text));
        }

        /// <summary>
        /// The index of the outermost query form keyword: <c>SELECT</c>, <c>CONSTRUCT</c>, <c>ASK</c> or
        /// <c>DESCRIBE</c>. Only the prologue comes before it, so the first is the outermost.
        /// </summary>
        private int GetQueryFormIndex()
        {
            return Tokens.FindIndex(t =>
                t.TokenType == Token.SELECT ||
                t.TokenType == Token.CONSTRUCT ||
                t.TokenType == Token.ASK ||
                t.TokenType == Token.DESCRIBE);
        }

        #endregion
    }
}
