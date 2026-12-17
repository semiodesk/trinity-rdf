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
// Copyright (c) Semiodesk GmbH 2018

using OpenLink.Data.Virtuoso;
using Semiodesk.Trinity.Extensions;
using System.Collections.Generic;
using System.ComponentModel;
using System.Data;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System;
using VDS.RDF.Parsing;
using VDS.RDF;

namespace Semiodesk.Trinity.Store.Virtuoso
{
    /// <summary>
    /// This class is the implementation of the IStorage inteface for the Virtuoso Database.
    /// It provides the backend specific implementation of the storage management functions.
    /// </summary>
    internal class VirtuosoStore : StoreBase
    {
        #region Members

        /// <summary>
        ///  Handle to the Virtuoso connection.
        /// </summary>
        protected VirtuosoConnection Connection;

        /// <summary>
        /// The host of the storage service.
        /// </summary>
        public string Hostname { get; protected set; }

        /// <summary>
        /// The service port on the storage service host.
        /// </summary>
        public string Port { get; protected set; }

        /// <summary>
        /// The username used for establishing the connection.
        /// </summary>
        private string Username { get; set; }

        /// <summary>
        /// The password used for establishing the connection.
        /// </summary>
        private string Password { get; set; }

        /// <summary>
        /// 
        /// </summary>
        public override bool IsReady
        {
            get
            {
                return Connection.State == ConnectionState.Open;
            }
        }

        private string _defaultInferenceRule = "urn:semiodesk/ruleset";

        private bool _isDisposed = false;

        /// <summary>
        /// This property is being used to identify newly created resources 
        /// that have a blank node instead of a URI.
        /// </summary>
        /// <remarks>
        /// Virtuoso has no support for SPARQL BNODE().
        /// </remarks>
        private readonly Property _idProperty = new Property(new UriRef("http://trinity-rdf.net/id", UriKind.RelativeOrAbsolute));

        #endregion

        #region Constructors

        /// <summary>
        /// Creates a new connection to the Virtuoso storage. 
        /// </summary>
        /// <param name="hostname">The host of the storage service.</param>
        /// <param name="port">The service port on the storage service host.</param>
        /// <param name="username">Username used to connect to storage.</param>
        /// <param name="password">Password needed to connect to storage.</param>
        /// <param name="defaultInferenceRule"></param>
        public VirtuosoStore(string hostname, int port, string username, string password, string defaultInferenceRule) : this(hostname, port, username, password)
        {
            _defaultInferenceRule = defaultInferenceRule;
        }

        /// <summary>
        /// Creates a new connection to the Virtuoso storage. 
        /// </summary>
        /// <param name="hostname">The host of the storage service.</param>
        /// <param name="port">The service port on the storage service host.</param>
        /// <param name="username">Username used to connect to storage.</param>
        /// <param name="password">Password needed to connect to storage.</param>
        public VirtuosoStore(string hostname, int port, string username, string password)
        {
            Hostname = hostname;
            Port = port.ToString();
            Username = username;
            Password = password;

            Connection = new VirtuosoConnection();
            Connection.ConnectionString = CreateConnectionString();

            Connection.Open();
        }

        /// <summary>
        /// Alternative constructor to create a Virtuoso storage connection.
        /// It automatically connectso to the local virtuoso store with the default port.
        /// </summary>
        /// <param name="username">Username used to connect to storage.</param>
        /// <param name="password">Password needed to connect to storage.</param>
        public VirtuosoStore(string username, string password)
            : this("localhost", 1111, username, password) { }

        #endregion

        #region Methods

        private string CreateConnectionString()
        {
            return "Server=" + Hostname + ":" + Port + ";uid=" + Username + ";pwd=" + Password + ";Charset=utf-8;CONNECTIONLIFETIME=30";
        }

        [Obsolete("It is not necessary to create models explicitly. Use GetModel() instead, if the model does not exist, it will be created implicitly.")]
        public override IModel CreateModel(Uri uri)
        {
            return GetModel(uri);
        }

        public override void RemoveModel(Uri uri)
        {
            using (ITransaction transaction = this.BeginTransaction(IsolationLevel.ReadCommitted))
            {
                try
                {
                    var delete = new SparqlUpdate("DELETE FROM @graph WHERE { ?s ?p ?o . }").Bind("@graph", uri);
                    ExecuteNonQuery(delete, transaction);
                    
                    var clear = new SparqlUpdate("CLEAR GRAPH @graph").Bind("@graph", uri);
                    ExecuteNonQuery(clear, transaction);

                    var drop = new SparqlUpdate("DROP GRAPH @graph").Bind("@graph", uri);
                    ExecuteNonQuery(drop, transaction);

                    transaction.Commit();
                }
                catch (Exception)
                {
                }
            }
        }

        [Obsolete("This method does not list empty models. At the moment you should just call GetModel() and test for IsEmpty()")]
        public override bool ContainsModel(Uri uri)
        {
            if (uri != null)
            {
                using (ITransaction transaction = this.BeginTransaction(IsolationLevel.ReadCommitted))
                {
                    // SELECT, not ASK. An ASK always returns exactly one row -- the row *holding* the
                    // boolean -- so the Rows.Count > 0 test below answered true for every URI,
                    // including graphs that were never written. A SELECT with LIMIT 1 returns no rows
                    // when the graph is absent or empty, which is what the row count is asking.
                    //
                    // The graph keeps its AbsoluteUri spelling, which the manager's Read also names it by
                    // (#53), but now goes through the guard rather than being interpolated (ADR-0052).
                    string query = string.Format(
                        "SPARQL SELECT ?s WHERE {{ GRAPH {0} {{ ?s ?p ?o . }} }} LIMIT 1",
                        SparqlSerializer.SerializeIriRef(new UriRef(uri.AbsoluteUri)));

                    using (var result = ExecuteQuery(query, transaction))
                    {
                        return result.Rows.Count > 0;
                    }
                }
            }

            return false;
        }

        public override IModel GetModel(Uri uri)
        {
            return new Model(this, uri.ToUriRef());
        }

        public override IEnumerable<IModel> ListModels()
        {
            ISparqlQuery query = new SparqlQuery("SELECT DISTINCT ?g WHERE { GRAPH ?g { ?s ?p ?o } }");

            ISparqlQueryResult result = ExecuteQuery(query);

            foreach (BindingSet b in result.GetBindings())
            {
                IModel model = null;

                try
                {
                    var x = b["g"];

                    // OriginalString, not ToString(), which unescapes percent-encoding: a graph named
                    // with %3E came back with a raw '>' (ADR-0046, ADR-0052).
                    model = new Model(this, new UriRef(x is Uri graph ? graph.OriginalString : x.ToString()));
                }
                catch (Exception)
                {
                    continue;
                }

                if (model != null)
                {
                    yield return model;
                }
            }
        }

        public ITransaction BeginTransaction()
        {
            VirtuosoTransaction transaction = new VirtuosoTransaction(this);
            transaction.Transaction = Connection.BeginTransaction();

            return transaction;
        }

        public override ITransaction BeginTransaction(System.Data.IsolationLevel isolationLevel)
        {
            VirtuosoTransaction transaction = new VirtuosoTransaction(this);
            transaction.Transaction = Connection.BeginTransaction(isolationLevel);

            return transaction;
        }

        public override ISparqlQueryResult ExecuteQuery(ISparqlQuery query, ITransaction transaction = null)
        {
            return new VirtuosoSparqlQueryResult(query.Model, query, this, transaction);
        }

        public string CreateQuery(ISparqlQuery query)
        {
            return CreateQuery(query, null);
        }

        /// <summary>
        /// Creates the statement that runs a query.
        /// </summary>
        /// <param name="query">The query.</param>
        /// <param name="format">The format to get the result in as one text, see <see cref="VirtuosoJson"/> and
        /// <see cref="VirtuosoNTriples"/>, or <c>null</c> for a table.</param>
        internal string CreateQuery(ISparqlQuery query, string format)
        {
            StringBuilder queryBuilder = new StringBuilder();

            if (format != null)
            {
                queryBuilder.Append("DEFINE output:format " + SparqlSerializer.SerializeString(format) + " \n");
            }

            // Add Virtuoso specific describe mode for Describe queries.
            if (query.QueryType == SparqlQueryType.Describe)
            {
                // http://docs.openlinksw.com/virtuoso/rdfsparql.html: sql:describe-mode "SPO". 
                // This pair of procedures searches for all triples where the input IRIs are used 
                // as subjects; they are faster than the default routine which searches for all 
                // triples where the input IRIs are used as subjects or objects.
                queryBuilder.Append("DEFINE sql:describe-mode \"SPO\" \n");
            }

            // Add Virtuoso specific inferencing DEFINEs.
            // The models which can be used for inferencing is Virtuoso specific and
            // are therefore added here in the store.
            if (query.IsInferenceEnabled)
            {
                if (string.IsNullOrEmpty(_defaultInferenceRule))
                {
                    throw new Exception("You tried to query with inferencing but the inference rule is empty or not set.");
                }

                // The rule set's name is a string literal, so it is written like one (ADR-0052).
                queryBuilder.Append("DEFINE input:inference " + SparqlSerializer.SerializeString(_defaultInferenceRule) + " \n");
            }

            queryBuilder.Append(query.ToString());

            return string.Format("SPARQL {0}", queryBuilder);
        }

        public DataTable ExecuteQuery(string queryString, ITransaction transaction = null)
        {
            DataTable result = new DataTable();

            VirtuosoDataAdapter adapter = null;
            VirtuosoCommand command = null;

            try
            {
                if (Connection.State != ConnectionState.Open)
                {
                    throw new Exception("Lost database connection to Virtuoso store.");
                }

                Log?.Invoke(queryString);

                command = Connection.CreateCommand();
                command.CommandText = queryString;

                if (transaction != null && transaction is VirtuosoTransaction)
                {
                    command.Transaction = (transaction as VirtuosoTransaction).Transaction;
                }

                result.Columns.CollectionChanged += OnColumnsCollectionChanged;

                adapter = new VirtuosoDataAdapter(command);
                adapter.Fill(result);

                result.Columns.CollectionChanged -= OnColumnsCollectionChanged;
            }
            catch (InvalidOperationException ex)
            {
                string msg = string.Format("Error: Caught {0} exception.", ex.GetType());
                Debug.WriteLine(msg);
            }
            // This seems to be different in 7.x version of Openlink.Virtuoso.dll
            //catch (VirtuosoException e)
            //{

            //    if (e.ErrorCode == 40001)
            //        throw new ResourceLockedException(e);
            //    else

            //        throw;
            //}
            finally
            {
                if (adapter != null)
                {
                    adapter.Dispose();
                }

                if (command != null)
                {
                    command.Dispose();
                }
            }

            return result;
        }

        protected void ExecuteDirectQuery(string queryString, ITransaction transaction = null)
        {
            VirtuosoCommand command = null;

            try
            {
                command = Connection.CreateCommand();
                command.CommandText = queryString;

                Log?.Invoke(queryString);

                if (transaction is VirtuosoTransaction)
                {
                    command.Transaction = (transaction as VirtuosoTransaction).Transaction;
                }

                command.ExecuteNonQuery();
            }
            catch (InvalidOperationException)
            {
                Debug.WriteLine("Caught InvalidOperationExcetion.");
            }
            catch (VirtuosoException e)
            {
                if (e.Errors.Count > 0)
                {
                    var er = e.Errors[0];

                    if (er.SQLState == "40001")
                    {
                        throw new ResourceLockedException(e);
                    }

                    // "Invalid datetime format", such as DT011 for an xsd:time staged through a layered view
                    // (see HoldsTime). Most other errors are still swallowed here (#50), and this one then
                    // looked like a commit that worked.
                    if (er.SQLState == "22007")
                    {
                        throw new InvalidQueryException("Virtuoso could not convert a value in this update: " + er.Message, e, queryString);
                    }
                }
                else
                {
                    throw;
                }
            }
            finally
            {
                if (command != null)
                {
                    command.Dispose();
                }
            }
        }

        public override void ExecuteNonQuery(ISparqlUpdate update, ITransaction transaction = null)
        {
            string queryString = string.Format("SPARQL {{ {0} }}", update.ToString());

            ExecuteDirectQuery(queryString, transaction);
        }

        private string GetLocalPathFromUrl(Uri url)
        {
            string path;

            if (url.IsAbsoluteUri)
            {
                path = url.LocalPath;
            }
            else
            {
                path = Path.Combine(Directory.GetCurrentDirectory(), url.OriginalString.Substring(5));
            }

            return path;
        }

        public override Uri Read(Uri graph, Uri url, RdfSerializationFormat format, bool update)
        {
            // Note: Accessing the file scheme here throws an exception in case the URL is relative..
            if (url.IsFile)
            {
                string path = GetLocalPathFromUrl(url);

                using (TextReader reader = File.OpenText(path))
                {
                    if (format == RdfSerializationFormat.Trig)
                    {
                        return ReadQuadFormat(reader, graph, format, update);
                    }
                    else
                    {
                        return ReadTripleFormat(reader, graph, format, update);
                    }
                }
            }
            // https as well as http: rejecting it returned null rather than raising, so loading a
            // graph from an https URL failed silently. Fuseki already accepted both.
            else if (url.Scheme == "http" || url.Scheme == "https")
            {
                if (format == RdfSerializationFormat.Trig)
                {
                    throw new Exception("Loading of remote trig files is not supported yet.");
                }
                else
                {
                    return ReadRemoteTripleFormat(graph, url, format);
                }
            }
            else
            {
                string msg = string.Format("Unkown URL scheme {0}", url.Scheme);
                throw new ArgumentException(msg);
            }
        }

        public override Uri Read(Stream stream, Uri graph, RdfSerializationFormat format, bool update, bool leaveOpen = false)
        {
            // leaveOpen has to reach the reader: a plain StreamReader closes the caller's stream
            // when it is disposed, whatever the flag says.
            using (TextReader reader = new StreamReader(stream, Encoding.UTF8, true, 1024, leaveOpen))
            {
                if (format == RdfSerializationFormat.Trig || format == RdfSerializationFormat.NQuads || format == RdfSerializationFormat.JsonLd)
                {
                    return ReadQuadFormat(reader, graph, format, update);
                }
                else
                {
                    return ReadTripleFormat(reader, graph, format, update);
                }
            }
        }

        public override Uri Read(string content, Uri graph, RdfSerializationFormat format, bool update)
        {
                if (format == RdfSerializationFormat.Trig || format == RdfSerializationFormat.NQuads || format == RdfSerializationFormat.JsonLd)
                {
                    return ReadQuadFormat(content, graph, format, update);
                }
                else
                {
                    return ReadTripleFormat(content, graph, format, update);
                }
            
        }

        private IStoreReader GetStoreReader(RdfSerializationFormat format)
        {
            if (format == RdfSerializationFormat.JsonLd)
                return new JsonLdParser();
            if (format == RdfSerializationFormat.GZippedJsonLd)
                return new GZippedJsonLdParser();
            if (format == RdfSerializationFormat.NQuads)
                return new NQuadsParser();
            if (format == RdfSerializationFormat.GZippedNQuads)
                return new GZippedNQuadsParser();
            if (format == RdfSerializationFormat.Trig)
                return new TriGParser();
            if (format == RdfSerializationFormat.GZippedTrig)
                return new GZippedTriGParser();

            return null;
        }

        private IRdfReader GetParser(RdfSerializationFormat format)
        {
            if (format == RdfSerializationFormat.Turtle)
                return new TurtleParser();
            if (format == RdfSerializationFormat.GZippedTurtle)
                return new GZippedTurtleParser();
            if (format == RdfSerializationFormat.N3)
                return new Notation3Parser();
            if (format == RdfSerializationFormat.GZippedN3)
                return new GZippedNotation3Parser();
            if (format == RdfSerializationFormat.GZippedRdfXml)
                return new GZippedRdfXmlParser();
            if (format == RdfSerializationFormat.RdfXml)
                return new RdfXmlParser();
            return null;
        }

        private Uri ReadQuadFormat(TextReader reader, Uri graph, RdfSerializationFormat format, bool update)
        {
            using (VirtuosoManager manager = new VirtuosoManager(CreateConnectionString()))
            {
                using (ThreadSafeTripleStore store = new VDS.RDF.ThreadSafeTripleStore())
                {
                    IStoreReader parser = GetStoreReader(format);
                    if (parser == null)
                        throw new NotSupportedException();

                    parser.Load(store, reader);

                    foreach (var g in store.Graphs)
                    {
                        if (update)
                        {
                            manager.UpdateGraph(g.Name, g.Triples, new Triple[] { });
                        }
                        else
                        {
                            manager.SaveGraph(g);
                        }
                    }
                }
            }

            return graph;
        }

        private Uri ReadQuadFormat(string content, Uri graph, RdfSerializationFormat format, bool update)
        {
            using (VirtuosoManager manager = new VirtuosoManager(CreateConnectionString()))
            {
                using (ThreadSafeTripleStore store = new VDS.RDF.ThreadSafeTripleStore())
                {
                    IStoreReader parser = GetStoreReader(format);
                    if (parser == null)
                        throw new NotSupportedException();

                    parser.Load(store, content);

                    // 3.x: graphs are keyed by an IRefNode name rather than BaseUri.
                    var g = store.Graphs.FirstOrDefault(x => x.Name is IUriNode name && name.Uri.Equals(graph));

                    if( g != null )
                    {
                        if (update)
                        {
                            manager.UpdateGraph(g.Name, g.Triples, new Triple[] { });
                        }
                        else
                        {
                            manager.SaveGraph(g);
                        }
                    }
                }
            }

            return graph;
        }

        private Uri ReadTripleFormat(TextReader reader, Uri graphUri, RdfSerializationFormat format, bool update)
        {
            using (VirtuosoManager manager = new VirtuosoManager(CreateConnectionString()))
            {
                using (VDS.RDF.Graph graph = new VDS.RDF.Graph(graphUri))
                {
                    TryParse(reader, graph, format);

                    if (update)
                    {
                        manager.UpdateGraph(graphUri, graph.Triples, new Triple[] { });
                    }
                    else
                    {
                        manager.SaveGraph(graph);
                    }
                }
            }

            return graphUri;
        }

        private Uri ReadTripleFormat(string content, Uri graphUri, RdfSerializationFormat format, bool update)
        {
            using (VirtuosoManager manager = new VirtuosoManager(CreateConnectionString()))
            {
                using (VDS.RDF.Graph graph = new VDS.RDF.Graph(graphUri))
                {
                    var parser = GetParser(format);
                    if (parser == null)
                        throw new NotSupportedException();

                    graph.LoadFromString(content, parser);

                    if (update)
                    {
                        manager.UpdateGraph(graphUri, graph.Triples, new Triple[] { });
                    }
                    else
                    {
                        manager.SaveGraph(graph);
                    }
                }
            }

            return graphUri;
        }

        private Uri ReadRemoteTripleFormat(Uri graph, Uri location, RdfSerializationFormat format)
        {
            using (VirtuosoManager manager = new VirtuosoManager(CreateConnectionString()))
            {
                using (VDS.RDF.Graph g = new VDS.RDF.Graph(graph))
                {
                    LoadGraphFromUrl(g, location);

                    manager.SaveGraph(g);
                }
            }

            return graph;
        }

        public override void Write(Stream stream, Uri graph, RdfSerializationFormat format, INamespaceMap namespaces, Uri baseUri, bool leaveOpen = false)
        {
            using (VirtuosoManager manager = new VirtuosoManager(CreateConnectionString()))
            {
                using (VDS.RDF.Graph g = new VDS.RDF.Graph())
                {
                    if (namespaces != null)
                    {
                        g.NamespaceMap.ImportNamespaces(namespaces);
                    }

                    manager.LoadGraph(g, graph);

                    if (baseUri != null)
                    {
                        g.BaseUri = baseUri;
                    }

                    Write(stream, g, format, leaveOpen);
                }
            }
        }

        public override void Write(Stream stream, Uri graph, IRdfWriter formatWriter, bool leaveOpen = false)
        {
            using (VirtuosoManager manager = new VirtuosoManager(CreateConnectionString()))
            {
                using (VDS.RDF.Graph g = new VDS.RDF.Graph())
                {
                    manager.LoadGraph(g, graph);

                    Write(stream, g, formatWriter, leaveOpen);
                }
            }
        }

        public override IModelGroup CreateModelGroup(params Uri[] models)
        {
            List<IModel> result = new List<IModel>();

            foreach (var model in models)
            {
                result.Add(GetModel(model));
            }

            return new ModelGroup(this, result);
        }

        /// <summary>
        /// Creates a model group which allows for queries to be made on multiple models at once.
        /// </summary>
        /// <param name="models">The list of model handles that should be grouped together.</param>
        /// <returns></returns>
        public override IModelGroup CreateModelGroup(params IModel[] models)
        {
            List<IModel> result = new List<IModel>();

            foreach (var model in models)
            {
                result.Add(GetModel(model.Uri));
            }

            return new ModelGroup(this, result);
        }

        /// <summary>
        /// Indicates whether a triple holds an <c>xsd:time</c>, which Virtuoso accepts in a <c>DATA</c> block
        /// only.
        /// </summary>
        /// <remarks>
        /// Measured on 7.2: with <c>"10:15:00"^^xsd:time</c> in a <c>DELETE</c> or <c>INSERT</c> template, or in a
        /// pattern, the statement fails with <c>DT011: Cannot convert T10:15:00 to time</c>.
        /// </remarks>
        private static bool HoldsTime(string triple)
        {
            return triple.EndsWith("\"^^<http://www.w3.org/2001/XMLSchema#time>.", StringComparison.Ordinal);
        }

        /// <summary>
        /// Builds the update that removes some triples from a graph and adds others, with each
        /// <c>xsd:time</c> in a <c>DATA</c> block.
        /// </summary>
        /// <remarks>
        /// Only the times. A template turns every integer datatype into <c>xsd:integer</c> and a <c>DATA</c>
        /// block does not (measured on 7.2), so sending the other values in one would change what a commit
        /// stores, for data written before as for new data.
        /// </remarks>
        /// <param name="graph">The target graph, already serialized as an <c>IRIREF</c>.</param>
        /// <param name="deleted">Triples with no variables, each with its final dot. May be empty.</param>
        /// <param name="inserted">Triples with no variables, each with its final dot. May be empty.</param>
        /// <returns>One or more update operations.</returns>
        protected override string BuildGroundUpdate(string graph, ICollection<string> deleted, ICollection<string> inserted)
        {
            var operations = new List<string>();

            var otherDeleted = deleted.Where(t => !HoldsTime(t)).ToList();
            var otherInserted = inserted.Where(t => !HoldsTime(t)).ToList();

            if (otherDeleted.Count > 0 || otherInserted.Count > 0)
            {
                operations.Add(base.BuildGroundUpdate(graph, otherDeleted, otherInserted));
            }

            if (deleted.Any(HoldsTime))
            {
                operations.Add(string.Format("DELETE DATA {{ GRAPH {0} {{ {1} }} }}", graph, string.Join(" ", deleted.Where(HoldsTime))));
            }

            if (inserted.Any(HoldsTime))
            {
                operations.Add(string.Format("INSERT DATA {{ GRAPH {0} {{ {1} }} }}", graph, string.Join(" ", inserted.Where(HoldsTime))));
            }

            return string.Join(" ; ", operations);
        }

        public override void UpdateResource(Resource resource, Uri modelUri, ITransaction transaction = null, bool ignoreUnmappedProperties = false)
        {
            string guid = null;
            string updateString;

            if (resource.IsNew)
            {
                // IsBlankId, not CanBeQuerySubject: the semantic question — is this a blank node that
                // needs a server-minted identifier. Virtuoso then mints a nodeID:// IRI, which *is* a
                // usable query subject, which is exactly why the two questions must stay apart.
                // A label can come without the flag, see UriExtensions.CanBeQuerySubject.
                if (resource.Uri.IsBlankId || SparqlSerializer.SerializeUri(resource.Uri).StartsWith("_:", StringComparison.Ordinal))
                {
                    // Virtuoso does not support the SPARQL 1.1 BNODE constructor. Therefore,
                    // we add a special id to the resource upon creation which we later
                    // use to retrieve the blank node ID the server as assigned to the resource..
                    guid = Guid.NewGuid().ToString();

                    resource.AddProperty(_idProperty, guid);
                }

                string graph = SparqlSerializer.SerializeIriRef(modelUri);
                var triples = SerializeTriples(resource, ignoreUnmappedProperties);

                if (guid != null)
                {
                    // Written below, once the server has named the node. They need an operation of their own,
                    // where the label would name another node, and Virtuoso converts even a DATA block holding a
                    // time on a label as if it were a template (DT011).
                    triples.RemoveAll(HoldsTime);
                }

                updateString = triples.Any(HoldsTime)
                    ? "SPARQL { " + BuildGroundUpdate(graph, Array.Empty<string>(), triples) + " }"
                    : string.Format(@"
                    SPARQL
                    WITH {0}
                    INSERT {{ {1} }} ", graph, string.Join(" ", triples));
            }
            else if (TryBuildDeltaUpdate(resource, modelUri, ignoreUnmappedProperties, out updateString))
            {
                if (updateString == null)
                {
                    // Nothing changed since this copy was loaded — writing would only risk clobbering
                    // whatever another writer has done in the meantime.
                    resource.IsNew = false;
                    resource.IsSynchronized = true;

                    return;
                }

                // Virtuoso's ADO interface needs SPARQL updates prefixed to distinguish them from SQL. Braces
                // around it allow several operations, which BuildGroundUpdate can return.
                updateString = "SPARQL { " + updateString + " }";
            }
            else
            {
                // The resource was never synchronized, so there is no baseline to diff against and the
                // whole resource has to be replaced.
                //
                // Unlike StoreBase and the HTTP backends, the INSERT stays in the modify. The
                // duplication that made them hoist it -- a template instantiated once per solution,
                // minting a fresh blank node each time -- needs a _: label in the template, and
                // Virtuoso never produces one here: its blank ids are nodeID:// IRIs, serialized
                // bracketed, so every instantiation names the same node. The single OPTIONAL also
                // keeps an absent subject to one solution rather than none.
                //
                // Nor can it be hoisted as written: ExecuteDirectQuery sends a bare SPARQL prefix,
                // which takes one operation, and a ';' there is SQ074 -- which the error handler
                // swallows, so Commit() would return normally having written nothing.
                // CommitOfAnUnsynchronizedResourceReplacesItAndLinksABlankNodeOnce guards both.
                string graph = SparqlSerializer.SerializeIriRef(modelUri);
                string subject = SparqlSerializer.SerializeUri(resource.Uri);
                var triples = SerializeTriples(resource, ignoreUnmappedProperties);

                // With a time the two are separate operations after all. The subject stands in a DELETE
                // template, not only in a pattern as DELETE WHERE would have it: a _: label there matches every
                // triple of the graph, and in a template Virtuoso refuses it. See DeleteResource.
                updateString = triples.Any(HoldsTime)
                    ? string.Format("SPARQL {{ DELETE {{ GRAPH {0} {{ {1} ?p ?o. }} }} WHERE {{ GRAPH {0} {{ {1} ?p ?o. }} }} ; {2} }}",
                        graph, subject, BuildGroundUpdate(graph, Array.Empty<string>(), triples))
                    : string.Format(@"
                    SPARQL
                    WITH {0}
                    DELETE {{ {1} ?p ?o. }}
                    WHERE {{ OPTIONAL {{ {1} ?p ?o. }} }}
                    INSERT {{ {2} }} ", graph, subject, string.Join(" ", triples));
            }

            ExecuteDirectQuery(updateString, transaction);

            if (!string.IsNullOrEmpty(guid))
            {
                // Retrieve the blank node id from the id property value.
                string queryString = string.Format(@"SPARQL SELECT ?x FROM {0} WHERE {{ ?x <http://trinity-rdf.net/id> {1} . }}",
                    SparqlSerializer.SerializeIriRef(modelUri),
                    SparqlSerializer.SerializeString(guid));

                var result = ExecuteQuery(queryString, transaction);

                resource.Uri = new UriRef(result.Rows[0]["x"].ToString(), true);

                // Remove the id property from the resource *and* the model.
                resource.RemoveProperty(_idProperty, guid);

                updateString = string.Format(@"SPARQL DELETE FROM {0} {{ {1} <http://trinity-rdf.net/id> {2}. }}",
                    SparqlSerializer.SerializeIriRef(modelUri),
                    SparqlSerializer.SerializeIriRef(resource.Uri),
                    SparqlSerializer.SerializeString(guid));

                ExecuteDirectQuery(updateString, transaction);

                var times = SerializeTriples(resource, ignoreUnmappedProperties).Where(HoldsTime).ToList();

                if (times.Count > 0)
                {
                    string insert = BuildGroundUpdate(SparqlSerializer.SerializeIriRef(modelUri), Array.Empty<string>(), times);

                    ExecuteDirectQuery("SPARQL { " + insert + " }", transaction);
                }
            }

            // Last, because the snapshot it takes must not hold the id property.
            resource.IsNew = false;
            resource.IsSynchronized = true;
        }


        /// <remarks>
        /// <para>
        /// The resource is named in both triple patterns, so the store answers each from an index. The form
        /// this replaced, <c>?s ?p ?o . FILTER (?s = &lt;r&gt; || ?o = &lt;r&gt;)</c>, scanned the whole graph
        /// for every delete: 1.3 ms at 1,000 resources, 36 ms at 64,000, where the bound form stays near
        /// 0.8 ms. ADR-0042 records the same shape costing the same way on the layered model.
        /// </para>
        /// <para>
        /// One operation rather than <c>StoreBase</c>'s two <c>DELETE WHERE</c>s joined by <c>;</c>:
        /// <see cref="ExecuteDirectQuery"/> sends a bare <c>SPARQL</c> prefix, which takes one operation, and
        /// a <c>;</c> there is <c>SQ074</c>, which the error handler swallows. Each branch of the
        /// <c>UNION</c> binds only its own template triple's variables, and a template triple with an
        /// unbound variable is skipped, so each solution deletes exactly the triple it matched.
        /// </para>
        /// <para>
        /// Both IRIs go through <see cref="SparqlSerializer.SerializeUri"/>, which refuses one that cannot be
        /// written verbatim (ADR-0046). Interpolated raw, a space in the graph IRI stops the statement
        /// parsing and a <c>&gt;</c> injects text into it, and either way the error handler swallows the
        /// refusal (#50), so the call would return having deleted nothing.
        /// </para>
        /// <para>
        /// The resource is interpolated rather than bound, which makes a blank node label dangerous: in the
        /// <c>WHERE</c> a <c>_:</c> label is an existential variable that matches every triple. This form fails
        /// safe only because the label also appears in the <c>DELETE</c> template, where Virtuoso refuses it
        /// ("SP031: Blank nodes are not allowed in DELETE constructor patterns") and the graph is left
        /// untouched. Do not rewrite it as a <c>DELETE WHERE</c>, or into any other shape in which the label
        /// appears only as a pattern.
        /// </para>
        /// </remarks>
        public override void DeleteResource(Uri modelUri, Uri resourceUri, ITransaction transaction = null)
        {
            string resource = SparqlSerializer.SerializeUri(resourceUri);

            string delete = string.Format(@"
                SPARQL
                WITH {0}
                DELETE {{ {1} ?p ?o . ?s ?q {1} . }}
                WHERE {{ {{ {1} ?p ?o . }} UNION {{ ?s ?q {1} . }} }}",
                SparqlSerializer.SerializeIriRef(modelUri),
                resource);

            ExecuteDirectQuery(delete, transaction);
        }

        public override void DeleteResource(IResource resource, ITransaction transaction = null)
        {
            DeleteResource(resource.Model.Uri, resource.Uri, transaction);
        }

        #endregion

        #region Event Handlers

        private void OnColumnsCollectionChanged(object sender, CollectionChangeEventArgs e)
        {
            DataColumnCollection columns = sender as DataColumnCollection;

            if (columns != null)
            {
                columns[columns.Count - 1].DataType = typeof(Object);
            }
        }

        #endregion

        #region IDisposable

        ~VirtuosoStore()
        {
            Dispose(false);
        }

        public override void Dispose()
        {
            Dispose(true);

            GC.SuppressFinalize(this);
        }

        protected virtual void Dispose(bool isDisposing)
        {
            if (_isDisposed)
                return;

            if (isDisposing)
            {
                if (Connection != null)
                {
                    Connection.Close();
                    Connection.Dispose();
                }
            }

            _isDisposed = true;
        }

        #endregion
    }
}
