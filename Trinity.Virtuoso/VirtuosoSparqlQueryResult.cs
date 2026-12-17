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

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Data;
using OpenLink.Data.Virtuoso;
using System.Globalization;
using System.Diagnostics;

namespace Semiodesk.Trinity.Store.Virtuoso
{
    /// <summary>
    /// The results returned from a SPARQL query.
    /// </summary>
    internal class VirtuosoSparqlQueryResult : ISparqlQueryResult
    {
        #region Members

        private readonly VirtuosoStore _store;

        private readonly IModel _model;

        private readonly ISparqlQuery _query;

        private readonly ITransaction _transaction;

        private bool _isOrdered
        {
            get { return !string.IsNullOrEmpty(_query.GetRootOrderByClause()); }
        }

        #endregion

        #region Constructors

        /// <summary>
        /// Internal constructor which parses the results returned from a given query.
        /// </summary>
        /// <param name="query">The executed query.</param>
        /// <param name="store"></param>
        /// <param name="transaction"></param>
        /// <param name="model"></param>
        internal VirtuosoSparqlQueryResult(IModel model, ISparqlQuery query, VirtuosoStore store, ITransaction transaction=null)
        {
            _store = store;
            _transaction = transaction;
            _query = query;
            _model = model;
        }

        #endregion

        #region Methods

        private static readonly UriRef XsdDate = new UriRef("http://www.w3.org/2001/XMLSchema#date");

        private static readonly UriRef XsdDateTime = new UriRef("http://www.w3.org/2001/XMLSchema#dateTime");

        private static readonly UriRef XsdTime = new UriRef("http://www.w3.org/2001/XMLSchema#time");

        /// <summary>
        /// Takes a data value from the _queryResults datatable and returns a marshalled data object.
        /// </summary>
        /// <param name="cellValue">A cell value from a Virtuoso results datatable.</param>
        /// <returns>A reference to the marshalled data object.</returns>
        /// <remarks>
        /// Static and internal so the branches can be tested with constructed provider values: no query
        /// reaches some of them on a 7.2 server, and a branch nothing reaches is one nobody notices
        /// breaking. Never returns a provider type, which a caller written against another store cannot
        /// know (ADR-0053).
        /// </remarks>
        internal static object ParseCellValue(object cellValue)
        {
            if (cellValue is SqlExtendedString extendedString)
            {
                if (extendedString.IsString())
                {
                    return extendedString.ToString();
                }

                // Every other extended string is an identifier: a blank node, or an IRI, stored or
                // computed. A computed one such as DATATYPE(?o) carries a StrType of 65, matching neither
                // IRI nor BNODE (measured on 7.2), so testing StrType == IRI let it through as an OpenLink
                // SqlExtendedString. NOTE: a UriRef, for equality that respects the fragment.
                return new UriRef(extendedString.ToString(), extendedString.IsBlankId());
            }
            else if (cellValue is SqlRdfBox box)
            {
                // The language is checked before the datatype, matching the core read path: under RDF 1.1
                // a language-tagged literal also carries rdf:langString, so a datatype-first test can
                // misread one as a plain typed literal. Virtuoso happens to leave StrType null for tagged
                // literals, which is why the old datatype-first order worked - but it was the inverse of
                // the documented rule and would break the moment that changed (ADR-0048).
                if (!string.IsNullOrEmpty(box.StrLang))
                {
                    return new LangString(box.Value.ToString(), box.StrLang);
                }
                else if (box.StrType != null)
                {
                    try
                    {
                        // NOTE: We create an UriRef for correct equality comparision with fragment identifiers.
                        return XsdTypeMapper.DeserializeString(box.Value.ToString(), new UriRef(box.StrType));
                    }
                    catch (KeyNotFoundException)
                    {
                        // The given data type is not known by the XsdTypeMapper.
                        return box.Value.ToString();
                    }
                }
                else if(box.Value != null)
                {
                    return box.Value.ToString();
                }
            }
            else if (cellValue is int)
            {
                // TODO: We need a different approach to store and read booleans.
                return cellValue;
            }
            else if (cellValue is VirtuosoDateTime dt)
            {
                // Virtuoso hands an xsd:date back as a VirtuosoDateTime with Kind=Unspecified, and every
                // xsd:dateTime it was seen to return as a plain UTC DateTime (measured on 7.2). Converting
                // it with ToUniversalTime() read the date as local midnight, so it came back shifted by the
                // client's UTC offset. Its lexical form goes to the core instead, which decides the type,
                // so every store reads a date and a dateTime alike: a date has no time part.
                string lexical = dt.ToXSD_String();

                return XsdTypeMapper.DeserializeString(lexical, lexical.IndexOf('T') < 0 ? XsdDate : XsdDateTime);
            }
            else if (cellValue is VirtuosoTimeSpan time)
            {
                // An xsd:time. The other stores bind it as its lexical string - no CLR type maps it yet
                // (#83) - and this one handed out the provider type, which made any resource holding one
                // unreadable: the commit snapshot found no serializer for it.
                return XsdTypeMapper.DeserializeString(GetLexicalForm(time), XsdTime);
            }
            else if (cellValue is VirtuosoDateTimeOffset dto)
            {
                return dto.Value.UtcDateTime.ToUniversalTime();
            }
            
            return cellValue;
        }

        /// <summary>
        /// The lexical form of an <c>xsd:time</c>, as close to the stored one as the provider allows.
        /// </summary>
        /// <remarks>
        /// Neither of the provider's two forms is it (measured on 7.2). <c>ToString()</c> pads a fraction to
        /// seven digits and drops the zone. <c>ToXSD_String()</c> always writes milliseconds and a zone, and
        /// its zone is <c>Z</c> both for a time stored with <c>Z</c> and for one stored with none. So an
        /// offset is taken from it, and a <c>Z</c> is not: a time stored with <c>Z</c> reads without it.
        /// </remarks>
        private static string GetLexicalForm(VirtuosoTimeSpan time)
        {
            string lexical = time.ToString();

            if (lexical.IndexOf('.') >= 0)
            {
                lexical = lexical.TrimEnd('0').TrimEnd('.');
            }

            string xsd = time.ToXSD_String();
            int offset = xsd.LastIndexOfAny(new[] { '+', '-' });

            return offset > 0 ? lexical + xsd.Substring(offset) : lexical;
        }

        /// <summary>
        /// Generates BindingSet object from the data in _queryResults.
        /// </summary>
        /// <returns>An enumeration of BindingSet objects.</returns>
        private IEnumerable<BindingSet> GenerateBindings(DataTable queryResults)
        {
            foreach (DataRow row in queryResults.Rows)
            {
                BindingSet binding = new BindingSet();

                foreach (DataColumn column in queryResults.Columns)
                {
                    // Virtuoso reports an unbound variable as DBNull. The other stores leave it out of the
                    // binding, so a caller reading one with TryGetValue got a DBNull it took for a value.
                    if (row[column] is DBNull)
                    {
                        continue;
                    }

                    binding[column.Caption] = ParseCellValue(row[column]);
                }

                yield return binding;
            }
        }

        /// <summary>
        /// Tries to marshall the data in the _queryResults variable as Resource objects.
        /// </summary>
        /// <typeparam name="T">The Resource type.</typeparam>
        /// <returns>An enumeration of marshalled objects of the given type.</returns>
        private IEnumerable<Resource> GenerateResources(Type type, DataTable queryResults)
        {
            List<Resource> result = new List<Resource>();

            // What result holds, for the membership test. Asking the list scanned it once per resource,
            // which made reading n resources O(n²).
            HashSet<Resource> emitted = new HashSet<Resource>();

            if (0 < queryResults.Columns.Count)
            {
                // A list of global scope variables without the ?. Used to access the
                // subject, predicate and object variable in statement providing queries.
                string[] vars = _query.GetGlobalScopeVariableNames();

                bool providesStatements = _query.ProvidesStatements();

                // A dictionary mapping URIs to the generated resource objects.
                Dictionary<string, Resource> cache = new Dictionary<string, Resource>();

                Dictionary<string, Resource> types = FindResourceTypes(type,
                    queryResults,
                    queryResults.Columns[0].ColumnName,
                    queryResults.Columns[1].ColumnName,
                    queryResults.Columns[2].ColumnName,
                    _query.IsInferenceEnabled);

                foreach (KeyValuePair<string, Resource> resourceType in types)
                {
                    cache.Add(resourceType.Key, resourceType.Value);
                }

                // A handle to the currently built resource which may spare the lookup in the dictionary.
                Resource currentResource = null;

                foreach (DataRow row in queryResults.Rows)
                {
                    bool subjectBlank = false;
                    bool objectBlank = false;

                    if (row[0] is SqlExtendedString x)
                    {
                        subjectBlank = x.IsBlankId();
                    }

                    if (row[2] is SqlExtendedString y)
                    {
                        objectBlank = y.IsBlankId();
                    }

                    // Note: We create an UriRef for correct equality comparision with fragment identifiers.
                    UriRef s, predUri;
                    Property p;
                    object o;

                    if (_query.QueryType == SparqlQueryType.Describe ||
                        _query.QueryType == SparqlQueryType.Construct)
                    {
                        s = new UriRef(row[0].ToString(), subjectBlank);
                        predUri = new UriRef(row[1].ToString());
                        o = ParseCellValue(row[2]);
                    }
                    else if (_query.QueryType == SparqlQueryType.Select && providesStatements)
                    {
                        s = new UriRef(row[vars[0]].ToString(), subjectBlank);
                        predUri = new UriRef(row[vars[1]].ToString());
                        o = ParseCellValue(row[vars[2]]);
                    }
                    else
                    {
                        break;
                    }

                    p = OntologyDiscovery.GetProperty(predUri);

                    if (currentResource != null && currentResource.Uri.OriginalString == s.OriginalString)
                    {
                        // We already have the handle to the resource which the property should be added to.
                    }
                    else if (cache.ContainsKey(s.OriginalString))
                    {
                        currentResource = cache[s.OriginalString];

                        // In this case we may have encountered a resource which was 
                        // added to the cache by the object value handler below.
                        if (emitted.Add(currentResource))
                        {
                            result.Add(currentResource);
                        }
                    }
                    else
                    {
                        try
                        {
                            currentResource = (Resource) Activator.CreateInstance(type, s);
                            currentResource.IsNew = false;
                            currentResource.IsSynchronized = true;
                            currentResource.SetModel(_model);

                            cache.Add(s.OriginalString, currentResource);

                            emitted.Add(currentResource);
                            result.Add(currentResource);
                        }
                        catch
                        {
#if DEBUG
                            Debug.WriteLine("[SparqlQueryResult] Info: Could not create resource " + s.OriginalString);
#endif

                            continue;
                        }
                    }

                    if (currentResource == null)
                    {
                        continue;
                    }

                    if (o is UriRef)
                    {
                        UriRef uri = o as UriRef;

                        if (cache.ContainsKey(uri.OriginalString))
                        {
                            currentResource.AddPropertyToMapping(p, cache[uri.OriginalString], true);
                            currentResource.IsNew = false;
                            currentResource.IsSynchronized = false;
                            currentResource.SetModel(_model);
                        }
                        else
                        {
                            Resource r = new Resource(uri)
                            {
                                IsNew = false
                            };

                            cache.Add(uri.OriginalString, r);

                            currentResource.AddPropertyToMapping(p, r, true);
                            currentResource.IsNew = false;
                            currentResource.IsSynchronized = false;
                            currentResource.SetModel(_model);
                        }
                    }
                    else
                    {
                        currentResource.AddPropertyToMapping(p, o, true);
                    }
                }
            }

            foreach (var r in result)
            {
                yield return r;
            }
        }

        /// <summary>
        /// This method gets the RDF classes from the query result 
        /// and tries to match it to a C# class.
        /// </summary>
        /// <typeparam name="T"></typeparam>
        /// <param name="subjectColumn"></param>
        /// <param name="preducateColumn"></param>
        /// <param name="objectColumn"></param>
        /// <param name="queryResults"></param>
        /// <param name="inferencingEnabled"></param>
        /// <returns></returns>
        private Dictionary<string, Resource> FindResourceTypes(Type type, DataTable queryResults, string subjectColumn, string preducateColumn, string objectColumn, bool inferencingEnabled = false)
        {
            Dictionary<string, Resource> result = new Dictionary<string, Resource>();
            Dictionary<string, List<Class>> types = new Dictionary<string, List<Class>>();
            HashSet<string> blankNodes = new HashSet<string>();
            string s, p, o;

            // Collect all types for every resource in the types dictionary.
            // I was going to use _queryResults.Select(), but that doesn't work with Virtuoso.
            foreach (DataRow row in queryResults.Rows)
            {
                s = row[subjectColumn].ToString();
                p = row[preducateColumn].ToString();

                if (p == "http://www.w3.org/1999/02/22-rdf-syntax-ns#type")
                {
                    o = row[objectColumn].ToString();

                    if (!types.ContainsKey(s))
                    {
                        types.Add(s, new List<Class>());

                        // Virtuoso spells a blank node nodeID://b10000, so only the cell can tell it from
                        // an IRI.
                        if (row[subjectColumn] is SqlExtendedString cell && cell.IsBlankId())
                        {
                            blankNodes.Add(s);
                        }
                    }

                    if (OntologyDiscovery.Classes.ContainsKey(o))
                    {
                        types[s].Add(OntologyDiscovery.Classes[o]);
                    }
                    else
                    {
                        types[s].Add(new Class(new Uri(o)));
                    }
                }
            }

            // Iterate over all types and find the right class and instatiate it.
            foreach (string subject in types.Keys)
            {
                IList<Type> classType = MappingDiscovery.GetMatchingTypes(types[subject], type, inferencingEnabled);

                if (classType.Count > 0)
                {
                    #if DEBUG
                    if (classType.Count > 1)
                    {
                        string msg = "Info: There is more that one assignable type for <{0}>. It was initialized using the first.";
                        Debug.WriteLine(string.Format(msg, subject));
                    }
                    #endif

                    Resource resource = (Resource)Activator.CreateInstance(classType[0], new UriRef(subject, blankNodes.Contains(subject)));
                    resource.SetModel(_model);
                    resource.IsNew = false;

                    result[subject] = resource;
                }
                #if DEBUG
                else if (type != typeof(Resource))
                {
                    string msg = "Info: No assignable type found for <{0}>.";

                    if (inferencingEnabled)
                    {
                        msg += " Try disabling inference.";
                    }

                    Debug.WriteLine(string.Format(msg, subject));  
                }
                #endif
            }

            return result;
        }

        /// <summary>
        /// Returns the bool value from ASK query forms.
        /// </summary>
        /// <returns>True on success, False otherwise.</returns>
        public bool GetAnwser()
        {
            using (DataTable queryResults = _store.ExecuteQuery(_store.CreateQuery(_query), _transaction))
            {

                if (queryResults.Rows.Count > 0)
                {
                    return ((int) queryResults.Rows[0][0] != 0);
                }
                else
                {
                    return false;
                }
            }
        }

        public int Count()
        {
            string countQuery = SparqlSerializer.SerializeCount(_model, _query);

            SparqlQuery query = new SparqlQuery(countQuery)
            {
                IsInferenceEnabled = _query.IsInferenceEnabled
            };

            string q = _store.CreateQuery(query);

            foreach (BindingSet b in GenerateBindings(_store.ExecuteQuery(q)))
            {
                return (int)b["count"];
            }

            return -1;
        }

        public IEnumerable<Resource> GetResources(int offset = -1, int limit = -1)
        {
            return GetResources<Resource>(offset, limit);
        }

        public IEnumerable<T> GetResources<T>(int offset = -1, int limit = -1) where T : Resource
        {
            if (!_query.ProvidesStatements())
            {
                throw new ArgumentException("Error: The given SELECT query cannot be resolved into statements.");
            }

            if (!_query.IsInferenceEnabled)
            {
                String queryString = SparqlSerializer.SerializeOffsetLimit(_model, _query, offset, limit);

                SparqlQuery query = new SparqlQuery(queryString);

                using (DataTable queryResults = _store.ExecuteQuery(_store.CreateQuery(query), _transaction))
                {
                   
                  return GenerateResources(typeof(T), queryResults).Where(x => typeof(T).IsAssignableFrom(x.GetType())).Select(x => x as T);
                    
                }
            }
            else
            {
                return GetResourcesWithInferencing<T>(offset, limit);
            }
        }

        private IEnumerable<T> GetResourcesWithInferencing<T>(int offset = -1, int limit = -1) where T : Resource
        {
            // TODO: Make resources which are returned from a inferenced query read-only in order to improve query performance.

            // NOTE: When inferencing is enabled, we are unable to determine which triples were inferred and
            // which not. Therefore we need to issue a query to get the URIs of all the resources the original
            // query would return and issue another query to describe those resources withoud inference.
            List<UriRef> uris = FetchUris(offset, limit).ToList();

            if (!uris.Count.Equals(0))
            {
                StringBuilder queryBuilder = new StringBuilder();

                foreach (Uri uri in uris)
                {
                    queryBuilder.Append(SparqlSerializer.SerializeUri(uri));
                }

                SparqlQuery query = new SparqlQuery(string.Format("DESCRIBE {0}", queryBuilder.ToString()));

                ISparqlQueryResult queryResult = _model.ExecuteQuery(query);

                if (_isOrdered)
                {
                    foreach (T t in queryResult.GetResources<T>().OrderBy(o => uris.IndexOf(o.Uri)))
                    {
                        yield return t;
                    }
                }
                else
                {
                    foreach (T t in queryResult.GetResources<T>())
                    {
                        yield return t;
                    }
                }
            }
        }

        /// <summary>
        /// Returns marshalled Resource objects returned from DESCRIBE, CONSTRUCT 
        /// or interpretable SELECT query forms.
        /// </summary>
        /// <returns>An enumeration of Resource objects.</returns>
        public IEnumerable<Resource> GetResources()
        {
            return GetResources<Resource>();
        }

        public IEnumerable<Resource> GetResources(Type type)
        {
            if (_query.ProvidesStatements())
            {
                using (DataTable queryResults = _store.ExecuteQuery(_store.CreateQuery(_query), _transaction))
                {
                    return GenerateResources(type, queryResults);
                }
            }
            else
            {
                throw new ArgumentException("The given query cannot be resolved into statements.");
            }
        }

        /// <summary>
        /// Returns marshalled instances of the given Resource type which were 
        /// returned from DESCRIBE, CONSTRUCT or interpretable SELECT query forms.
        /// </summary>
        /// <typeparam name="T">The Resource type object.</typeparam>
        /// <returns>An enumeration of instances of the given type.</returns>
        public IEnumerable<T> GetResources<T>() where T : Resource
        {
            if (_query.ProvidesStatements())
            {
                using (DataTable queryResults = _store.ExecuteQuery(_store.CreateQuery(_query), _transaction))
                {
                    return GenerateResources(typeof(T), queryResults).Where(x => typeof(T).IsAssignableFrom(x.GetType())).Select(x => x as T);
                }
            }
            else
            {
                throw new ArgumentException("Error: The given SELECT query cannot be resolved into statements.");
            }
        }

        /// <summary>
        /// Returns a set of bound values (bindings) returned from SELECT query forms.
        /// </summary>
        /// <returns>An enumeration of bound solution variables (BindingSet).</returns>
        public IEnumerable<BindingSet> GetBindings()
        {
            string queryString = "";
            try
            {
                queryString = _store.CreateQuery(_query);
                using (DataTable queryResults = _store.ExecuteQuery(queryString, _transaction))
                {
                    return GenerateBindings(queryResults);
                }
            }
            
            catch (Exception e)
            {
                #if DEBUG
                Debug.WriteLine(e);
                #endif
                throw new InvalidQueryException("The current query led to an error in Virtuoso. See inner exception for more details.", e, queryString);
            }
        }

        /// <remarks>
        /// It is important to return UriRefs for correct equality comparision of URIs with fragment identifiers.
        /// </remarks>
        IEnumerable<UriRef> FetchUris(int offset, int limit)
        {
            String queryString = SparqlSerializer.SerializeFetchUris(_model, _query, offset, limit);

            SparqlQuery query = new SparqlQuery(queryString) { IsInferenceEnabled = _query.IsInferenceEnabled };

            using (DataTable queryResults = _store.ExecuteQuery(_store.CreateQuery(query), _transaction))
            {
                IEnumerable<BindingSet> bindings = GenerateBindings(queryResults);

                UriRef previousUri = null;

                foreach (BindingSet binding in bindings)
                {
                    // An unbound variable is absent from the binding (ADR-0053), so the indexer would throw.
                    if (!binding.TryGetValue(_query.GetGlobalScopeVariableNames()[0], out object value)) continue;

                    UriRef currentUri = value as UriRef;

                    if (currentUri == null) continue;

                    if (!currentUri.Equals(previousUri))
                    {
                        yield return currentUri;
                    }

                    previousUri = currentUri;
                }
            }
        }

        #endregion

        #region IDisposable

        public void Dispose()
        {
        }

        #endregion
    }

    internal static class SqlExtendedStringExtensions
    {
        public static bool IsString(this SqlExtendedString extendedString)
        {
            return extendedString.IriType == SqlExtendedStringType.IRI && extendedString.StrType == SqlExtendedStringType.BNODE;
        }

        public static bool IsBlankId(this SqlExtendedString extendedString)
        {
            return extendedString.IriType == SqlExtendedStringType.BNODE;
        }
    }  
}
