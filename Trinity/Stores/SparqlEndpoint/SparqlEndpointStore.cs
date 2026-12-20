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
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using System.Collections.Specialized;
using System.Web;
using VDS.RDF.Query;
using System.IO;
using VDS.RDF.Parsing;
using VDS.RDF;

namespace Semiodesk.Trinity.Store
{
    /// <summary>
    /// Storage that can can connect to Sparql Endpoints 
    /// 
    /// </summary>
    /// <see ref="http://www.w3.org/TR/rdf-sparql-protocol/#SparqlQuery"/>
    internal class SparqlEndpointStore : IStore
    {
        #region Members

        private readonly SparqlQueryClient _endpoint;

        /// <summary>
        /// Owned by this store and disposed with it; the client does not own it.
        /// </summary>
        private readonly HttpClient _httpClient;

        /// <summary>
        /// Indicates if the store is ready to be queried.
        /// </summary>
        public bool IsReady
        {
            get { throw new NotImplementedException(); }
        }

        /// <summary>
        /// Set this property to log the SPARQL queries which are executed on this store.
        /// For example, to log to the console, set this property to System.Console.Write(System.String).
        /// </summary>
        public Action<string> Log { get; set; }

        #endregion

        #region Constructor

        /// <param name="endpointUri">URI of the remote SPARQL endpoint.</param>
        /// <param name="proxy">Proxy to route requests through, if any.</param>
        /// <param name="credentials">Credentials to authenticate with, if any.</param>
        /// <remarks>
        /// <see cref="SparqlQueryClient"/> rather than the obsolete <c>SparqlRemoteEndpoint</c>.
        /// The proxy and credentials move with it: the old endpoint type carried them as its own
        /// properties, whereas the client takes an <see cref="HttpClient"/> and they belong on that
        /// client's handler.
        /// </remarks>
        public SparqlEndpointStore(Uri endpointUri, IWebProxy proxy = null, NetworkCredential credentials = null)
        {
            var handler = new HttpClientHandler();

            if (proxy != null)
            {
                handler.Proxy = proxy;
                handler.UseProxy = true;
            }

            if (credentials != null)
            {
                handler.Credentials = credentials;
            }

            _httpClient = new HttpClient(handler);
            _endpoint = new SparqlQueryClient(_httpClient, endpointUri);
        }

        #endregion

        #region Methods

        public ITransaction BeginTransaction(System.Data.IsolationLevel isolationLevel)
        {
            throw new NotImplementedException();
        }

        public IModelGroup CreateModelGroup(params Uri[] models)
        {
            List<IModel> modelList = new List<IModel>();

            foreach (var x in models)
            {
                modelList.Add(GetModel(x));
            }

            return new ModelGroup(this, modelList);
        }

        public IModelGroup CreateModelGroup(params IModel[] models)
        {
            List<IModel> modelList = new List<IModel>();

            // This approach might seem a bit redundant, but we want to make sure to get the model from the right store.
            foreach (var x in models)
            {
                // It was fetched and dropped, so the group came out empty (#68).
                modelList.Add(GetModel(x.Uri));
            }

            return new ModelGroup(this, modelList);
        }

        public IModel CreateModel(Uri uri)
        {
            throw new NotSupportedException();
        }

        public void RemoveModel(Uri uri)
        {
            throw new NotSupportedException();
        }

        public void RemoveModel(IModel model)
        {
            throw new NotSupportedException();
        }

        public bool ContainsModel(Uri uri)
        {
            throw new NotSupportedException();
        }

        public bool ContainsModel(IModel model)
        {
            throw new NotSupportedException();
        }

        public IModel GetModel(Uri uri)
        {
            return new Model(this, uri.ToUriRef());
        }

        public IModel GetOrCreateModel(Uri uri)
        {
            throw new NotSupportedException();
        }

        public IEnumerable<IModel> ListModels()
        {
            throw new NotSupportedException();
        }

        public ISparqlQueryResult ExecuteQuery(ISparqlQuery query, ITransaction transaction = null)
        {
            string q = query.ToString();

            Log?.Invoke(q);

            SparqlQueryParser p = new SparqlQueryParser();

            var x = p.ParseFromString(q);
            x.ClearNamedGraphs();
            x.ClearDefaultGraphs();

            SparqlEndpointQueryResult result = null;

            string queryString = x.ToString();

            // IStore.ExecuteQuery is synchronous and SparqlQueryClient offers no synchronous overload.
            // Task.Run is not optional: SparqlQueryClient's awaits capture the caller's
            // SynchronizationContext, so blocking on it directly from a UI thread (or any
            // single-threaded context) deadlocks — measured, where SparqlRemoteEndpoint did not.
            // GetAwaiter().GetResult() rather than .Result surfaces the original exception instead
            // of an AggregateException. See ADR-0038.
            if (query.QueryType == SparqlQueryType.Describe || query.QueryType == SparqlQueryType.Construct)
            {
                var r = Task.Run(() => _endpoint.QueryWithResultGraphAsync(queryString)).GetAwaiter().GetResult();
                result = new SparqlEndpointQueryResult(r, query);
            }
            else
            {
                var r = Task.Run(() => _endpoint.QueryWithResultSetAsync(queryString)).GetAwaiter().GetResult();
                result = new SparqlEndpointQueryResult(r,  query);
            }

            return result;
        }

        public void ExecuteNonQuery(ISparqlUpdate update, ITransaction transaction = null)
        {
            throw new NotSupportedException();
        }

        public Uri Read(string content, Uri url, RdfSerializationFormat format, bool update)
        {
            throw new NotSupportedException();
        }

        public Uri Read(Uri graphUri, Uri url, RdfSerializationFormat format, bool update)
        {
            throw new NotSupportedException();
        }

        public Uri Read(Stream stream, Uri graphUri, RdfSerializationFormat format, bool update, bool leaveOpen = false)
        {
            throw new NotSupportedException();
        }

        public void Write(Stream stream, Uri graphUri, RdfSerializationFormat format, INamespaceMap namespaces = null, Uri baseUri = null, bool leaveOpen = false)
        {
            throw new NotSupportedException();
        }

        public void Write(Stream stream, Uri graphUri, IRdfWriter formatWriter, bool leaveOpen = false)
        {
            throw new NotSupportedException();
        }

        /// <summary>
        /// Disposes the HTTP client this store owns.
        /// </summary>
        /// <remarks>
        /// This was a no-op, which was correct while the obsolete <c>SparqlRemoteEndpoint</c> held
        /// no disposable state. <see cref="SparqlQueryClient"/> is constructed around an
        /// <see cref="HttpClient"/> that this store creates, so it now has something to release.
        /// </remarks>
        public void Dispose()
        {
            _httpClient?.Dispose();
        }

        public void UpdateResource(Resource resource, Uri modelUri, ITransaction transaction = null, bool ignoreUnmappedProperties = false)
        {
            throw new NotSupportedException();
        }

        public void UpdateResources(IEnumerable<Resource> resources, Uri modelUri, ITransaction transaction = null, bool ignoreUnmappedProperties = false)
        {
            throw new NotSupportedException();
        }

        public void DeleteResource(Uri modelUri, Uri resourceUri, ITransaction transaction = null)
        {
            throw new NotSupportedException();
        }

        public void DeleteResource(IResource resource, ITransaction transaction = null)
        {
            throw new NotSupportedException();
        }

        public void DeleteResources(Uri modelUri, IEnumerable<Uri> resources, ITransaction transaction = null)
        {
            throw new NotSupportedException();
        }

        public void DeleteResources(IEnumerable<IResource> resources, ITransaction transaction = null)
        {
            throw new NotSupportedException();
        }

        /// <summary>
        /// Gets a SPARQL query which is used to retrieve all triples about a subject, identified by a URI.
        /// </summary>
        /// <param name="modelUri">The graph to be queried.</param>
        /// <param name="subjectUri">The subject to be described.</param>
        /// <returns>An instance of <c>ISparqlQuery</c></returns>
        public ISparqlQuery GetDescribeQuery(Uri modelUri, Uri subjectUri)
        {
            ISparqlQuery query = new SparqlQuery("DESCRIBE @subject FROM @model");
            query.Bind("@model", modelUri);
            query.Bind("@subject", subjectUri);

            return query;
        }

        #endregion
    }
}
