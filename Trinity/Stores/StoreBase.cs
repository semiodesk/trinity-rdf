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
using System.IO.Compression;
using System.Linq;
using System.Text;
using VDS.RDF;
using VDS.RDF.Parsing;
using VDS.RDF.Parsing.Handlers;
using VDS.RDF.Writing;

namespace Semiodesk.Trinity
{
    /// <summary>
    /// This class encapsulates the functionality of an abstract triple store. Cannot be used directly. 
    /// Use StoreFactory to get a concrete implementation.
    /// </summary>
    public abstract class StoreBase : IStore
    {
        #region Methods

        /// <summary>
        /// Indicates if the store is connected and awaiting queries.
        /// </summary>
        public virtual bool IsReady { get; protected set; } = true;

        /// <summary>
        /// Set this property to log the SPARQL queries which are executed on this store.
        /// For example, to log to the console, set this property to System.Console.Write(System.String).
        /// </summary>
        public Action<string> Log { get; set; }

        /// <summary>
        /// Indicates whether the store treats a plain literal and the same text typed as <c>xsd:string</c> as one
        /// term, as RDF 1.1 does.
        /// </summary>
        /// <remarks>
        /// A LINQ equality on a mapped string then looks up one spelling instead of both (ADR-0051). Return
        /// <c>true</c> only if a pattern with <c>"x"</c> finds a value however it was written: otherwise the query
        /// silently misses resources. The default, <c>false</c>, is right for every store.
        /// </remarks>
        protected internal virtual bool PlainLiteralsAreXsdStrings => false;

        /// <summary>
        /// The most resources a page of a layered view may hold for its removals to be looked up triple by triple,
        /// with <c>FILTER NOT EXISTS</c>. A larger page subtracts them with <c>MINUS</c>. Zero, the default, always
        /// uses <c>MINUS</c>.
        /// </summary>
        /// <remarks>
        /// Both forms return the same rows; which one is faster depends on how the server plans the query. Override
        /// this only after measuring it: Fuseki is almost three times slower with the lookup (ADR-0041).
        /// </remarks>
        protected internal virtual int MaxPageForRemovalLookup => 0;

        /// <summary>
        /// Removes model from the store.
        /// </summary>
        /// <param name="uri">Uri of the model which is to be removed.</param>
        public abstract void RemoveModel(Uri uri);

        /// <summary>
        /// Removes model from the store.
        /// </summary>
        /// <param name="model">Handle of the model which is to be removed.</param>
        public virtual void RemoveModel(IModel model)
        {
            RemoveModel(model.Uri);
        }

        /// <summary>
        /// Query if the model exists in the store.
        /// OBSOLETE: This method does not list empty models. At the moment you should just call GetModel() and test for IsEmpty
        /// </summary>
        /// <param name="uri">Uri of the model which is to be queried.</param>
        /// <returns></returns>
        [Obsolete("This method does not list empty models. At the moment you should just call GetModel() and test for IsEmpty")]
        public abstract bool ContainsModel(Uri uri);

        /// <summary>
        /// Query if the model exists in the store.
        /// OBSOLETE: This method does not list empty models. At the moment you should just call GetModel() and test for IsEmpty
        /// </summary>
        /// <param name="model">Handle to the model which is to be queried.</param>
        /// <returns></returns>
        [Obsolete("This method does not list empty models. At the moment you should just call GetModel() and test for IsEmpty")]
        public virtual bool ContainsModel(IModel model)
        {
            // A null model contains nothing; it is not an error. Every store's override of this
            // overload was a verbatim delegation to the Uri overload, so they are gone and this is
            // the single implementation -- which is what makes the guard reach all of them.
            return model != null && ContainsModel(model.Uri);
        }

        /// <summary>
        /// Lists all models in the store.
        /// </summary>
        /// <returns>All handles to existing models.</returns>
        public abstract IEnumerable<IModel> ListModels();

        /// <summary>
        /// Executes a <c>SparqlQuery</c> on the store.
        /// </summary>
        /// <param name="query">SPARQL query to be executed.</param>
        /// <param name="transaction">An optional transaction.</param>
        /// <returns></returns>
        public abstract ISparqlQueryResult ExecuteQuery(ISparqlQuery query, ITransaction transaction = null);

        /// <summary>
        /// Executes a string query directly on the store.
        /// </summary>
        /// <param name="queryString">SPARQL query to be executed.</param>
        /// <returns>A native return value is possible here.</returns>
        public virtual object ExecuteQuery(string queryString)
        {
            return null;
        }

        /// <summary>
        /// Executes a query on the store which does not expect a result.
        /// </summary>
        /// <param name="update">SPARQL Update to be executed.</param>
        /// <param name="transaction">An optional transaction.</param>
        public abstract void ExecuteNonQuery(ISparqlUpdate update, ITransaction transaction = null);

        /// <summary>
        /// Starts a transaction. The resulting transaction handle can be used to chain operations together.
        /// </summary>
        /// <param name="isolationLevel">Isolation level of the operations executed in the transaction.</param>
        /// <returns></returns>
        public abstract ITransaction BeginTransaction(System.Data.IsolationLevel isolationLevel);

        /// <summary>
        /// Loads a serialized graph from the given location into the current store. See allowed <see cref="RdfSerializationFormat">formats</see>.
        /// </summary>
        /// <param name="modelUri">Uri of the graph in this store</param>
        /// <param name="url">Location</param>
        /// <param name="format">Allowed formats</param>
        /// <param name="update">Pass false if you want to overwrite the existing data. True if you want to add the new data to the existing.</param>
        /// <returns></returns>
        public abstract Uri Read(Uri modelUri, Uri url, RdfSerializationFormat format, bool update);

        /// <summary>
        /// Loads a serialized graph from the given stream into the current store. See allowed <see cref="RdfSerializationFormat">formats</see>.
        /// </summary>
        /// <param name="stream">Stream containing a serialized graph</param>
        /// <param name="graphUri">Uri of the graph in this store</param>
        /// <param name="format">Allowed formats</param>
        /// <param name="update">Pass false if you want to overwrite the existing data. True if you want to add the new data to the existing.</param>
        /// <param name="leaveOpen">Indicates if the stream should be left open after reading completes.</param>
        /// <returns></returns>
        public abstract Uri Read(Stream stream, Uri graphUri, RdfSerializationFormat format, bool update, bool leaveOpen=false);

        /// <summary>
        /// Loads a serialized graph from the given string into the current store. See allowed <see cref="RdfSerializationFormat">formats</see>.
        /// </summary>
        /// <param name="content">string containing a serialized graph</param>
        /// <param name="graphUri">Uri of the graph in this store</param>
        /// <param name="format">Allowed formats</param>
        /// <param name="update">Pass false if you want to overwrite the existing data. True if you want to add the new data to the existing.</param>
        /// <returns></returns>
        public abstract Uri Read(string content, Uri graphUri, RdfSerializationFormat format, bool update);

        /// <summary>
        /// Writes a serialized graph to the given stream. See allowed <see cref="RdfSerializationFormat">formats</see>.
        /// </summary>
        /// <param name="fs">Stream to which the content should be written.</param>
        /// <param name="graphUri">Uri fo the graph in this store</param>
        /// <param name="format">Allowed formats</param>
        /// <param name="namespaces">Defines namespace to prefix mappings for the output.</param>
        /// <param name="baseUri">Base URI for shortening URIs in formats that support it.</param>
        /// <param name="leaveOpen">Indicates if the stream should be left open after the writing finished.</param>
        /// <returns></returns>
        public abstract void Write(Stream fs, Uri graphUri, RdfSerializationFormat format, INamespaceMap namespaces = null, Uri baseUri = null, bool leaveOpen = false);

        /// <summary>
        /// Writes a serialized graph to the given stream. See allowed <see cref="RdfSerializationFormat">formats</see>.
        /// </summary>
        /// <param name="fs">Stream to which the content should be written.</param>
        /// <param name="graphUri">Uri fo the graph in this store</param>
        /// <param name="writer">A RDF writer.</param>
        /// <param name="leaveOpen">Indicates if the stream should be left open after the writing finished.</param>
        /// <returns></returns>
        public abstract void Write(Stream fs, Uri graphUri, IRdfWriter writer, bool leaveOpen = false);

        /// <summary>
        /// Disposes this store and it's underlying connection. This object cannot be reused after disposing.
        /// </summary>
        public abstract void Dispose();

        /// <summary>
        /// Adds a new model with the given uri to the storage. 
        /// </summary>
        /// <param name="uri">Uri of the model</param>
        /// <returns>Handle to the model</returns>
        [Obsolete("It is not necessary to create models explicitly. Use GetModel() instead, if the model does not exist, it will be created implicitly.")]
        public virtual IModel CreateModel(Uri uri)
        {
            return new Model(this, new UriRef(uri));
        }

        /// <summary>
        /// Gets a handle to a model in the store.
        /// </summary>
        /// <param name="uri">Model URI.</param>
        /// <returns></returns>
        public virtual IModel GetModel(Uri uri)
        {
            return new Model(this, new UriRef(uri));
        }

        /// <summary>
        /// Creates a model group which allows for queries to be made on multiple models at once.
        /// </summary>
        /// <param name="models">The list of uris of the models that should be grouped together.</param>
        /// <returns></returns>
        public virtual IModelGroup CreateModelGroup(params Uri[] models)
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
        public virtual IModelGroup CreateModelGroup(params IModel[] models)
        {
            List<IModel> result = new List<IModel>();

            foreach (var model in models)
            {
                result.Add(GetModel(model.Uri));
            }

            return new ModelGroup(this, result);
        }


        /// <summary>
        /// Updates the properties of a resource in the backing RDF store.
        /// </summary>
        /// <param name="resource">Resource that is to be updated in the backing store.</param>
        /// <param name="modelUri">Uri of the model where the resource will be updated</param>
        /// <param name="transaction">Transaction associated with this action.</param>
        /// <param name="ignoreUnmappedProperties">Set this to true to update only mapped properties.</param>
        public virtual void UpdateResource(Resource resource, Uri modelUri, ITransaction transaction = null, bool ignoreUnmappedProperties = false)
        {
            string updateString;

            if (resource.IsNew)
            {
                // IsBlankId, not CanBeQuerySubject: this asks whether the resource is a blank node and
                // therefore needs a server-minted identifier — the semantic question, independent of
                // whether the placeholder happens to be writable.
                if (resource.Uri.IsBlankId)
                {
                    string queryString = string.Format(@"SELECT BNODE() AS ?x FROM {0} WHERE {{}}", SparqlSerializer.SerializeIriRef(modelUri));

                    var result = ExecuteQuery(new SparqlQuery(queryString), transaction);
                    var id = result.GetBindings().First()["x"] as UriRef;

                    resource.Uri = id;
                }

                updateString = string.Format(@"
                    INSERT {{ GRAPH {0} {{ {1} }} }}
                    WHERE {{}}",
                SparqlSerializer.SerializeIriRef(modelUri),
                SparqlSerializer.SerializeResource(resource, ignoreUnmappedProperties));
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
            }
            else
            {
                // The resource was never synchronized, so there is no baseline to diff against and the
                // whole resource has to be replaced.
                // Two operations rather than one modify, for the reason given in WriteWholesale:
                // a modify instantiates its ground INSERT template once per solution, and a blank
                // node in that template is minted fresh each time, so a blank-node-valued link is
                // duplicated once per existing triple on the subject.
                updateString = string.Format(@"
                    DELETE WHERE {{ GRAPH {0} {{ {1} ?p ?o. }} }} ;
                    INSERT DATA {{ GRAPH {0} {{ {2} }} }} ",
                SparqlSerializer.SerializeIriRef(modelUri),
                SparqlSerializer.SerializeUri(resource.Uri),
                SparqlSerializer.SerializeResource(resource, ignoreUnmappedProperties));
            }

            ExecuteNonQuery(new SparqlUpdate(updateString), transaction);

            resource.IsNew = false;
            resource.IsSynchronized = true;
        }

        /// <summary>
        /// Builds a SPARQL update that writes only the values which changed since the resource was last
        /// synchronized, instead of replacing the resource as a whole.
        /// </summary>
        /// <remarks>
        /// Naming only the changed triples is what stops two callers who loaded the same resource from
        /// erasing each other's edits — see <c>doc/trinity-write-semantics.md</c>. Every store backend
        /// shares this so the semantics cannot drift between them.
        /// </remarks>
        /// <param name="resource">The resource being committed.</param>
        /// <param name="modelUri">Uri of the model the resource lives in.</param>
        /// <param name="ignoreUnmappedProperties">Set this to true to write only mapped properties.</param>
        /// <param name="updateString">
        /// Receives the update, or <c>null</c> when nothing changed and no write is needed.
        /// </param>
        /// <returns>
        /// False if the resource has never been synchronized, so no delta can be computed and the caller
        /// must fall back to replacing the whole resource.
        /// </returns>
        protected bool TryBuildDeltaUpdate(Resource resource, Uri modelUri, bool ignoreUnmappedProperties, out string updateString)
        {
            updateString = null;

            if (!SparqlSerializer.TrySerializeResourceDelta(resource, ignoreUnmappedProperties, out var deleted, out var inserted))
            {
                return false;
            }

            if (deleted.Count == 0 && inserted.Count == 0)
            {
                return true;
            }

            var subject = SparqlSerializer.SerializeUri(resource.Uri);

            updateString = BuildGroundUpdate(
                SparqlSerializer.SerializeIriRef(modelUri),
                SerializeTriples(subject, deleted),
                SerializeTriples(subject, inserted));

            return true;
        }

        /// <summary>
        /// Builds the update that removes some triples from a graph and adds others.
        /// </summary>
        /// <remarks>
        /// The one place a commit's delta becomes SPARQL, for a single resource and for a batch, so a store
        /// that cannot run this form overrides it once.
        /// </remarks>
        /// <param name="graph">The target graph, already serialized as an <c>IRIREF</c>.</param>
        /// <param name="deleted">Triples with no variables, each with its final dot. May be empty.</param>
        /// <param name="inserted">Triples with no variables, each with its final dot. May be empty.</param>
        /// <returns>The update.</returns>
        protected virtual string BuildGroundUpdate(string graph, ICollection<string> deleted, ICollection<string> inserted)
        {
            var update = new StringBuilder();

            // GRAPH-qualified, not WITH-scoped: a graph-scoped modify against a graph holding no
            // triples silently applies nothing on Jena. See UpdateResources for the measurement.
            if (deleted.Count > 0)
            {
                update.AppendFormat("DELETE {{ GRAPH {0} {{ {1} }} }} ", graph, string.Join(" ", deleted));
            }

            if (inserted.Count > 0)
            {
                update.AppendFormat("INSERT {{ GRAPH {0} {{ {1} }} }} ", graph, string.Join(" ", inserted));
            }

            // An empty pattern yields exactly one solution, so the ground templates apply once.
            update.Append("WHERE {}");

            return update.ToString();
        }

        /// <summary>
        /// Turns <c>predicate object</c> fragments into triples of a single subject.
        /// </summary>
        private static List<string> SerializeTriples(string subject, IEnumerable<string> predicateObjects)
        {
            return predicateObjects.Select(predicateObject => subject + " " + predicateObject + ".").ToList();
        }

        /// <summary>
        /// The triples a resource is written as, each with its final dot.
        /// </summary>
        /// <param name="resource">The resource to write.</param>
        /// <param name="ignoreUnmappedProperties">Set this to true to write only mapped properties.</param>
        protected static List<string> SerializeTriples(Resource resource, bool ignoreUnmappedProperties)
        {
            return SerializeTriples(
                SparqlSerializer.SerializeUri(resource.Uri),
                SparqlSerializer.SerializeWrittenTerms(resource, ignoreUnmappedProperties));
        }

        /// <summary>
        /// Updates the properties of multiple resources in the backing RDF store.
        /// </summary>
        /// <param name="resources">Resources that are to be updated in the backing store.</param>
        /// <param name="modelUri">Uri of the model where the resource will be updated</param>
        /// <param name="transaction">Transaction associated with this action.</param>
        /// <param name="ignoreUnmappedProperties">Set this to true to update only mapped properties.</param>
        public virtual void UpdateResources(IEnumerable<Resource> resources, Uri modelUri, ITransaction transaction = null, bool ignoreUnmappedProperties = false)
        {
            // Materialized once. The sequence is walked twice -- to build the update and again to
            // set the flags -- and a deferred source would re-run its query, so the flags would
            // land on a second set of objects and the caller's would stay dirty.
            var batch = resources as IList<Resource> ?? resources.ToList();

            // SerializeIriRef, not SerializeUri: this lands after GRAPH, where the grammar demands an
            // IRIREF, and SerializeUri emits a blank node label bare (ADR-0046).
            string graph = SparqlSerializer.SerializeIriRef(modelUri);

            // Resources that have been synchronized are written as a delta, exactly as in
            // UpdateResource — a bulk write must not erase other writers' values either.
            var deltaDelete = new List<string>();
            var deltaInsert = new List<string>();

            // Resources without a baseline still have to be replaced wholesale.
            var wholesale = new List<Resource>();

            foreach (var res in batch)
            {
                if (SparqlSerializer.TrySerializeResourceDelta(res, ignoreUnmappedProperties, out var deleted, out var inserted))
                {
                    var subject = SparqlSerializer.SerializeUri(res.Uri);

                    deltaDelete.AddRange(SerializeTriples(subject, deleted));
                    deltaInsert.AddRange(SerializeTriples(subject, inserted));
                }
                else
                {
                    wholesale.Add(res);
                }
            }

            // GRAPH <g> around every template, rather than scoping the operation with WITH <g>.
            //
            // A WITH-scoped modify against a graph that holds no triples matches nothing, applies
            // nothing, and answers success -- so a bulk write into a fresh model was silently lost
            // on Fuseki, at any batch size. It is not that the graph must first be "created": Jena
            // has no empty named graphs, so CREATE SILENT GRAPH does not help and was measured not
            // to. What works is naming the graph inside each template, which the store then creates
            // as it inserts. Verified against Fuseki 5.1.0 with raw curl for all three shapes: a
            // wholesale write into a fresh graph, a delta into a fresh graph, and a wholesale write
            // that must replace existing triples.
            if (deltaDelete.Count > 0 || deltaInsert.Count > 0)
            {
                string delta = BuildGroundUpdate(graph, deltaDelete, deltaInsert);

                ExecuteNonQuery(new SparqlUpdate(delta), transaction);
            }

            WriteWholesale(wholesale, graph, transaction, ignoreUnmappedProperties, nameof(resources));

            foreach (var resource in batch)
            {
                resource.IsNew = false;
                resource.IsSynchronized = true;
            }
        }

        /// <summary>
        /// Replaces every resource in <paramref name="wholesale"/> outright: all of its existing
        /// triples are deleted and the serialized resource inserted.
        /// </summary>
        /// <remarks>
        /// One variable triple pattern with the subjects bound by <c>VALUES</c>, rather than one
        /// pattern per resource. The per-resource form put every subject in a single <c>OPTIONAL</c>
        /// block, and that block is a <b>conjunction</b>, which broke twice over:
        ///
        /// <list type="bullet">
        /// <item>One subject with no triples yielded zero solutions for the whole group, so every
        /// <c>DELETE</c> template triple was skipped for holding an unbound variable while the ground
        /// <c>INSERT</c> still applied — turning every other replace in the batch into a merge. That
        /// is the silent corruption of ADR-0042, reachable by adding one new resource to a batch.</item>
        /// <item>Cost was the product of the subjects' triple counts rather than their sum: measured
        /// on the in-memory store at six triples each, three resources took 10 ms and six took
        /// 1374 ms, roughly four times per resource added.</item>
        /// </list>
        ///
        /// Splitting into one <c>OPTIONAL</c> per resource fixes only the first: adjacent optionals
        /// still left-join into a cross product. Binding the subject instead fixes both — 20 resources
        /// measure 6 ms — and it is the convention ADR-0046 already sets for bulk subject constraints.
        /// </remarks>
        /// <param name="wholesale">Resources to replace. May be empty.</param>
        /// <param name="graph">The target graph, already serialized as an <c>IRIREF</c>.</param>
        /// <param name="transaction">Transaction associated with this action.</param>
        /// <param name="ignoreUnmappedProperties">Set this to true to update only mapped properties.</param>
        /// <param name="paramName">Name of the public parameter the resources arrived in.</param>
        private void WriteWholesale(IList<Resource> wholesale, string graph, ITransaction transaction, bool ignoreUnmappedProperties, string paramName)
        {
            if (wholesale.Count == 0)
            {
                return;
            }

            foreach (var res in wholesale)
            {
                // Checked before anything is built, and deliberately rather than left to
                // GenerateSubjectBindings, which *skips* a subject it cannot bind. Skipping here
                // would leave the resource's existing triples in place while the ground INSERT added
                // the new ones — a silent partial write, where a blank id currently fails closed on
                // the DELETE template (ADR-0039). Losing that would be a worse trade than the throw.
                // paramName, not nameof(wholesale): the caller passed 'resources', and naming a
                // private local in the exception tells them nothing they can act on.
                QuerySubject.Require(res.Uri, paramName);
            }

            for (var offset = 0; offset < wholesale.Count; offset += SparqlSerializer.SubjectBindingBatchSize)
            {
                var chunk = wholesale.Skip(offset).Take(SparqlSerializer.SubjectBindingBatchSize).ToList();

                // Exactly one block: at most one because the chunk is the batch size, and at least
                // one because the loop above refused every subject GenerateSubjectBindings would
                // have skipped. Without that guard an all-blank chunk yields no blocks at all.
                var values = SparqlSerializer
                    .GenerateSubjectBindings("?s", chunk.Select(r => r.Uri))
                    .Single();

                var insert = new StringBuilder();

                foreach (var res in chunk)
                {
                    insert.Append($" {SparqlSerializer.SerializeResource(res, ignoreUnmappedProperties)} ");
                }

                // Two operations in one request, rather than one modify carrying both templates.
                // A modify instantiates its INSERT template once per solution, and the template is
                // ground, so a subject with six existing triples inserted it six times over. RDF is
                // a set, so repeated IRIs collapse -- but a blank node in the template is minted
                // fresh each time, so a blank-node-valued link became six links to six distinct
                // nodes.
                //
                // Measured rather than inferred from one backend, because this is a corner of the
                // spec implementations could reasonably read differently. Through Trinity, the
                // in-memory store, Fuseki 5.1.0 and GraphDB 10.8.0 each returned six links to six
                // distinct empty nodes for six existing triples; the labelled child itself stays one
                // node, because its own triples are not in the parent's template. Virtuoso 7.2.14
                // duplicates too when handed a _: label in raw SPARQL, but Trinity never hands it
                // one: its blank ids are nodeID:// IRIs, serialized bracketed, so it is immune
                // here. The cost half stands on its own regardless -- per-solution instantiation
                // makes it the product of the subjects' triple counts, and hoisting makes it linear
                // (n=1000: 1870 ms -> 66 ms).
                //
                // Blank-node identity is now per operation, so two resources in different chunks
                // that reference the same blank child get two nodes. That is strictly better than
                // per solution, and narrower than the batch sizes callers use.
                //
                // The OPTIONAL goes with it. It existed so the ground INSERT still applied when the
                // subject had no triples; INSERT DATA is unconditional, so the DELETE now matches
                // only what it means to delete.
                var updateString =
                    $"DELETE {{ GRAPH {graph} {{ ?s ?p ?o. }} }} "
                    + $"WHERE {{ {values} GRAPH {graph} {{ ?s ?p ?o. }} }} ; "
                    + $"INSERT DATA {{ GRAPH {graph} {{ {insert} }} }}";

                ExecuteNonQuery(new SparqlUpdate(updateString), transaction);
            }
        }

        /// <summary>
        /// Writes statements to the given stream, with their terms as they are.
        /// </summary>
        /// <param name="stream">Stream to which the content should be written.</param>
        /// <param name="statements">The statements.</param>
        /// <param name="format">The serialization format.</param>
        /// <param name="leaveOpen">Indicates if the stream should be left open after writing completes.</param>
        public void Write(Stream stream, IEnumerable<Statement> statements, RdfSerializationFormat format, bool leaveOpen = false)
        {
            using (Graph graph = ToGraph(statements))
            {
                Write(stream, graph, format, leaveOpen);
            }
        }

        /// <summary>
        /// The statements as a graph, with their terms as they are.
        /// </summary>
        /// <remarks>
        /// Static because it needs no store: the JSON-LD writer for a query result builds its graph here too.
        /// </remarks>
        internal static Graph ToGraph(IEnumerable<Statement> statements)
        {
            var graph = new Graph();

            // By identifier, so one blank node stays one. Its label is not kept: a store's own form of it,
            // such as Virtuoso's nodeID://b1, is no label in any of the formats.
            var blankNodes = new Dictionary<string, INode>();

            // Not the UriRef itself: its hash code differs from a Uri's, so dotNetRDF would not find such a
            // node where it looks one up by a Uri of its own, as its writers do.
            Uri ToUri(UriRef uri) => new Uri(uri.OriginalString);

            INode ToNode(object term)
            {
                switch (term)
                {
                    case UriRef uri when uri.IsBlankId:
                        if (!blankNodes.TryGetValue(uri.OriginalString, out INode blankNode))
                        {
                            blankNodes[uri.OriginalString] = blankNode = graph.CreateBlankNode();
                        }

                        return blankNode;

                    case UriRef uri:
                        return graph.CreateUriNode(ToUri(uri));

                    case LangString langString:
                        return graph.CreateLiteralNode(langString.Value, langString.Language);

                    case TypedLiteral literal:
                        return graph.CreateLiteralNode(literal.Value, ToUri(literal.Datatype));

                    default:
                        return graph.CreateLiteralNode((string)term);
                }
            }

            foreach (Statement statement in statements)
            {
                graph.Assert(new Triple(ToNode(statement.Subject), ToNode(statement.Predicate), ToNode(statement.Object)));
            }

            return graph;
        }

        /// <summary>
        /// Writes a serialized graph to the given stream. See allowed <see cref="RdfSerializationFormat">formats</see>.
        /// </summary>
        /// <param name="stream">Stream to which the content should be written.</param>
        /// <param name="graph">The graph to be serialized.</param>
        /// <param name="format">The serialization format.</param>
        /// <param name="leaveOpen">Indicates if the stream should be left open after writing completes.</param>
        public void Write(Stream stream, IGraph graph, RdfSerializationFormat format, bool leaveOpen)
        {
            WriteGraph(stream, graph, format, leaveOpen);
        }

        /// <summary>
        /// Writes a graph in the given format. Static because serializing needs no store: a single
        /// resource is written through here as well.
        /// </summary>
        internal static void WriteGraph(Stream stream, IGraph graph, RdfSerializationFormat format, bool leaveOpen)
        {
            WriteGraph(stream, graph, graph.Triples, format, leaveOpen);
        }

        /// <summary>
        /// Writes triples under the prefixes, the base URI and the name of a graph.
        /// </summary>
        /// <remarks>
        /// The two are separate because a graph cannot hold two triples that differ only in how an IRI is
        /// spelled. The text formats can, and write the triples as given. Every other format is written by
        /// dotNetRDF from the graph, so there the graph must hold the same triples.
        /// </remarks>
        internal static void WriteGraph(Stream stream, IGraph graph, IEnumerable<Triple> triples, RdfSerializationFormat format, bool leaveOpen)
        {
            // Before anything is written, a zipped format's header included.
            RequireNoTripleTerms(stream, triples, format, leaveOpen);

            RdfSerializationFormat plain = GetUnzippedFormat(format);

            if (plain != format)
            {
                // Not dotNetRDF's GZipped*Writer classes: they would bring back the writers that
                // RdfTextWriter replaces.
                using (var zip = new GZipStream(stream, CompressionMode.Compress, leaveOpen))
                {
                    WriteGraph(zip, graph, triples, plain, leaveOpen: true);
                }

                return;
            }

            StreamWriter writer = new StreamWriter(stream);

            try
            {
                switch (format)
                {
                    case RdfSerializationFormat.Json:
                        new RdfJsonWriter().Save(graph, writer, true);
                        break;

                    case RdfSerializationFormat.JsonLd:
                        new SingleGraphWriter(new JsonLdWriter()).Save(graph, writer, true);
                        break;

                    case RdfSerializationFormat.RdfXml:
                        // Medium is the highest level at which dotNetRDF does not look for lists to
                        // abbreviate, a search that never ends for a list that runs in a circle (ADR-0057).
                        new RdfXmlWriter(WriterCompressionLevel.Medium).Save(graph, writer, true);
                        break;

                    default:
                        RdfTextWriter.Write(writer, triples, graph, format);
                        break;
                }

                writer.Flush();
            }
            finally
            {
                if (!leaveOpen)
                {
                    writer.Dispose();
                }
            }
        }

        /// <summary>
        /// Refuses to write a triple whose subject or object is itself a triple. The refusal closes the stream as
        /// writing it would have, unless it is to be left open.
        /// </summary>
        /// <remarks>
        /// dotNetRDF's writers do not agree on one: the JSON-LD writer puts <c>null</c> in its place, and TriG was
        /// written as <c>&lt;&lt; s p o &gt;&gt;</c>, which RDF 1.2 reads as another graph, a reifier of the
        /// triple (ADR-0055).
        /// </remarks>
        /// <param name="stream">The stream they are to be written to. Nothing is written to it here.</param>
        /// <param name="triples">The triples to be written.</param>
        /// <param name="format">The format they are to be written in.</param>
        /// <param name="leaveOpen">Leaves the stream open when a triple is refused.</param>
        /// <exception cref="RdfOutputException">A triple holds a triple.</exception>
        internal static void RequireNoTripleTerms(Stream stream, IEnumerable<Triple> triples, RdfSerializationFormat format, bool leaveOpen)
        {
            Triple found = triples.FirstOrDefault(HoldsTripleTerm);

            if (found != null)
            {
                if (!leaveOpen)
                {
                    stream?.Dispose();
                }

                throw new RdfOutputException($"The triple {found} cannot be written as {format}: a term of it is itself a triple.");
            }
        }

        private static bool HoldsTripleTerm(Triple triple)
        {
            return triple.Subject is ITripleNode || triple.Object is ITripleNode;
        }

        /// <summary>
        /// The format inside a zipped one. Any other format is returned as it is.
        /// </summary>
        internal static RdfSerializationFormat GetUnzippedFormat(RdfSerializationFormat format)
        {
            switch (format)
            {
                case RdfSerializationFormat.GZippedJsonLd: return RdfSerializationFormat.JsonLd;
                case RdfSerializationFormat.GZippedN3: return RdfSerializationFormat.N3;
                case RdfSerializationFormat.GZippedNQuads: return RdfSerializationFormat.NQuads;
                case RdfSerializationFormat.GZippedRdfXml: return RdfSerializationFormat.RdfXml;
                case RdfSerializationFormat.GZippedTrig: return RdfSerializationFormat.Trig;
                case RdfSerializationFormat.GZippedTurtle: return RdfSerializationFormat.Turtle;
                default: return format;
            }
        }

        /// <summary>
        /// Writes a serialized graph to the given stream using a specific RDF writer.
        /// </summary>
        /// <param name="stream">Stream to which the content should be written.</param>
        /// <param name="graph">The graph to be serialized.</param>
        /// <param name="formatWriter">A RDF format writer.</param>
        /// <param name="leaveOpen">Indicates if the stream should be left open after writing completes.</param>
        public void Write(Stream stream, IGraph graph, IRdfWriter formatWriter, bool leaveOpen)
        {
            StreamWriter streamWriter = new StreamWriter(stream);

            formatWriter.Save(graph, streamWriter, leaveOpen);

            if(leaveOpen)
            {
                streamWriter.Flush();
            }
        }

        /// <summary>
        /// Removes a resource from a model, including every statement that references it as an object.
        /// </summary>
        /// <param name="modelUri">Uri of the model the resource belongs to.</param>
        /// <param name="resourceUri">Uri of the resource to be removed.</param>
        /// <param name="transaction">Transaction associated with this action.</param>
        public virtual void DeleteResource(Uri modelUri, Uri resourceUri, ITransaction transaction = null)
        {
            // NOTE: Regrettably, dotNetRDF does not support the full SPARQL 1.1 update syntax. To be precise,
            // it does not support FILTERs or OPTIONAL in Modify clauses.

            SparqlUpdate delete = new SparqlUpdate(@"
                DELETE WHERE { GRAPH @graph { @subject ?p ?o . } }; 
                DELETE WHERE { GRAPH @graph { ?s ?p @object . } }");
            delete.Bind("@graph", modelUri);
            delete.Bind("@subject", resourceUri);
            delete.Bind("@object", resourceUri);

            ExecuteNonQuery(delete, transaction);
        }

        /// <summary>
        /// Removes a resource from its model, including every statement that references it as an object.
        /// </summary>
        /// <param name="resource">The resource to be removed.</param>
        /// <param name="transaction">Transaction associated with this action.</param>
        public virtual void DeleteResource(IResource resource, ITransaction transaction = null)
        {
            DeleteResource(resource.Model.Uri, resource.Uri, transaction);
        }

        /// <summary>
        /// Removes several resources from a model, including statements that reference them as objects.
        /// </summary>
        /// <param name="modelUri">Uri of the model the resources belong to.</param>
        /// <param name="resources">Uris of the resources to be removed.</param>
        /// <param name="transaction">Transaction associated with this action.</param>
        public virtual void DeleteResources(Uri modelUri, IEnumerable<Uri> resources, ITransaction transaction = null)
        {
            foreach (var resource in resources)
                DeleteResource(modelUri, resource, transaction);
        }

        /// <summary>
        /// Removes several resources from their models, including statements that reference them as objects.
        /// </summary>
        /// <param name="resources">The resources to be removed.</param>
        /// <param name="transaction">Transaction associated with this action.</param>
        public virtual void DeleteResources(IEnumerable<IResource> resources, ITransaction transaction = null)
        {
            foreach (var resource in resources)
                DeleteResource(resource, transaction);
        }

        /// <summary>
        /// Groups the graphs parsed from a TriG file by the graph they should be written to, merging
        /// any that share a target.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Lives here rather than in each backend because it was written twice, identically, and two
        /// copies of a routing rule drift into triples landing in the wrong graph on one backend only
        /// -- the hardest version of this bug to notice. A new backend gets the behaviour rather than
        /// a third copy.
        /// </para>
        /// A graph carrying its own name is written under that name. Triples carrying none go to
        /// <paramref name="graphUri"/>, the graph the caller asked to read into: they have no home of
        /// their own, and silently discarding them would be data loss the caller cannot detect, since
        /// <c>Read</c> returns the same URI either way.
        /// </remarks>
        /// <param name="store">The parsed TriG content.</param>
        /// <param name="graphUri">Target for triples with no graph name of their own.</param>
        /// <exception cref="NotSupportedException">The file uses the RDF-star syntax. No graph has been written
        /// then.</exception>
        protected static IEnumerable<(Uri Uri, IGraph Graph)> GroupByTargetGraph(ITripleStore store, Uri graphUri)
        {
            var targets = new Dictionary<string, (Uri Uri, IGraph Graph)>();

            foreach (var parsed in store.Graphs)
            {
                RequireNoRdfStar(parsed);

                var target = (parsed.Name as IUriNode)?.Uri ?? graphUri;

                if (!targets.TryGetValue(target.OriginalString, out var entry))
                {
                    // Named with the target so the graph is self-describing; BaseUri because that is
                    // what the connector actually reads when deciding where to write (ADR-0038).
                    IGraph merged = new Graph(new UriNode(target)) { BaseUri = target };

                    entry = (target, merged);
                    targets[target.OriginalString] = entry;
                }

                entry.Graph.Merge(parsed);
            }

            return targets.Values;
        }

        /// <summary>
        /// Gets a SPARQL query which is used to retrieve all triples about a subject, identified by a URI.
        /// </summary>
        /// <remarks>
        /// A blank id never reaches this: <c>Model.GetResource</c> refuses one through <c>QuerySubject.Require</c>.
        /// The query is a bare <c>DESCRIBE</c> on purpose, and it is the only one: no store overrides it, which
        /// <c>ResourceMappingTest.DescribesTheSubjectWithoutAPattern</c> enforces. Four stores used to, with
        /// <c>DESCRIBE ?s ... WHERE { ?s ?p ?o . VALUES ?s { ... } }</c>, copies of a 2021 blank-id workaround
        /// whose reason is gone. That form has one solution per triple of the subject, and dotNetRDF's
        /// in-memory engine describes the subject once per solution: 561 MB instead of 4 MB for a resource
        /// with 2000 values (#63).
        /// <para>
        /// On GraphDB the pattern also did a second job, by accident. GraphDB's <c>DESCRIBE</c> includes the
        /// incoming triples, and a subject with no outgoing ones gave the pattern no solution, so nothing was
        /// described; the bare form answers with the referrers' triples instead. A store's answer may hold
        /// more than the subject, so <c>Model.GetResource&lt;T&gt;</c> returns only the resource whose URI is
        /// the one asked for, on every store.
        /// </para>
        /// </remarks>
        /// <param name="modelUri">The graph to be queried.</param>
        /// <param name="subjectUri">The subject to be described.</param>
        /// <returns>An instance of <c>ISparqlQuery</c></returns>
        public virtual ISparqlQuery GetDescribeQuery(Uri modelUri, Uri subjectUri)
        {
            ISparqlQuery query = new SparqlQuery("DESCRIBE @subject FROM @model");
            query.Bind("@model", modelUri);
            query.Bind("@subject", subjectUri);

            return query;
        }

        /// <summary>
        /// Parses a serialized graph in the given format into <paramref name="graph"/>.
        /// </summary>
        /// <remarks>
        /// Lives here rather than in each backend for the same reason as
        /// <see cref="GroupByTargetGraph"/>: it was written out once per store, and the copies drifted.
        /// GraphDB's had no <see cref="RdfSerializationFormat.Trig"/> case, so a TriG document read
        /// through <c>Read(string)</c> or <c>Read(Stream)</c> fell to the RDF/XML arm -- it did not
        /// route the triples wrongly, it failed to parse them at all, on one backend only. That is the
        /// hardest version of this bug to notice, and a fourth copy would have been a fourth chance to
        /// reintroduce it. A new backend gets the behaviour rather than a fourth copy.
        ///
        /// A JSON-LD document is read without fetching anything: a remote context it names is refused, naming the
        /// URL, with a <see cref="NotSupportedException"/> (ADR-0060).
        ///
        /// The quad formats (NQuads, TriG, JSON-LD) can name graphs of their own. They are loaded
        /// through a <see cref="GraphHandler"/>, which funnels every quad into <paramref name="graph"/>
        /// regardless of the name it carried. Callers that must preserve those names read through
        /// <see cref="GroupByTargetGraph"/> instead.
        ///
        /// Public, as each store's own copy was: <c>FusekiStore.TryParse(...)</c> and the like still
        /// resolve here, so moving it did not break callers outside the assembly.
        /// </remarks>
        /// <param name="reader">The text reader to read from.</param>
        /// <param name="graph">The graph to store the read triples.</param>
        /// <param name="format">RDF format to be read.</param>
        /// <exception cref="NotSupportedException">The document uses the RDF-star syntax (ADR-0055).</exception>
        public static void TryParse(TextReader reader, IGraph graph, RdfSerializationFormat format)
        {
            switch (format)
            {
                case RdfSerializationFormat.N3:
                    new Notation3Parser().Load(graph, reader); break;

                case RdfSerializationFormat.NTriples:
                    new NTriplesParser().Load(graph, reader); break;

                case RdfSerializationFormat.NQuads:
                    new NQuadsParser().Load(new GraphHandler(graph), reader); break;

                case RdfSerializationFormat.Trig:
                    new TriGParser().Load(new GraphHandler(graph), reader); break;

                case RdfSerializationFormat.Turtle:
                    new TurtleParser().Load(graph, reader); break;

                case RdfSerializationFormat.Json:
                    new RdfJsonParser().Load(graph, reader); break;

                // Never with dotNetRDF's default loader, which fetches every remote context the document names
                // (#95). A context the caller trusts is supplied through JsonLdReadOptions (ADR-0060).
                case RdfSerializationFormat.JsonLd:
                    new JsonLdContextLoader().Parse(reader, new GraphHandler(graph)); break;

                case RdfSerializationFormat.RdfXml:
                default:
                    new RdfXmlParser().Load(graph, reader); break;
            }

            RequireNoRdfStar(graph);
        }

        /// <summary>
        /// Refuses a parsed document that holds a triple as the subject or object of another.
        /// </summary>
        /// <remarks>
        /// dotNetRDF reads <c>&lt;&lt; s p o &gt;&gt;</c> and <c>{| p o |}</c> as the RDF-star draft of 2021 meant
        /// them: the triple itself is the subject. RDF 1.2 gives the same text another meaning, a reifier, so the
        /// graph read here is not the one the document states. Passed on, one annotation block of two facts reached
        /// Fuseki 6 as two unrelated reifiers, and the in-memory store gave the annotation to the resource whose
        /// row came before it (ADR-0055).
        /// </remarks>
        /// <param name="graph">The graph a document was parsed into.</param>
        /// <exception cref="NotSupportedException">The document uses that syntax.</exception>
        private static void RequireNoRdfStar(IGraph graph)
        {
            Triple found = graph.Triples.FirstOrDefault(HoldsTripleTerm);

            if (found != null)
            {
                throw new NotSupportedException(
                    $"The document states something about the triple {found.Nodes.OfType<ITripleNode>().First().Triple}, with the " +
                    "syntax << s p o >> or {| p o |}. Trinity does not read it: RDF 1.2 and the older RDF-star draft give it " +
                    "different meanings. Nothing was stored.");
            }
        }

        /// <summary>
        /// Refuses a query that uses the punctuation RDF 1.2 adds to SPARQL.
        /// </summary>
        /// <remarks>
        /// For a store that has no triple terms and would not say so. The in-memory store and GraphDB read
        /// <c>&lt;&lt; s p o &gt;&gt;</c> or <c>{| p o |}</c> as the RDF-star draft of 2021 meant them, and stored a
        /// triple as the subject of another. Virtuoso rejects the text, but an update that failed so returned as if
        /// it had been applied (#50, ADR-0055).
        /// </remarks>
        /// <param name="query">The query to be executed.</param>
        /// <exception cref="NotSupportedException">The query uses that punctuation.</exception>
        protected static void RequireNoTripleTermSyntax(ISparqlQuery query)
        {
            RequireNoTripleTermSyntax((query as SparqlQuery)?.Preprocessor, "query");
        }

        /// <summary>
        /// Refuses an update that uses the punctuation RDF 1.2 adds to SPARQL, for the reasons
        /// <see cref="RequireNoTripleTermSyntax(ISparqlQuery)"/> gives.
        /// </summary>
        /// <param name="update">The update to be executed.</param>
        /// <exception cref="NotSupportedException">The update uses that punctuation.</exception>
        protected static void RequireNoTripleTermSyntax(ISparqlUpdate update)
        {
            RequireNoTripleTermSyntax((update as SparqlUpdate)?.Preprocessor, "update");
        }

        private static void RequireNoTripleTermSyntax(SparqlPreprocessor preprocessor, string what)
        {
            if (preprocessor?.UsesTripleTerms == true)
            {
                throw new NotSupportedException(
                    $"The {what} uses the RDF 1.2 syntax for triple terms, reifiers or annotations (<<( )>>, << >>, ~ or " +
                    "{| |}), which this store does not support. It was not sent. Use Fuseki 6 or Oxigraph for RDF 1.2 data.");
            }
        }

        /// <summary>
        /// The loader used to fetch graphs named by an http(s) URL.
        /// </summary>
        /// <remarks>
        /// One instance for the process, and that is the point. <see cref="Loader"/> replaced the
        /// static <c>UriLoader</c> dotNetRDF has deprecated, but it is an <i>instance</i> type that
        /// owns an <see cref="System.Net.Http.HttpClient"/> -- so constructing one per call, which
        /// is the obvious way to translate the old static call, would open a fresh connection pool
        /// every time and exhaust sockets under load. Sharing one is what HttpClient is designed
        /// for.
        /// </remarks>
        private static readonly Loader RemoteLoader = new Loader();

        /// <summary>
        /// Loads the graph published at an http(s) URL into <paramref name="graph"/>.
        /// </summary>
        /// <remarks>
        /// Shared for the same reason as <see cref="TryParse"/> and
        /// <see cref="GroupByTargetGraph"/>: this was one identical line in five backends, and the
        /// socket-lifetime question above has one right answer that none of them should have to
        /// rediscover.
        /// </remarks>
        /// <param name="graph">The graph to load into.</param>
        /// <param name="url">URL of the document to fetch.</param>
        protected static void LoadGraphFromUrl(IGraph graph, Uri url)
        {
            RemoteLoader.LoadGraph(graph, url);

            RequireNoRdfStar(graph);
        }

        /// <summary>
        /// Reads a file in the given format into <paramref name="graph"/>.
        /// </summary>
        /// <remarks>
        /// The format decides, not the file's extension. Four stores read files through dotNetRDF's
        /// <c>LoadFromFile</c>, which ignored the format they were given and chose a parser by extension, or guessed
        /// one from the text. It read JSON-LD with dotNetRDF's own parser, which fetches every remote context a
        /// document names, so a JSON-LD upload saved to disk was read with requests the document chose (#95). Read
        /// through <see cref="TryParse"/>, a file is parsed as a string or a stream is (ADR-0060).
        ///
        /// Two things <c>LoadFromFile</c> did are kept. A relative IRI resolves against the file, because the graph
        /// gets the file's URI as its base IRI when it has none. And a file is decompressed when the format given is
        /// a zipped one or its name ends in <c>.gz</c>, as dotNetRDF's loader decided by the name. The format still
        /// decides the syntax; the name decides only whether the bytes are gzipped. N-Triples and RDF/JSON have no
        /// zipped format, so for them the name is the only sign. Where the two differ, a TriG file cannot hold a
        /// relative IRI here, because dotNetRDF's TriG parser does not take the base IRI when it reads into a single
        /// graph. The stores read TriG files through their own branch, which keeps the graph names.
        /// </remarks>
        /// <param name="graph">The graph to read into.</param>
        /// <param name="path">The full path of the file.</param>
        /// <param name="format">The format of the file.</param>
        protected static void LoadGraphFromFile(IGraph graph, string path, RdfSerializationFormat format)
        {
            path = Path.GetFullPath(path);

            if (graph.BaseUri == null)
            {
                // As a file: IRI. A path alone is a Uri spelled as the path, which is no IRI.
                graph.BaseUri = new Uri(new Uri(path).AbsoluteUri);
            }

            RdfSerializationFormat plain = GetUnzippedFormat(format);

            bool zipped = plain != format || path.EndsWith(".gz", StringComparison.OrdinalIgnoreCase);

            using (Stream file = File.OpenRead(path))
            using (Stream content = zipped ? new GZipStream(file, CompressionMode.Decompress) : file)
            using (var reader = new StreamReader(content, Encoding.UTF8, true))
            {
                TryParse(reader, graph, plain);
            }
        }

        #endregion
    }
}
