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
using System.Globalization;
using System.ComponentModel;
using System.Diagnostics;
using System.Reflection;
using System.Linq;
using System.Collections;
using Newtonsoft.Json;
using System.Runtime.Serialization;

namespace Semiodesk.Trinity
{
    /// <summary>
    /// This class repesents a RDF resource.
    /// </summary>
    /// <remarks>
    /// Three behaviours regularly surprise newcomers:
    ///
    /// <b>Resources are open.</b> A mapped subclass does not constrain what a resource may carry: it can
    /// be annotated with arbitrary predicates at runtime, and <see cref="ListValues(bool)"/> returns the
    /// unmapped ones alongside the mapped ones. There is no closed schema.
    ///
    /// <b>Linked resources load lazily, always.</b> Reading a property that references other resources
    /// fetches them on access; this cannot be turned off. A link whose target does not exist in the store
    /// still materializes as an instance — see <see cref="IsUnresolved"/>.
    ///
    /// <b>Identity is fragment-aware.</b> <see cref="Uri"/> is a <see cref="UriRef"/>, because .NET's
    /// <see cref="System.Uri.Equals"/> ignores fragments and would treat two distinct RDF resources as
    /// the same one.
    ///
    /// Persisting is <see cref="Commit"/>, which writes only what changed and does not cascade.
    /// </remarks>
    public class Resource : IResource
    {
        #region Members

        /// <summary>
        /// The cache for the associated resources, needed to support lazy loading for mapping.
        /// </summary>
        internal ResourceCache ResourceCache;

        /// <summary>
        /// This dictionary contains the properties and the associated values.
        /// </summary>
        private Dictionary<Property, HashSet<object>> _properties;

        /// <summary>
        /// All mappings as discovered by InitialisePropertyMapping.
        /// </summary>
        private Dictionary<string, IPropertyMapping> _mappings;

        /// <summary>
        /// Handle to the model.
        /// </summary>
        private IModel _model;

        /// <summary>
        /// Public accessor to the model.
        /// </summary>
        public IModel Model
        {
            get
            {
                return _model;
            }
            set
            {
                _model = value;

                ResourceCache.Model = value;
            }
        }

        /// <summary>
        /// The uri which represents the resource.
        /// </summary>
        public UriRef Uri { get; set; }

        /// <summary>
        /// New resource which have never been committed need to be treated differently.
        /// </summary>
        [JsonIgnore]
        public bool IsNew { get; set; }

        /// <summary>
        /// Indicates if the resources has been disposed.
        /// </summary>
        [JsonIgnore]
        public bool IsDisposed { get; set; }

        /// <summary>
        /// True if this resource was reached by following a link whose target does not exist in the
        /// backing store — a dangling reference.
        /// </summary>
        /// <remarks>
        /// Committing a resource that references an uncommitted one persists the link but no triples for
        /// the target. Loading it back yields an empty instance, which is otherwise indistinguishable
        /// from a resource that genuinely exists and happens to have no properties. This flag is the
        /// difference, and it is set only where such an instance is fabricated.
        /// </remarks>
        [Browsable(false), JsonIgnore, IgnoreDataMember]
        public bool IsUnresolved { get; internal set; }

        /// <summary>
        /// True if loading a mapped property failed partway, so one of this resource's collections may
        /// hold fewer values than the store does.
        /// </summary>
        /// <remarks>
        /// A mapped collection is loaded in batches (ADR-0046), so a store failure mid-read leaves the
        /// earlier batches in the collection and the rest missing. The exception propagates to the
        /// caller, and the load is recoverable — reading the property again re-queries what is missing
        /// — but a caller that catches the exception and carries on would otherwise see a silently
        /// short collection. Check this before trusting one whose load threw.
        /// </remarks>
        [Browsable(false), JsonIgnore, IgnoreDataMember]
        public bool IsPartiallyLoaded => ResourceCache != null && ResourceCache.IsPartiallyLoaded;

        /// <summary>
        /// True if the properties of the resources has been committed to the model.
        /// </summary>
        /// <remarks>
        /// Setting this to <c>true</c> declares that the resource now matches the backing store, so it
        /// is also the point at which the persisted state is snapshotted. <see cref="Commit"/> diffs
        /// against that snapshot to write only what actually changed — see <see cref="PersistedValues"/>.
        /// </remarks>
        [Browsable(false), JsonIgnore, IgnoreDataMember]
        public bool IsSynchronized
        {
            get { return _isSynchronized; }
            set
            {
                _isSynchronized = value;

                if (value)
                {
                    CapturePersistedValues();
                }
            }
        }

        private bool _isSynchronized;

        /// <summary>
        /// The property/value pairs known to exist in the backing store, serialized as SPARQL
        /// <c>predicate object</c> fragments. Captured whenever <see cref="IsSynchronized"/> becomes
        /// true — that is, on materialization from a model and after a successful commit.
        /// </summary>
        /// <remarks>
        /// Null until the resource has been synchronized at least once. A null snapshot means no delta
        /// can be computed and the writer must fall back to replacing the whole resource.
        /// </remarks>
        internal HashSet<HeldValue> PersistedValues { get; private set; }

        /// <summary>
        /// The literals the store spells differently from Trinity, or <c>null</c> if there are none.
        /// </summary>
        internal StoredTerms StoredTerms { get; private set; }

        /// <summary>
        /// The values read since the last snapshot whose terms are what Trinity writes for them, or <c>null</c>
        /// as long as there is nothing in <see cref="StoredTerms"/>.
        /// </summary>
        /// <remarks>
        /// Needed only for a value the store holds twice, as <c>"7"^^xsd:int</c> and as
        /// <c>"7"^^xsd:integer</c>, in either order. A resource Trinity wrote has no such value, and noting each
        /// of its values all the same made reading measurably slower.
        /// </remarks>
        private List<Tuple<Property, object>> _ownTerms;

        /// <summary>
        /// Indicates whether this resource holds values that differ from what is known to be in the
        /// backing store — that is, whether committing it would write anything.
        /// </summary>
        /// <remarks>
        /// This is per-resource only. A resource can report no unsaved changes while a resource it links
        /// to is dirty, because <see cref="Commit"/> does not cascade; determining that for a whole object
        /// graph needs a traversal with a cycle guard.
        /// </remarks>
        /// <returns>True if a commit would write something.</returns>
        public bool HasUnsavedChanges()
        {
            // Never synchronized, so nothing is known to be persisted and everything counts as unsaved.
            if (PersistedValues == null)
            {
                return true;
            }

            if (!SparqlSerializer.TrySerializeResourceDelta(this, false, out var deleted, out var inserted))
            {
                return true;
            }

            return deleted.Count > 0 || inserted.Count > 0;
        }

        /// <summary>
        /// Snapshots the current values as the state believed to be in the backing store.
        /// </summary>
        private void CapturePersistedValues()
        {
            if (_ownTerms != null)
            {
                foreach (var own in _ownTerms.Where(v => v.Item2 != null))
                {
                    StoredTerms.AddOwn(new HeldValue(own.Item1, own.Item2));
                }
            }

            _ownTerms = null;

            // Unmapped properties are included: they are part of the resource in the store, and
            // leaving them out would make them look like additions on the next commit.
            PersistedValues = SparqlSerializer.SerializeValueSet(this, false);
        }

        /// <summary>
        /// Indicates this resource is read-only.
        /// </summary>
        [JsonIgnore]
        public virtual bool IsReadOnly { get; internal set; }

        /// <summary>
        /// This method provides a mechanism to change writability in subclasses.
        /// </summary>
        /// <param name="value"></param>
        protected virtual void SetIsReadOnly(bool value) { IsReadOnly = value; }

        #endregion

        #region Constructors

        /// <summary>
        /// Private since a Resource cannot be created without a URI.
        /// </summary>
        private Resource()
        {
        }

        /// <summary>
        /// Create a new resource with a given Uri.
        /// </summary>
        /// <param name="uri"></param>
        public Resource(UriRef uri)
        {
            Initialize(uri);
        }

        /// <summary>
        /// Create a new resource with a given Uri.
        /// </summary>
        /// <param name="uri"></param>
        public Resource(Uri uri)
        {
            Initialize(uri.ToUriRef());
        }

        /// <summary>
        /// Create a new resource with a given string. Throws an exception if string is Uri compatible.
        /// </summary>
        /// <param name="uriString">The string converted to a Uri. Throws an exception if not possible.</param>
        public Resource(string uriString)
        {
            Initialize(new UriRef(uriString));
        }

        /// <summary>
        /// Create a new instance of the class and copy the properties from another class instance.
        /// </summary>
        /// <param name="other"></param>
        public Resource(Resource other)
        {
            _model = other._model;

            _properties = other._properties;
            _mappings = other._mappings;
            StoredTerms = other.StoredTerms;

            Uri = other.Uri;
            ResourceCache = other.ResourceCache;

            IsNew = other.IsNew;
            IsSynchronized = other.IsSynchronized;
        }

        #endregion

        #region Destructors

        /// <summary>
        /// Destructor
        /// </summary>
        ~Resource()
        {
            if (!IsDisposed)
            {
                Dispose();
            }
        }

        #endregion

        #region Methods

        /// <summary>
        /// Sets the model the resource is stored in.
        /// </summary>
        /// <param name="model">A model.</param>
        public void SetModel(IModel model)
        {
            Model = model;
        }

        private void Initialize(UriRef uri)
        {
            _model = null;
            _properties = new Dictionary<Property, HashSet<object>>();
            _mappings = new Dictionary<string, IPropertyMapping>();

            ResourceCache = new ResourceCache();

            Uri = uri;

            IsNew = true;
            IsSynchronized = false;

            InitializePropertyMappings();

            // We cannot register the resource with the model, if no model is set.
        }

        /// <summary>
        /// Loads and initialises all mapped properties. 
        /// </summary>
        /// <todo>
        /// This method could be re-reimplemented and sped up by the CIL generator.
        /// </todo>
        private void InitializePropertyMappings()
        {
            Type thisType = GetType();

            FieldInfo[] b = thisType.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.FlattenHierarchy);

            IEnumerable<object> mappings = from n in b where (n.FieldType.GetInterface("IPropertyMapping") != null) select n.GetValue(this);

            foreach (IPropertyMapping mapping in mappings)
            {
                if (mapping != null)
                    _mappings.Add(mapping.PropertyName, mapping);
#if DEBUG
                else
                    Debug.WriteLine(string.Format("Mapping resulted in zero results in {0}", thisType.Name));
#endif
            }
        }

        /// <summary>
        /// Clears every list mapping before deserialization refills it.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Localized-text containers are deliberately <b>not</b> cleared here, although they are
        /// multi-valued too. Clearing them was tried and is destructive: the JSON converter loads the
        /// resource from its model first — which takes the commit snapshot — and Newtonsoft then skips
        /// a get-only container entirely, so nothing refills it. An <i>unedited</i> round trip
        /// followed by <c>Commit()</c> therefore deleted every stored value of that property, because
        /// the ADR-0039 delta saw the snapshot on one side and an empty container on the other. The
        /// converter sets <c>Model</c> precisely so the result can be committed, so that is the
        /// intended use, not an exotic one.
        /// </para>
        /// <para>
        /// Leaving them alone means JSON edits to a container are ignored rather than applied — the
        /// pre-existing limitation, and the lesser one, since it loses an edit rather than the data.
        /// Issue #51 covers making containers round-trip properly.
        /// </para>
        /// </remarks>
        internal void ClearListPropertyMappings()
        {
            foreach (var mapping in _mappings)
            {
                if(mapping.Value.IsList)
                {
                    mapping.Value.Clear();
                }
            }
        }

        /// <summary>
        /// Overwrite this method to return the RDF classes of your resource type.
        /// </summary>
        /// <returns></returns>
        public virtual IEnumerable<Class> GetTypes()
        {
            yield break;
        }

        /// <summary>
        /// Returns the uri with brackets. 
        /// </summary>
        /// <returns></returns>
        public override string ToString()
        {
            return string.Concat('<', Uri.OriginalString, '>');
        }

        /// <summary>
        /// Determines wheter the URIs of the compared objects are equal.
        /// </summary>
        /// <param name="other">The object to be compared.</param>
        /// <returns><c>true</c> if the URIs of the compared objects are equal, <c>false</c> otherwise.</returns>
        public override bool Equals(object other)
        {
            // Reflexive even when Uri is null -- it has a public setter, so it can be.
            if (ReferenceEquals(this, other))
            {
                return true;
            }

            IResource r = other as Resource;

            // Compared as strings rather than with ==, for two reasons. Uri.Equals ignores the
            // fragment (RFC 3986), and many RDF vocabularies identify terms by one; and == binds
            // statically, so it silently stops honouring UriRef the moment either operand is
            // declared Uri. This also matches GetHashCode below, which already hashes
            // OriginalString -- before this, Equals and GetHashCode disagreed.
            return r != null && r.Uri != null && Uri != null
                && Uri.OriginalString.Equals(r.Uri.OriginalString);
        }

        /// <summary>
        /// Returns the hash code of the objects URI.
        /// </summary>
        /// <returns>A hash code string.</returns>
        public override int GetHashCode()
        {
            return Uri.OriginalString.GetHashCode();
        }

        /// <summary>
        /// Internal method to add the values. This is not public because the value is of type object and thus not typesafe for rdf.
        /// </summary>
        /// <param name="property"></param>
        /// <param name="value"></param>
        /// <param name="fromModel"></param>
        [EditorBrowsable(EditorBrowsableState.Never)]
        public virtual void AddPropertyToMapping(Property property, object value, bool fromModel)
        {
            AddValue(property, value, fromModel);
        }

        /// <summary>
        /// Adds a literal found in the store, and remembers it as it is stored.
        /// </summary>
        /// <remarks>
        /// <para>
        /// For a store's result reader, which is in another assembly, hence public. It passes the literal as the
        /// store holds it, not the value it is read as: a commit has to delete exactly that term, and writes
        /// it again when it replaces the whole resource (ADR-0056). An IRI goes through
        /// <see cref="AddPropertyToMapping"/>.
        /// </para>
        /// <para>
        /// The terms are passed as objects and serialized here, never as SPARQL text (ADR-0052).
        /// </para>
        /// </remarks>
        /// <param name="property">The property.</param>
        /// <param name="term">The literal: a <see cref="string"/>, <see cref="LangString"/> or
        /// <see cref="TypedLiteral"/>.</param>
        /// <param name="alternates">Literals the store might hold instead, if its driver cannot tell which one it
        /// is. They are deleted with the value and never written.</param>
        [EditorBrowsable(EditorBrowsableState.Never)]
        public void AddStoredValue(Property property, object term, params object[] alternates)
        {
            if (term is TypedLiteral literal && !SparqlSerializer.IsWritableIriRef(literal.Datatype))
            {
                // Its datatype cannot be written, so nor can the term: it is read as its text, as
                // XsdTypeMapper does, and there is no way to delete it.
                term = literal.Value;
            }

            AddValue(property, XsdTypeMapper.DeserializeTerm(term), true, term, alternates);
        }

        /// <summary>
        /// Remembers which term the store holds for a value that is about to be added.
        /// </summary>
        /// <param name="property">The property.</param>
        /// <param name="held">The value, as it will be held.</param>
        /// <param name="term">The literal, or <c>null</c> for an IRI, which is written as it is read.</param>
        /// <param name="alternates">See <see cref="AddStoredValue"/>.</param>
        private void RememberTerm(Property property, object held, object term, object[] alternates)
        {
            bool isOwn = term == null || XsdTypeMapper.IsWrittenAs(term, held);

            if (isOwn && alternates.Length == 0)
            {
                if (StoredTerms != null)
                {
                    _ownTerms = _ownTerms ?? new List<Tuple<Property, object>>();
                    _ownTerms.Add(Tuple.Create(property, held));
                }

                return;
            }

            if (StoredTerms == null)
            {
                // The first one. Everything read before it was the term Trinity writes.
                _ownTerms = ListValues().ToList();

                StoredTerms = new StoredTerms();
            }

            var own = new HeldValue(property, held);

            StoredTerms.Add(own, isOwn ? own.Fragment : SparqlSerializer.SerializePredicateObject(property, term));

            foreach (object alternate in alternates)
            {
                StoredTerms.AddAlternate(own, SparqlSerializer.SerializePredicateObject(property, alternate));
            }
        }

        /// <summary>
        /// Takes over how another resource's literals are stored, with its values.
        /// </summary>
        /// <param name="other">The resource the values were copied from.</param>
        internal void CopyStoredTerms(IResource other)
        {
            // Shared, not cloned: a record states what one store held when it was read, and only reading adds
            // one.
            StoredTerms = (other as Resource)?.StoredTerms;
        }

        /// <summary>
        /// The other forms in which a property may receive a value from the store, in order of preference, if
        /// it does not accept the value itself.
        /// </summary>
        /// <remarks>
        /// Only for a value from the store. One the caller adds is held as it is: an <see cref="AnyUri"/> in a
        /// <see cref="UriRef"/> property would be written as an IRI, and a <see cref="TypedLiteral"/> in a
        /// string property would lose its datatype.
        /// </remarks>
        /// <param name="value">The value the literal is read as.</param>
        /// <param name="term">The literal as it is stored.</param>
        private static IEnumerable<object> ListReadings(object value, object term)
        {
            // A UriRef property keeps reading the xsd:anyURI literals another writer stored (ADR-0053).
            if (value is AnyUri anyUri && anyUri.TryGetIri(out UriRef iri))
            {
                yield return iri;
            }

            // A property declared TypedLiteral takes any literal as it is stored.
            if (term is TypedLiteral)
            {
                yield return term;
            }
            else if (term is string plain)
            {
                yield return TypedLiteral.FromString(plain);
            }

            // A string or localized property keeps reading the text of every datatype that had no .NET type
            // before 2.0 and so reached it as text (ADR-0056).
            if (term is TypedLiteral literal && XsdTypeMapper.IsReadAsText(value))
            {
                yield return literal.Value;
            }
        }

        /// <summary>
        /// Puts a value into the mapped property that accepts it, or among the unmapped values.
        /// </summary>
        /// <param name="property">The property.</param>
        /// <param name="value">The value, which is what is held if no mapped property accepts it or, when it comes
        /// from the store, one of its <see cref="ListReadings"/>.</param>
        /// <param name="fromModel">True if the value comes from the store.</param>
        /// <param name="term">The literal as it is stored, if it is one that comes from the store.</param>
        /// <param name="alternates">See <see cref="AddStoredValue"/>.</param>
        private void AddValue(Property property, object value, bool fromModel, object term = null, params object[] alternates)
        {
            if (value == null)
            {
                return;
            }

            if (property.Uri.OriginalString == "http://www.w3.org/1999/02/22-rdf-syntax-ns#type")
            {
                // Declared UriRef, not Uri: rdf:type IRIs are overwhelmingly fragment IRIs
                // (...#Person), and with a Uri-typed operand this comparison binds to
                // Uri.operator == and dedupes two distinct classes into one, silently dropping
                // the second type.
                UriRef uri;

                if(value is IResource)
                {
                    uri = (value as IResource).Uri;
                }
                else if(value is Uri)
                {
                    uri = (value as Uri).ToUriRef();
                }
                else
                {
                    return;
                }

                if (GetTypes().Any(t => t.Uri == uri))
                {
                    return;
                }
            }

            object reading = value;
            IPropertyMapping propertyMapping = GetPropertyMapping(property, value);

            if (propertyMapping == null && fromModel)
            {
                foreach (object other in ListReadings(value, term ?? value))
                {
                    propertyMapping = GetPropertyMapping(property, other);

                    if (propertyMapping != null)
                    {
                        reading = other;

                        break;
                    }
                }
            }

            if (propertyMapping != null)
            {
                // yes, so we try to set or add it
                if (fromModel && reading is IResource
                    && !typeof(Uri).IsAssignableFrom(propertyMapping.DataType)
                    && !typeof(Uri).IsAssignableFrom(propertyMapping.GenericType))
                {
                    // we generate the resource from the model, so we cache all mapped resources
                    ResourceCache.CacheValue(propertyMapping, (reading as IResource).Uri);

                    return;
                }

                if (fromModel)
                {
                    RememberTerm(property, propertyMapping.ConvertValue(reading), term, alternates);
                }

                propertyMapping.SetOrAddMappedValue(reading);

                return;
            }

            if (term != null)
            {
                RememberTerm(property, value, term, alternates);
            }

            // no, we add it to the property
            if (_properties.ContainsKey(property))
            {
                _properties[property].Add(value);
            }
            else
            {
                _properties.Add(property, new HashSet<object>() { value });
            }
        }

        /// <summary>
        /// Add a property with a resource as value.
        /// If this property is mapped with a compatible type, it will be filled with the given value.
        /// </summary>
        public virtual void AddProperty(Property property, IResource value)
        {
            AddPropertyToMapping(property, value, false);
        }

        /// <summary>
        /// Add a property with a string as value.
        /// If this property is mapped with a compatible type, it will be filled with the given value.
        /// </summary>
        public void AddProperty(Property property, string value)
        {
            AddPropertyToMapping(property, value, false);
        }

        /// <summary>
        /// Add a property with a string and language as value.
        /// If this property is mapped with a compatible type, it will be filled with the given value.
        /// </summary>
        public void AddProperty(Property property, string value, CultureInfo language)
        {
            AddPropertyToMapping(property, new LangString(value, language), false);
        }

        /// <summary>
        /// Add a property with a string and language as value.
        /// If this property is mapped with a compatible type, it will be filled with the given value.
        /// </summary>
        public void AddProperty(Property property, string value, string language)
        {
            AddPropertyToMapping(property, new LangString(value, language), false);
        }

        /// <summary>
        /// Add a property with a Int16 as value.
        /// If this property is mapped with a compatible type, it will be filled with the given value.
        /// </summary>
        public void AddProperty(Property property, Int16 value)
        {
            AddPropertyToMapping(property, value, false);
        }

        /// <summary>
        /// Add a property with a Int32 as value.
        /// If this property is mapped with a compatible type, it will be filled with the given value.
        /// </summary>
        public void AddProperty(Property property, Int32 value)
        {
            AddPropertyToMapping(property, value, false);
        }

        /// <summary>
        /// Add a property with a Int64 as value.
        /// If this property is mapped with a compatible type, it will be filled with the given value.
        /// </summary>
        public void AddProperty(Property property, Int64 value)
        {
            AddPropertyToMapping(property, value, false);
        }

        /// <summary>
        /// Add a property with a UInt16 as value.
        /// If this property is mapped with a compatible type, it will be filled with the given value.
        /// </summary>
        public void AddProperty(Property property, UInt16 value)
        {
            AddPropertyToMapping(property, value, false);
        }

        /// <summary>
        /// Add a property with a UInt32 as value.
        /// If this property is mapped with a compatible type, it will be filled with the given value.
        /// </summary>
        public void AddProperty(Property property, UInt32 value)
        {
            AddPropertyToMapping(property, value, false);
        }

        /// <summary>
        /// Add a property with a UInt64 as value.
        /// If this property is mapped with a compatible type, it will be filled with the given value.
        /// </summary>
        public void AddProperty(Property property, UInt64 value)
        {
            AddPropertyToMapping(property, value, false);
        }

        /// <summary>
        /// Add a property with a float as value.
        /// If this property is mapped with a compatible type, it will be filled with the given value.
        /// </summary>
        public void AddProperty(Property property, float value)
        {
            AddPropertyToMapping(property, value, false);
        }

        /// <summary>
        /// Add a property with a double as value.
        /// If this property is mapped with a compatible type, it will be filled with the given value.
        /// </summary>
        public void AddProperty(Property property, double value)
        {
            AddPropertyToMapping(property, value, false);
        }

        /// <summary>
        /// Add a property with a decimal as value.
        /// If this property is mapped with a compatible type, it will be filled with the given value.
        /// </summary>
        public void AddProperty(Property property, decimal value)
        {
            AddPropertyToMapping(property, value, false);
        }

        /// <summary>
        /// Add a property with a bool as value.
        /// If this property is mapped with a compatible type, it will be filled with the given value.
        /// </summary>
        public void AddProperty(Property property, bool value)
        {
            AddPropertyToMapping(property, value, false);
        }

        /// <summary>
        /// Add a property with a DateTime as value.
        /// If this property is mapped with a compatible type, it will be filled with the given value.
        /// </summary>
        public void AddProperty(Property property, DateTime value)
        {
            AddPropertyToMapping(property, value, false);
        }

        /// <summary>
        /// Add a property with a Timespan as value.
        /// If this property is mapped with a compatible type, it will be filled with the given value.
        /// </summary>
        public void AddProperty(Property property, TimeSpan value)
        {
            AddPropertyToMapping(property, value, false);
        }

        /// <summary>
        /// Add a property with a byte array as value.
        /// If this property is mapped with a compatible type, it will be filled with the given value.
        /// </summary>
        public void AddProperty(Property property, byte[] value)
        {
            AddPropertyToMapping(property, value, false);
        }

        /// <summary>
        /// Add a property with an Uri as value.
        /// If this property is mapped with a compatible type, it will be filled with the given value.
        /// </summary>
        public virtual void AddProperty(Property property, Uri value)
        {
            AddPropertyToMapping(property, value, false);
        }

        /// <summary>
        /// Add a property with an <c>xsd:anyURI</c> literal as value.
        /// If this property is mapped with a compatible type, it will be filled with the given value.
        /// </summary>
        public void AddProperty(Property property, AnyUri value)
        {
            AddPropertyToMapping(property, value, false);
        }

#if NET6_0_OR_GREATER
        /// <summary>
        /// Add a property with an <c>xsd:date</c> as value.
        /// If this property is mapped with a compatible type, it will be filled with the given value.
        /// </summary>
        /// <remarks>
        /// Not declared on <see cref="IResource"/>: an interface member present in the net8.0 build only
        /// would fail to load for a netstandard2.0 implementer (ADR-0053).
        /// </remarks>
        public void AddProperty(Property property, DateOnly value)
        {
            AddPropertyToMapping(property, value, false);
        }

        /// <summary>
        /// Add a property with an <c>xsd:time</c> as value.
        /// If this property is mapped with a compatible type, it will be filled with the given value.
        /// </summary>
        /// <remarks>
        /// Not declared on <see cref="IResource"/>, as for a date.
        /// </remarks>
        public void AddProperty(Property property, TimeOnly value)
        {
            AddPropertyToMapping(property, value, false);
        }
#endif

        /// <summary>
        /// Add a property with a literal of a given text and datatype as value.
        /// If this property is mapped with a compatible type, it will be filled with the given value.
        /// </summary>
        public void AddProperty(Property property, TypedLiteral value)
        {
            AddPropertyToMapping(property, value, false);
        }

        /// <summary>
        /// Add a property with an <c>xsd:byte</c> as value.
        /// If this property is mapped with a compatible type, it will be filled with the given value.
        /// </summary>
        public void AddProperty(Property property, sbyte value)
        {
            AddPropertyToMapping(property, value, false);
        }

        /// <summary>
        /// Add a property with an <c>xsd:unsignedByte</c> as value.
        /// If this property is mapped with a compatible type, it will be filled with the given value.
        /// </summary>
        public void AddProperty(Property property, byte value)
        {
            AddPropertyToMapping(property, value, false);
        }

        /// <summary>
        /// Internal method to remove the values. This is not public because the value is of type object and thus not typesafe for rdf.
        /// </summary>
        /// <param name="property"></param>
        /// <param name="value"></param>
        internal virtual void RemovePropertyFromMapping(Property property, object value)
        {
            value = ResolveTypedLiteral(property, value);

            IPropertyMapping propertyMapping = GetPropertyMapping(property, value);

            if (propertyMapping != null)
            {
                propertyMapping.RemoveOrResetValue(value);
            }
            else if (_properties.ContainsKey(property))
            {
                _properties[property].Remove(value);

                if (_properties[property].Count == 0)
                {
                    _properties.Remove(property);
                }
            }
        }

        /// <summary>
        /// Removes a property with a IResource value.
        /// If this property is mapped with a compatible type, the given value will be removed.
        /// </summary>
        public void RemoveProperty(Property property, IResource value)
        {
            RemovePropertyFromMapping(property, value);
        }

        /// <summary>
        /// Removes a property with a string value.
        /// If this property is mapped with a compatible type, the given value will be removed.
        /// </summary>
        public void RemoveProperty(Property property, string value)
        {
            RemovePropertyFromMapping(property, value);
        }

        /// <summary>
        /// Removes a property with a string value associated with the given language.
        /// If this property is mapped with a compatible type, the given value will be removed.
        /// </summary>
        /// <remarks>
        /// A literal that cannot be constructed cannot be present either, so removing it is a no-op
        /// rather than an error — the same reading <c>HasProperty</c> takes, and the one
        /// <c>Remove</c> has everywhere else in .NET. <c>AddProperty</c> still throws: naming a tag
        /// to write is an intention, and an unwritable one is a mistake worth reporting.
        /// </remarks>
        public void RemoveProperty(Property property, string value, CultureInfo language)
        {
            if (TryMakeLangString(value, language?.Name, out var literal))
            {
                RemovePropertyFromMapping(property, literal);
            }
        }

        /// <summary>
        /// Removes a property with a string value associated with the given language.
        /// If this property is mapped with a compatible type, the given value will be removed.
        /// </summary>
        public void RemoveProperty(Property property, string value, string language)
        {
            if (TryMakeLangString(value, language, out var literal))
            {
                RemovePropertyFromMapping(property, literal);
            }
        }

        /// <summary>
        /// Removes a property with a Int16 value.
        /// If this property is mapped with a compatible type, the given value will be removed.
        /// </summary>
        public void RemoveProperty(Property property, Int16 value)
        {
            RemovePropertyFromMapping(property, value);
        }

        /// <summary>
        /// Removes a property with a Int32 value.
        /// If this property is mapped with a compatible type, the given value will be removed.
        /// </summary>
        public void RemoveProperty(Property property, Int32 value)
        {
            RemovePropertyFromMapping(property, value);
        }

        /// <summary>
        /// Removes a property with a Int64 value.
        /// If this property is mapped with a compatible type, the given value will be removed.
        /// </summary>
        public void RemoveProperty(Property property, Int64 value)
        {
            RemovePropertyFromMapping(property, value);
        }

        /// <summary>
        /// Removes a property with a UInt16 value.
        /// If this property is mapped with a compatible type, the given value will be removed.
        /// </summary>
        public void RemoveProperty(Property property, UInt16 value)
        {
            RemovePropertyFromMapping(property, value);
        }

        /// <summary>
        /// Removes a property with a UInt32 value.
        /// If this property is mapped with a compatible type, the given value will be removed.
        /// </summary>
        public void RemoveProperty(Property property, UInt32 value)
        {
            RemovePropertyFromMapping(property, value);
        }

        /// <summary>
        /// Removes a property with a UInt64 value.
        /// If this property is mapped with a compatible type, the given value will be removed.
        /// </summary>
        public void RemoveProperty(Property property, UInt64 value)
        {
            RemovePropertyFromMapping(property, value);
        }

        /// <summary>
        /// Removes a property with a float value.
        /// If this property is mapped with a compatible type, the given value will be removed.
        /// </summary>
        public void RemoveProperty(Property property, float value)
        {
            RemovePropertyFromMapping(property, value);
        }

        /// <summary>
        /// Removes a property with a double value.
        /// If this property is mapped with a compatible type, the given value will be removed.
        /// </summary>
        public void RemoveProperty(Property property, double value)
        {
            RemovePropertyFromMapping(property, value);
        }

        /// <summary>
        /// Removes a property with a decimal value.
        /// If this property is mapped with a compatible type, the given value will be removed.
        /// </summary>
        public void RemoveProperty(Property property, decimal value)
        {
            RemovePropertyFromMapping(property, value);
        }

        /// <summary>
        /// Removes a property with a bool value.
        /// If this property is mapped with a compatible type, the given value will be removed.
        /// </summary>
        public void RemoveProperty(Property property, bool value)
        {
            RemovePropertyFromMapping(property, value);
        }

        /// <summary>
        /// Removes a property with a DateTime value.
        /// If this property is mapped with a compatible type, the given value will be removed.
        /// </summary>
        public void RemoveProperty(Property property, DateTime value)
        {
            RemovePropertyFromMapping(property, value);
        }

        /// <summary>
        /// Removes a property with a Timespan value.
        /// If this property is mapped with a compatible type, the given value will be removed.
        /// </summary>
        public void RemoveProperty(Property property, TimeSpan value)
        {
            RemovePropertyFromMapping(property, value);
        }

        /// <summary>
        /// Removes a property with a byte array value.
        /// If this property is mapped with a compatible type, the given value will be removed.
        /// </summary>
        public void RemoveProperty(Property property, byte[] value)
        {
            RemovePropertyFromMapping(property, value);
        }

        /// <summary>
        /// Removes a property with an Uri value.
        /// If this property is mapped with a compatible type, the given value will be removed.
        /// </summary>
        public void RemoveProperty(Property property, Uri value)
        {
            RemovePropertyFromMapping(property, value);
        }

        /// <summary>
        /// Removes a property with an <c>xsd:anyURI</c> literal value.
        /// If this property is mapped with a compatible type, the given value will be removed.
        /// </summary>
        public void RemoveProperty(Property property, AnyUri value)
        {
            RemovePropertyFromMapping(property, value);
        }

#if NET6_0_OR_GREATER
        /// <summary>
        /// Removes a property with an <c>xsd:date</c> value.
        /// If this property is mapped with a compatible type, the given value will be removed.
        /// </summary>
        public void RemoveProperty(Property property, DateOnly value)
        {
            RemovePropertyFromMapping(property, value);
        }
#endif

        /// <summary>
        /// Removes a property with a literal of a given text and datatype as value.
        /// If this property is mapped with a compatible type, the given value will be removed.
        /// </summary>
        public void RemoveProperty(Property property, TypedLiteral value)
        {
            RemovePropertyFromMapping(property, value);
        }

        /// <summary>
        /// Removes a property with an <c>xsd:byte</c> as value.
        /// If this property is mapped with a compatible type, the given value will be removed.
        /// </summary>
        public void RemoveProperty(Property property, sbyte value)
        {
            RemovePropertyFromMapping(property, value);
        }

        /// <summary>
        /// Removes a property with an <c>xsd:unsignedByte</c> as value.
        /// If this property is mapped with a compatible type, the given value will be removed.
        /// </summary>
        public void RemoveProperty(Property property, byte value)
        {
            RemovePropertyFromMapping(property, value);
        }

#if NET6_0_OR_GREATER
        /// <summary>
        /// Removes a property with an <c>xsd:time</c> as value.
        /// If this property is mapped with a compatible type, the given value will be removed.
        /// </summary>
        public void RemoveProperty(Property property, TimeOnly value)
        {
            RemovePropertyFromMapping(property, value);
        }
#endif

        /// <summary>
        /// Finds the value a literal is held as.
        /// </summary>
        /// <remarks>
        /// A <see cref="TypedLiteral"/> whose datatype has a .NET type is read back as that type, so
        /// <c>"7"^^xsd:integer</c> is an <see cref="int"/> after a commit and a reload, and a <see cref="string"/>
        /// property holds the text of an <c>xsd:token</c>. Without this, a caller who added one could then
        /// neither find nor remove it.
        /// </remarks>
        /// <param name="property">The property.</param>
        /// <param name="value">The value asked for.</param>
        /// <returns>The held value the store has this literal for, or <paramref name="value"/> itself.</returns>
        private object ResolveTypedLiteral(Property property, object value)
        {
            if (!(value is TypedLiteral literal) || !SparqlSerializer.IsWritableIriRef(literal.Datatype) || ListValues(property).Contains(literal))
            {
                return value;
            }

            string term = SparqlSerializer.SerializePredicateObject(property, literal);
            object native = XsdTypeMapper.DeserializeTerm(literal);

            // In the forms the result reader tries, so a value is found wherever it was put.
            foreach (object reading in ListReadings(native, literal).Prepend(native))
            {
                object held = GetPropertyMapping(property, reading)?.ConvertValue(reading) ?? reading;

                if (!(held is TypedLiteral) && StoredTerms.IsHeldAs(StoredTerms, new HeldValue(property, held), term))
                {
                    return reading;
                }
            }

            return value;
        }

        /// <summary>
        /// Internal method to remove all properties.
        /// </summary>
        internal virtual void ClearProperties()
        {
            _properties.Clear();

            // TODO: Clear all mapped properties.
        }

        /// <summary>
        /// Returns true if the resource has any object connected with the specified property.
        /// </summary>
        /// <param name="property">The property to be checked.</param>
        /// <returns>true if the property is associated, false if not</returns>
        public virtual bool HasProperty(Property property)
        {
            // NOTE: We do not need to check if the value list for the property contains
            // any values, since the property is removed from the dictionary if there
            // are no values left.
            bool result = _properties.ContainsKey(property);

            if (!result)
            {
                var mappings = from x in _mappings.Values where x.Property.Uri.Equals(property.Uri) && (!x.IsUnsetValue || ResourceCache.HasCachedValues(x)) select x;

                return mappings.Any();
            }

            return result;
        }

        /// <summary>
        /// Returns true if the specified value is connected to this resource with the given property.
        /// </summary>
        /// <param name="property">The property to be checked</param>
        /// <param name="value">The value that should be tested</param>
        /// <returns>true if the value is associated with the property, false if not</returns>
        public virtual bool HasProperty(Property property, object value)
        {
            value = ResolveTypedLiteral(property, value);

            bool result = false;

            if (_properties.ContainsKey(property))
            {
                if (value.GetType() == typeof(IResource))
                {
                    result = (_properties[property].Where(x => x.GetType() == typeof(IResource) && ((IResource)x).Uri.OriginalString == ((IResource)value).Uri.OriginalString).Count() > 0);
                }
                else
                {
                    result = (_properties[property].Contains(value));
                }
            }

            if (!result)
            {
                foreach (IPropertyMapping propertyMapping in _mappings.Values)
                {
                    if (propertyMapping.Property.Uri.Equals(property.Uri) && !propertyMapping.IsUnsetValue)
                    {
                        // A date was converted when it was added to a DateTime property, so it has to be
                        // asked for in the form the property holds.
                        object held = propertyMapping.ConvertValue(value) ?? value;

                        // Enumerating subsumes the scalar and list cases this used to spell out, and
                        // covers the container, whose GetValueObject() is the container itself and so
                        // never equals a single value.
                        if (propertyMapping.EnumerateValues().Contains(held))
                        {
                            result = true;
                        }
                    }
                    else if (ResourceCache.HasCachedValues(propertyMapping) && value is IResource)
                    {
                        if (ResourceCache.HasCachedValues(propertyMapping, (value as IResource).Uri))
                        {
                            result = false;
                        }
                    }
                }
            }

            return result;
        }

        /// <summary>
        /// Returns true if the specified string value with the given language is connected to this resource with the given property.
        /// </summary>
        /// <param name="property">The property</param>
        /// <param name="value">The string value.</param>
        /// <param name="language">The language the string is in.</param>
        /// <returns></returns>
        public virtual bool HasProperty(Property property, string value, CultureInfo language)
        {
            return TryMakeLangString(value, language?.Name, out var literal) && HasProperty(property, literal);
        }

        /// <summary>
        /// Returns true if the specified string value with the given language is connected to this resource with the given property.
        /// </summary>
        /// <param name="property">The property</param>
        /// <param name="value">The string value.</param>
        /// <param name="language">The language the string is in.</param>
        /// <returns></returns>
        public virtual bool HasProperty(Property property, string value, string language)
        {
            return TryMakeLangString(value, language, out var literal) && HasProperty(property, literal);
        }

        /// <summary>
        /// Builds a language-tagged literal for a <i>question</i>, returning <c>false</c> rather than
        /// throwing when the arguments could not name one.
        /// </summary>
        /// <remarks>
        /// A query answers; it does not object. No value carries a null lexical form or a tag that is
        /// not a tag, so the answer to "do you have this?" is plainly <c>false</c> — whereas throwing
        /// turns a lookup over user-supplied input into a crash the caller has to guard every call
        /// with. Writing is the opposite: <c>AddProperty</c> and <c>RemoveProperty</c> state an
        /// intention about a specific literal, so a tag that cannot be written is an error there.
        /// </remarks>
        private static bool TryMakeLangString(string value, string language, out LangString literal)
        {
            literal = null;

            if (value == null || string.IsNullOrWhiteSpace(language))
            {
                return false;
            }

            try
            {
                literal = new LangString(value, language);
            }
            catch (ArgumentException)
            {
                return false;
            }

            return true;
        }

        /// <summary>
        /// Lists the distinct language tags carried by any value of the given property.
        /// </summary>
        /// <remarks>
        /// The direct answer to "which languages does this resource have?" — a question the previous
        /// design could not answer from the mapped surface at all, because a mapped property held one
        /// language at a time and the rest sat in the untyped bag (ADR-0048).
        /// </remarks>
        /// <param name="property">A RDF property.</param>
        /// <returns>The language tags, ordered. Empty when no value carries one.</returns>
        public virtual IEnumerable<string> ListLanguages(Property property)
        {
            return ListValues(property)
                .OfType<LangString>()
                .Select(x => x.Language)
                .Distinct()
                .OrderBy(x => x, StringComparer.Ordinal);
        }

        /// <summary>
        /// Lists the distinct language tags carried by any value of this resource.
        /// </summary>
        /// <returns>The language tags, ordered. Empty when no value carries one.</returns>
        public virtual IEnumerable<string> ListLanguages()
        {
            return ListValues()
                .Select(x => x.Item2)
                .OfType<LangString>()
                .Select(x => x.Language)
                .Distinct()
                .OrderBy(x => x, StringComparer.Ordinal);
        }

        /// <summary>
        /// Lists every property/value pair on this resource, mapped and unmapped alike.
        /// </summary>
        /// <remarks>
        /// A mapped resource stays open: it can carry predicates the class never declared, and those are
        /// included here alongside the mapped ones. Also yields an <c>rdf:type</c> entry per
        /// <see cref="GetTypes"/> class, and lazily-loaded links that have not been materialized yet.
        /// </remarks>
        /// <param name="forSerialization">
        /// When true, unmapped properties are left out. Note this only suppresses them from the result —
        /// it never causes them to be deleted on write.
        /// </param>
        /// <returns>Property/value pairs; a property with several values appears once per value.</returns>
        public virtual IEnumerable<Tuple<Property, object>> ListValues(bool forSerialization = false)
        {
            if (!forSerialization)
            {
                // List values from properties
                foreach (var key in _properties)
                {
                    foreach (object value in key.Value)
                    {
                        yield return new Tuple<Property, object>(key.Key, value);
                    }
                }
            }

            // List values from mapping
            foreach (IPropertyMapping propertyMapping in _mappings.Values)
            {
                if (!propertyMapping.IsUnsetValue)
                {
                    foreach (object value in propertyMapping.EnumerateValues())
                    {
                        yield return new Tuple<Property, object>(propertyMapping.Property, value);
                    }
                }
                else if (ResourceCache.HasCachedValues(propertyMapping))
                {
                    foreach (var resource in ResourceCache.ListCachedValues(propertyMapping))
                    {
                        yield return new Tuple<Property, object>(propertyMapping.Property, new Resource(resource));
                    }
                }
            }

            // List values from associated types
            var types = GetTypes();
            if (types.Any())
            {
                Property rdfType;

                if (OntologyDiscovery.Properties.ContainsKey("http://www.w3.org/1999/02/22-rdf-syntax-ns#type"))
                {
                    rdfType = OntologyDiscovery.Properties["http://www.w3.org/1999/02/22-rdf-syntax-ns#type"];
                }
                else
                {
                    rdfType = new Property(new Uri("http://www.w3.org/1999/02/22-rdf-syntax-ns#type"));
                }

                foreach (Class c in types)
                {
                    yield return new Tuple<Property, object>(rdfType, c);
                }
            }
        }

        /// <summary>
        /// Lists all values associated with one property.
        /// This inclues the mapped values as well.
        /// </summary>
        /// <param name="property"></param>
        /// <returns></returns>
        public virtual IEnumerable<object> ListValues(Property property)
        {
            // Add all values of the generic interface
            if (_properties.ContainsKey(property))
            {
                foreach (var value in _properties[property])
                {
                    yield return value;
                }
            }

            if (property.Uri.OriginalString == "http://www.w3.org/1999/02/22-rdf-syntax-ns#type")
            {
                foreach (object type in GetTypes())
                {
                    yield return type;
                }

                // We do not need to add mapped values for the RDF type property.
                yield break;
            }

            // iterate over the mapping and add all values
            foreach (IPropertyMapping propertyMapping in _mappings.Values.Where(p => p.Property.Equals(property)))
            {
                if (!propertyMapping.IsUnsetValue)
                {
                    // One enumeration for all three shapes. This used to re-tag an already-tagged value
                    // with `x as string`, which is null on a tagged value, so the untyped read surface
                    // reported a tagged null while the mapped getter beside it reported the right string
                    // (ADR-0048 defect 1).
                    foreach (object value in propertyMapping.EnumerateValues())
                    {
                        yield return value;
                    }
                }
                else if (ResourceCache.HasCachedValues(propertyMapping))
                {
                    foreach (var r in ResourceCache.ListCachedValues(propertyMapping))
                    {
                        yield return new Resource(r);
                    }
                }
            }
        }

        /// <summary>
        /// List all available properties.
        /// This includes mapped properties if they have valid values.
        /// </summary>
        /// <returns></returns>
        public virtual IEnumerable<Property> ListProperties()
        {
            HashSet<Property> properties = new HashSet<Property>();

            if (GetTypes().Any())
            {
                Property rdfType = OntologyDiscovery.Properties["http://www.w3.org/1999/02/22-rdf-syntax-ns#type"];

                properties.Add(rdfType);
            }

            // List all properties of the generic interface which have values
            foreach (var keyValue in _properties)
            {
                if (keyValue.Value.Count > 0)
                {
                    properties.Add(keyValue.Key);
                }
            }

            // List all mapped properties which have values (Listtypes) or have been set
            foreach (IPropertyMapping mappingObject in _mappings.Values)
            {
                if (!mappingObject.IsUnsetValue)
                {
                    properties.Add(mappingObject.Property);
                }
            }

            return properties;
        }

        /// <summary>
        /// Return the value for a given property.
        /// </summary>
        /// <param name="property">A RDF property.</param>
        /// <returns>The value on success, <c>null</c> if the object has no such property.</returns>
        public virtual object GetValue(Property property)
        {
            return GetValue(property, null);
        }

        /// <summary>
        /// Return the value for a given property with a predefined default value.
        /// </summary>
        /// <param name="property">A RDF property.</param>
        /// <param name="defaultValue">Specifies a default value that should be returned if no value exists.</param>
        /// <returns>The value on success, the default value if the object has no such property.</returns>
        public object GetValue(Property property, object defaultValue)
        {
            var result = ListValues(property).ToList();

            return result.Count > 0 ? result.First() : defaultValue;
        }

        /// <summary>
        /// Persists this resource's changes to the model.
        /// </summary>
        /// <remarks>
        /// Writes a <b>delta</b>, not the whole resource: only values that differ from what was last
        /// read from the store are written, so a concurrent writer that changed a different value is not
        /// overwritten. If nothing changed, no update is issued at all.
        ///
        /// Does <b>not</b> cascade. Linked resources you modified must each be committed themselves, and
        /// committing a resource that references an uncommitted one persists the link but no triples for
        /// the target — see <see cref="IsUnresolved"/> for detecting that on the way back.
        ///
        /// Does nothing if the resource has no model or <see cref="IsReadOnly"/> is set.
        /// </remarks>
        public virtual void Commit()
        {
            if (_model != null && IsReadOnly == false)
            {
                // Update Resource in Model
                _model.UpdateResource(this);
            }
        }

        /// <summary>
        /// Discards uncommitted changes by re-reading this resource from the model.
        /// </summary>
        /// <remarks>
        /// This is a fresh read from the store, not an undo of a committed write — anything already
        /// committed stays committed, and values another writer changed in the meantime are picked up.
        /// Unrelated to <see cref="ITransaction.Rollback"/>.
        /// </remarks>
        public void Rollback()
        {
            using (Resource resource = Model.GetResource(Uri, GetType()) as Resource)
            {
                _model = resource._model;
                _properties = resource._properties;
                StoredTerms = resource.StoredTerms;

                Uri = resource.Uri;

                ResourceCache.Clear();

                foreach (KeyValuePair<string, IPropertyMapping> mapping in _mappings)
                {
                    if (!resource._mappings.ContainsKey(mapping.Key))
                    {
                        continue;
                    }

                    IPropertyMapping persistedMapping = resource._mappings[mapping.Key];

                    mapping.Value.CloneFrom(persistedMapping);

                    if (resource.ResourceCache.HasCachedValues(persistedMapping))
                    {
                        ResourceCache.CacheValues(mapping.Value, resource.ResourceCache.ListCachedValues(persistedMapping));
                    }
                }

                IsNew = resource.IsNew;

                // Last, because setting it takes the snapshot the next commit is compared with. Taken before
                // the mapped values were restored, it recorded the edit being abandoned as what the store
                // holds, so the next edit left the real value behind (ADR-0056).
                IsSynchronized = resource.IsSynchronized;
            }

            // NOTE: We do not need to copy the classes, we have to assume the mapped type stays the same.
        }

        /// <summary>
        /// This method returns if property is mapped.
        /// </summary>
        /// <param name="property">Rdf property to be tested.</param>
        /// <param name="type">Type of the mapping.</param>
        /// <returns></returns>
        public bool HasPropertyMapping(Property property, Type type)
        {
            foreach (IPropertyMapping mappingObject in _mappings.Values)
            {
                if (mappingObject.Property.Uri.OriginalString == property.Uri.OriginalString && mappingObject.IsTypeCompatible(type))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// This method returns the mapped property of the given rdf property and type. It returns null if this mapping is not available.
        /// </summary>
        /// <param name="property">Rdf property to be tested.</param>
        /// <param name="type">Type of the mapping.</param>
        /// <returns></returns>
        internal IPropertyMapping GetPropertyMapping(Property property, Type type)
        {
            foreach (IPropertyMapping mappingObject in _mappings.Values)
            {
                if (mappingObject.Property.Uri.OriginalString == property.Uri.OriginalString && mappingObject.IsTypeCompatible(type))
                {
                    return mappingObject;
                }
            }

            return null;
        }

        /// <summary>
        /// Finds the mapping a given value can be set on.
        /// </summary>
        /// <remarks>
        /// Value-aware, so the gate answers exactly the question the setter will: a value the setter would
        /// refuse must not be routed to it, or the refusal becomes an exception instead of landing among the
        /// unmapped values.
        /// </remarks>
        internal IPropertyMapping GetPropertyMapping(Property property, object value)
        {
            foreach (IPropertyMapping mappingObject in _mappings.Values)
            {
                if (mappingObject.Property.Uri.OriginalString == property.Uri.OriginalString &&
                    mappingObject.IsValueCompatible(value))
                {
                    return mappingObject;
                }
            }

            return null;
        }

        internal IPropertyMapping GetPropertyMapping(string propertyName)
        {
            if (_mappings.ContainsKey(propertyName))
                return _mappings[propertyName];
            else
                return null;
        }

        /// <summary>
        /// Returns the value from the mapped property.
        /// </summary>
        /// <typeparam name="T"></typeparam>
        /// <param name="propertyMapping"></param>
        /// <returns></returns>
        protected virtual T GetValue<T>(PropertyMapping<T> propertyMapping)
        {
            LoadCachedValues(propertyMapping);

            return propertyMapping.GetValue();
        }

        /// <summary>
        /// Set the mapped value. This also raises the PropertyChanged event.
        /// </summary>
        /// <typeparam name="T"></typeparam>
        /// <param name="propertyMapping"></param>
        /// <param name="value"></param>
        protected virtual void SetValue<T>(PropertyMapping<T> propertyMapping, T value)
        {
            propertyMapping.SetValue(value);

            IsSynchronized = false;
        }

        /// <summary>
        /// Load all cached resources from the mapped property. The values of the mapped property are resolved when this method returns.
        /// </summary>
        /// <param name="propertyMapping"></param>
        private void LoadCachedValues(IPropertyMapping propertyMapping)
        {
            if (ResourceCache.HasCachedValues(propertyMapping))
            {
                ResourceCache.LoadCachedValues(propertyMapping);
            }
        }

        /// <summary>
        /// Dispose this resource. 
        /// Does nothing meaningful currently.
        /// </summary>
        public void Dispose()
        {
            if (!IsDisposed)
            {
                GC.SuppressFinalize(this);

                IsDisposed = true;
            }
        }

        #endregion

        #region Debugging

        /// <summary>
        /// Warns the developer if this object does not have
        /// a public property with the specified name. This 
        /// method does not exist in a Release build.
        /// </summary>
        [Conditional("DEBUG")]
        [DebuggerStepThrough]
        public void VerifyPropertyName(string propertyName)
        {
            // Verify that the property name matches a real,  
            // public, instance property on this object.
            if (TypeDescriptor.GetProperties(this)[propertyName] == null)
            {
                string msg = "Invalid property name: " + propertyName;

                if (ThrowOnInvalidPropertyName)
                {
                    throw new Exception(msg);
                }
                else
                {
                    Debug.Fail(msg);
                }
            }
        }

        /// <summary>
        /// Returns whether an exception is thrown, or if a Debug.Fail() is used
        /// when an invalid property name is passed to the VerifyPropertyName method.
        /// The default value is false, but subclasses used by unit tests might 
        /// override this property's getter to return true.
        /// </summary>
        protected virtual bool ThrowOnInvalidPropertyName { get; private set; }

        #endregion
    }
}
