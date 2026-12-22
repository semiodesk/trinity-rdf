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
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using VDS.RDF;
using VDS.RDF.Parsing;
using VDS.RDF.Parsing.Handlers;
using VDS.RDF.Query;
using VDS.RDF.Storage;
using VDS.RDF.Writing;

namespace Semiodesk.Trinity.Store.Oxigraph
{
    /// <summary>
    /// Connects to an Oxigraph server.
    /// </summary>
    /// <remarks>
    /// Oxigraph serves the SPARQL 1.1 Graph Store HTTP Protocol at <c>/store</c>, SPARQL Query at
    /// <c>/query</c> and SPARQL Update at <c>/update</c>. <see cref="SparqlHttpProtocolConnector"/>
    /// already speaks the Graph Store Protocol, which is what the store layer leans on — of the
    /// connector calls a Trinity store makes, the large majority are <c>HasGraph</c>,
    /// <c>SaveGraph</c>, <c>LoadGraph</c> and <c>DeleteGraph</c>. So this type is the same shape as
    /// dotNetRDF's own <c>FusekiConnector</c>: that base, plus query, update and graph listing.
    ///
    /// It exists rather than reusing <c>FusekiConnector</c> because that connector derives all three
    /// endpoints from one URI and <b>requires it to end in <c>/data</c></b>. Pointed at an Oxigraph
    /// server it would resolve <c>/query</c> and <c>/update</c> correctly by coincidence of layout,
    /// and resolve the Graph Store endpoint to <c>/data</c>, where Oxigraph serves nothing — so the
    /// majority of operations would 404. The endpoints are taken separately here for that reason.
    /// </remarks>
    public class OxigraphConnector : SparqlHttpProtocolConnector, IUpdateableStorage
    {
        #region Members

        /// <summary>
        /// The Accept header for a <c>SELECT</c> or <c>ASK</c>: SPARQL JSON results first.
        /// </summary>
        /// <remarks>
        /// Not dotNetRDF's <c>HttpSparqlAcceptHeader</c>, which lists XML first. Oxigraph writes a carriage
        /// return raw into an XML result document, and an XML parser must normalize it to a line feed
        /// (XML 1.0 §2.11), so a stored CR came back from every <c>SELECT</c> as LF - and with it from
        /// every read built on bindings, LINQ materialization and layered views among them. The stored
        /// value was exact: a server-side comparison matched and a graph read returned it. JSON escapes
        /// the CR. XML stays acceptable, ranked lower, for a server that only offers it.
        /// </remarks>
        private const string ResultSetAcceptHeader =
            "application/sparql-results+json, application/sparql-results+xml;q=0.9";

        /// <summary>
        /// The Accept header for a query whose form is not known: the result set formats in
        /// <see cref="ResultSetAcceptHeader"/>'s order, then the RDF formats.
        /// </summary>
        /// <remarks>
        /// Not dotNetRDF's <c>HttpRdfOrSparqlAcceptHeader</c>. Offered that, Oxigraph answered a
        /// <c>SELECT</c> and an <c>ASK</c> in <c>text/csv</c>, although the header ranks it at q=0.1
        /// (measured): an <c>ASK</c> came back as the bare word <c>true</c>, which no dotNetRDF parser
        /// reads, and CSV rows carry no term types. Offered this, it answers with JSON results, as for a
        /// known form, and a <c>CONSTRUCT</c> in N-Triples.
        /// </remarks>
        private static readonly string UnknownFormAcceptHeader =
            ResultSetAcceptHeader + ", " + MimeTypesHelper.HttpAcceptHeader;

        private readonly Uri _queryUri;

        private readonly Uri _updateUri;

        /// <summary>
        /// Oxigraph has no list-graphs operation of its own, but it answers the SPARQL query used
        /// below, so listing is supported here even though the Graph Store Protocol has no such verb.
        /// </summary>
        public override bool ListGraphsSupported => true;

        /// <summary>
        /// Gets that triple level updates are supported.
        /// </summary>
        public override bool UpdateSupported => true;

        #endregion

        #region Constructors

        /// <summary>
        /// Creates a new connection to an Oxigraph server.
        /// </summary>
        /// <param name="serverUri">Base URI of the server, e.g. <c>http://localhost:7878/</c>.</param>
        public OxigraphConnector(Uri serverUri)
            : base(GetEndpoint(serverUri, "store"))
        {
            _queryUri = GetEndpoint(serverUri, "query");
            _updateUri = GetEndpoint(serverUri, "update");
        }

        /// <summary>
        /// Creates a new connection to an Oxigraph server.
        /// </summary>
        /// <param name="serverUri">Base URI of the server, e.g. <c>http://localhost:7878/</c>.</param>
        public OxigraphConnector(string serverUri)
            : this(ToUri(serverUri))
        {
        }

        #endregion

        #region Methods

        private static Uri ToUri(string serverUri)
        {
            if (string.IsNullOrWhiteSpace(serverUri))
            {
                throw new ArgumentException("An Oxigraph server URI is required.", nameof(serverUri));
            }

            return new Uri(serverUri);
        }

        /// <summary>
        /// Appends a path segment to the server URI.
        /// </summary>
        /// <remarks>
        /// The trailing slash is forced because <see cref="Uri"/> resolution drops the last segment
        /// without it, so <c>http://host/oxigraph</c> + <c>query</c> would give
        /// <c>http://host/query</c> rather than <c>http://host/oxigraph/query</c> — silently talking
        /// to the wrong path when the server is behind a prefix.
        /// </remarks>
        private static Uri GetEndpoint(Uri serverUri, string path)
        {
            if (serverUri == null)
            {
                throw new ArgumentNullException(nameof(serverUri));
            }

            var baseUri = serverUri.AbsoluteUri.EndsWith("/")
                ? serverUri
                : new Uri(serverUri.AbsoluteUri + "/");

            return new Uri(baseUri, path);
        }

        /// <summary>
        /// Executes a SPARQL query against the Oxigraph server.
        /// </summary>
        /// <remarks>
        /// Parses the query to learn its form. Callers that already know it should use
        /// <see cref="Query(string, bool?)"/>, which does not parse.
        /// </remarks>
        /// <param name="sparqlQuery">SPARQL query.</param>
        /// <returns>A <see cref="SparqlResultSet"/> or an <see cref="IGraph"/>, by query form.</returns>
        public object Query(string sparqlQuery)
        {
            return Query(sparqlQuery, ExpectsResultSet(sparqlQuery));
        }

        /// <summary>
        /// Executes a SPARQL query whose form the caller already knows.
        /// </summary>
        /// <param name="sparqlQuery">SPARQL query.</param>
        /// <param name="expectsResultSet"><c>true</c> for SELECT and ASK, <c>false</c> for CONSTRUCT and
        /// DESCRIBE, <c>null</c> if unknown.</param>
        /// <returns>A <see cref="SparqlResultSet"/> or an <see cref="IGraph"/>, by query form.</returns>
        public object Query(string sparqlQuery, bool? expectsResultSet)
        {
            var graph = new Graph();
            var results = new SparqlResultSet();

            Query(new GraphHandler(graph), new ResultSetHandler(results), sparqlQuery, expectsResultSet);

            return results.ResultsType != SparqlResultsType.Unknown ? (object)results : graph;
        }

        /// <summary>
        /// Executes a SPARQL query, processing the results with the given handlers.
        /// </summary>
        /// <param name="rdfHandler">Handler for a graph result.</param>
        /// <param name="resultsHandler">Handler for a result set.</param>
        /// <param name="sparqlQuery">SPARQL query.</param>
        public virtual void Query(IRdfHandler rdfHandler, ISparqlResultsHandler resultsHandler, string sparqlQuery)
        {
            Query(rdfHandler, resultsHandler, sparqlQuery, ExpectsResultSet(sparqlQuery));
        }

        /// <summary>
        /// Executes a SPARQL query whose form the caller already knows, processing the results with
        /// the given handlers.
        /// </summary>
        /// <remarks>
        /// The form picks both the Accept header and the parser. Neither can be left to the response
        /// content type:
        /// <list type="bullet">
        /// <item>A catch-all Accept header includes the plain-text result formats, and Oxigraph will
        /// negotiate to them: an ASK then comes back as the five bytes <c>false</c>, which is neither a
        /// SPARQL result document nor RDF. GraphDB's connector carries the same caveat.</item>
        /// <item>dotNetRDF maps <c>application/rdf+xml</c> and <c>application/xml</c> to its SPARQL
        /// results parser, so a CONSTRUCT answered in RDF/XML would be handed to the wrong one.</item>
        /// </list>
        /// Only when the form is unknown — a raw query string the strict parser rejects — does the
        /// content type decide.
        /// </remarks>
        /// <param name="rdfHandler">Handler for a graph result.</param>
        /// <param name="resultsHandler">Handler for a result set.</param>
        /// <param name="sparqlQuery">SPARQL query.</param>
        /// <param name="expectsResultSet"><c>true</c> for SELECT and ASK, <c>false</c> for CONSTRUCT and
        /// DESCRIBE, <c>null</c> if unknown.</param>
        public virtual void Query(IRdfHandler rdfHandler, ISparqlResultsHandler resultsHandler, string sparqlQuery, bool? expectsResultSet)
        {
            try
            {
                // POST with application/sparql-query rather than a GET with the query in the URL:
                // there is no length ceiling to fall off, and the generated queries are routinely
                // long enough to matter.
                var request = new HttpRequestMessage(HttpMethod.Post, _queryUri)
                {
                    Content = new StringContent(sparqlQuery, Encoding.UTF8, MimeTypesHelper.SparqlQuery)
                };

                request.Headers.Add("Accept", expectsResultSet == true
                    ? ResultSetAcceptHeader
                    : expectsResultSet == false
                        ? MimeTypesHelper.HttpAcceptHeader
                        : UnknownFormAcceptHeader);

                using (var response = HttpClient.SendAsync(request).GetAwaiter().GetResult())
                {
                    if (!response.IsSuccessStatusCode)
                    {
                        throw StorageHelper.HandleHttpQueryError(response);
                    }

                    var contentType = response.Content.Headers.ContentType?.MediaType;

                    using (var stream = response.Content.ReadAsStreamAsync().GetAwaiter().GetResult())
                    using (var reader = new StreamReader(stream))
                    {
                        if (expectsResultSet == true)
                        {
                            MimeTypesHelper.GetSparqlParser(contentType).Load(resultsHandler, reader);
                        }
                        else if (expectsResultSet == false)
                        {
                            MimeTypesHelper.GetParser(contentType).Load(rdfHandler, reader);
                        }
                        else
                        {
                            LoadByContentType(rdfHandler, resultsHandler, reader, contentType);
                        }
                    }
                }
            }
            catch (RdfException)
            {
                // Includes the RdfQueryException a rejected query produces, which is not a storage
                // exception and must not be re-wrapped as one.
                throw;
            }
            catch (Exception ex)
            {
                throw StorageHelper.HandleError(ex, "querying");
            }
        }

        private static void LoadByContentType(IRdfHandler rdfHandler, ISparqlResultsHandler resultsHandler, TextReader reader, string contentType)
        {
            try
            {
                MimeTypesHelper.GetSparqlParser(contentType).Load(resultsHandler, reader);

                return;
            }
            catch (RdfParserSelectionException)
            {
                // Not a results format, so it is RDF.
            }

            MimeTypesHelper.GetParser(contentType).Load(rdfHandler, reader);
        }

        /// <summary>
        /// Whether a query answers with a result set, by parsing it.
        /// </summary>
        /// <returns><c>true</c> for SELECT and ASK, <c>false</c> for CONSTRUCT and DESCRIBE, <c>null</c>
        /// for a query the strict parser rejects — the server, not this guess, should refuse it.</returns>
        private static bool? ExpectsResultSet(string sparqlQuery)
        {
            try
            {
                var type = new SparqlQueryParser().ParseFromString(sparqlQuery).QueryType;

                return SparqlSpecsHelper.IsSelectQuery(type) || type == VDS.RDF.Query.SparqlQueryType.Ask;
            }
            catch (RdfParseException)
            {
                return null;
            }
        }

        /// <summary>
        /// Executes a SPARQL update against the Oxigraph server.
        /// </summary>
        /// <param name="sparqlUpdate">SPARQL update.</param>
        public void Update(string sparqlUpdate)
        {
            try
            {
                var request = new HttpRequestMessage(HttpMethod.Post, _updateUri)
                {
                    Content = new StringContent(sparqlUpdate, Encoding.UTF8, MimeTypesHelper.SparqlUpdate)
                };

                using (var response = HttpClient.SendAsync(request).GetAwaiter().GetResult())
                {
                    if (!response.IsSuccessStatusCode)
                    {
                        throw StorageHelper.HandleHttpError(response, "updating");
                    }
                }
            }
            catch (RdfStorageException)
            {
                throw;
            }
            catch (Exception ex)
            {
                throw StorageHelper.HandleError(ex, "updating");
            }
        }

        /// <summary>
        /// Writes a graph to the server, replacing whatever it held under that name.
        /// </summary>
        /// <remarks>
        /// Overridden because the inherited implementation sends RDF/XML encoded as UTF-8 with a
        /// byte order mark, and Oxigraph rejects both. Neither is an Oxigraph quirk: in both cases
        /// what dotNetRDF emits is at fault, and the other backends accepting it is why that has
        /// gone unnoticed.
        ///
        /// <list type="bullet">
        /// <item>dotNetRDF's RDF/XML writer emits a DTD whose entity values are unquoted --
        /// <c>&lt;!ENTITY ns0 http://example.org/&gt;</c> -- which is not well-formed XML. Oxigraph
        /// answers HTTP 400 "&lt;!ENTITY values should be enclosed in double quotes".</item>
        /// <item>A byte order mark is not valid at the head of a Turtle document. Oxigraph reports
        /// it as "not a valid subject or graph name" at line 1, column 1.</item>
        /// </list>
        ///
        /// Writing Turtle from an explicit BOM-less encoder settles both. Setting the encoding on a
        /// <see cref="MimeTypeDefinition"/> does not: the inherited SaveGraph never consults it.
        /// </remarks>
        /// <param name="g">The graph to write. Its name selects the target graph; an unnamed graph
        /// goes to the default graph.</param>
        public override void SaveGraph(IGraph g)
        {
            Send(HttpMethod.Put, g, "saving a Graph to");
        }

        /// <summary>
        /// Adds a graph's triples to what the server holds under that name.
        /// </summary>
        /// <remarks>
        /// <see cref="SaveGraph"/> is an HTTP <c>PUT</c>, which the Graph Store Protocol defines as a
        /// replace; adding is a <c>POST</c>. A store that meant to add but called <c>SaveGraph</c>
        /// lost everything the graph already held.
        /// </remarks>
        /// <param name="g">The triples to add. Its name selects the target graph.</param>
        public void AppendGraph(IGraph g)
        {
            Send(HttpMethod.Post, g, "adding to a Graph in");
        }

        /// <summary>
        /// The writer for a graph on its way to the server, with two of dotNetRDF's defaults turned off.
        /// </summary>
        /// <remarks>
        /// "High speed mode", which it picks for a graph of about one triple per subject, writes an emoji as the
        /// escapes of its two UTF-16 halves, and Oxigraph refuses the document with HTTP 400. The compression
        /// level above <c>Medium</c> abbreviates lists, and the search for them overflows the stack or never
        /// ends when a list continues into itself (ADR-0057).
        /// </remarks>
        private static CompressingTurtleWriter CreateWriter()
        {
            return new CompressingTurtleWriter(WriterCompressionLevel.Medium) { HighSpeedModePermitted = false };
        }

        private void Send(HttpMethod method, IGraph g, string action)
        {
            if (g == null)
            {
                throw new ArgumentNullException(nameof(g));
            }

            try
            {
                string body;

                using (var writer = new System.IO.StringWriter())
                {
                    CreateWriter().Save(g, writer);

                    body = writer.ToString();
                }

                var request = new HttpRequestMessage(method, GraphEndpoint(g.Name))
                {
                    // UTF8Encoding(false) rather than Encoding.UTF8: the latter prefixes a BOM.
                    Content = new StringContent(body, new UTF8Encoding(false), MimeTypesHelper.Turtle[0])
                };

                using (var response = HttpClient.SendAsync(request).GetAwaiter().GetResult())
                {
                    if (!response.IsSuccessStatusCode)
                    {
                        throw StorageHelper.HandleHttpError(response, action);
                    }
                }
            }
            catch (RdfStorageException)
            {
                throw;
            }
            catch (Exception ex)
            {
                throw StorageHelper.HandleError(ex, action);
            }
        }

        /// <summary>
        /// The Graph Store Protocol URL addressing a particular graph, or the default graph.
        /// </summary>
        /// <param name="name">Name of the graph, or <c>null</c> for the default graph.</param>
        private Uri GraphEndpoint(IRefNode name)
        {
            // The base's _serviceUri: the Graph Store endpoint this connector was constructed with,
            // held once there rather than copied here. It is a string, not a Uri.
            var store = _serviceUri;

            // OriginalString, never AbsoluteUri: the latter lower-cases the host and re-escapes the
            // path, so it names a different graph than the SPARQL path, which uses OriginalString.
            return name is IUriNode uri
                ? new Uri($"{store}?graph={Uri.EscapeDataString(uri.Uri.OriginalString)}")
                : new Uri($"{store}?default");
        }

        /// <summary>
        /// Lists the names of the graphs held by the server.
        /// </summary>
        /// <remarks>
        /// Overridden because the base throws: the Graph Store HTTP Protocol has no list operation,
        /// so <see cref="SparqlHttpProtocolConnector"/> declares listing unsupported. Oxigraph does
        /// answer the equivalent SPARQL query, which is how the other HTTP backends list graphs too.
        /// </remarks>
        public override IEnumerable<string> ListGraphNames()
        {
            try
            {
                // STR(?g) alongside ?g: dotNetRDF's result parsers normalize an IRI as they read it
                // (the host comes back lower-cased), so the node no longer holds the name the graph was
                // written under. A string literal is left alone. STR of a blank node is an error, so
                // ?name is simply unbound for a blank-node-named graph.
                //
                // Not the simpler GRAPH ?g { ?s ?p ?o }: Oxigraph answers that by reading every quad of
                // every named graph. GRAPH ?g { } reads its list of named graphs instead. That list keeps
                // a graph that CREATE GRAPH made, or that DELETE or CLEAR GRAPH emptied, so the FILTER is
                // what keeps empty graphs out of the result.
                const string query = "SELECT ?g (STR(?g) AS ?name) WHERE { GRAPH ?g { } FILTER EXISTS { GRAPH ?g { ?s ?p ?o } } }";

                if (!(Query(query, true) is SparqlResultSet results))
                {
                    throw new RdfStorageException(
                        "Tried to list the graphs of an Oxigraph server but did not get a SPARQL result set back.");
                }

                var names = new List<string>();

                foreach (var result in results)
                {
                    if (!result.HasValue("g"))
                    {
                        continue;
                    }

                    switch (result["g"])
                    {
                        case IUriNode _ when result.HasValue("name") && result["name"] is ILiteralNode name:
                            names.Add(name.Value);
                            break;

                        case IBlankNode blank:
                            names.Add(blank.InternalID);
                            break;
                    }
                }

                return names;
            }
            catch (RdfStorageException)
            {
                throw;
            }
            catch (Exception ex)
            {
                throw StorageHelper.HandleError(ex, "listing graphs from");
            }
        }

        /// <summary>
        /// Gets a string which gives details of the connection.
        /// </summary>
        public override string ToString()
        {
            return $"[Oxigraph] {_queryUri.AbsoluteUri}";
        }

        #endregion
    }
}
