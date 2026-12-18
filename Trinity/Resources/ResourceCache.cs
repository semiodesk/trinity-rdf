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
using System.Collections;
using System.Diagnostics;

namespace Semiodesk.Trinity
{
    class ResourceCache
    {
        #region Members

        public IModel Model;

        /// <summary>
        /// True if a bulk load of a mapped property failed partway and left the mapping incomplete.
        /// </summary>
        /// <remarks>
        /// Sticky on purpose. It records that a collection was observed short at some point, which is
        /// what a caller who caught the exception needs to know; a later successful retry fills the
        /// collection but does not make the earlier observation untrue.
        /// </remarks>
        public bool IsPartiallyLoaded { get; private set; }

        // UriRef rather than Uri, deliberately. This set decides whether a lazily-loaded link has
        // already been resolved, so it is hashed and probed on the read path. A HashSet<Uri> uses
        // EqualityComparer<Uri>.Default, which on .NET 10 compares fragment-blind -- two links that
        // differ only by fragment would collapse into one, and the Remove below would miss and
        // leave the resource unresolved. Typing the element makes that structural (ADR-0025).
        protected Dictionary<IPropertyMapping, HashSet<UriRef>> Cache = new Dictionary<IPropertyMapping, HashSet<UriRef>>();

        #endregion

        #region Constructors

        public ResourceCache() {}

        #endregion

        #region Methods

        public void Clear()
        {
            Cache.Clear();
        }

        public void CacheValues(IPropertyMapping mapping, IEnumerable<UriRef> values)
        {
            if (!Cache.ContainsKey(mapping))
            {
                Cache[mapping] = new HashSet<UriRef>(values);
            }
            else
            {
                HashSet<UriRef> cache = Cache[mapping];

                foreach (UriRef value in values)
                {
                    cache.Add(value);
                }
            }
        }

        public void CacheValue(IPropertyMapping mapping, UriRef value)
        {
            if (!Cache.ContainsKey(mapping))
            {
                Cache[mapping] = new HashSet<UriRef>() { value };
            }
            else
            {
                HashSet<UriRef> cache = Cache[mapping];

                cache.Add(value);
            }
        }

        /// <summary>
        /// This method loads the cached Resources for the given MappingProperty from the Storage and returns them.
        /// They are instantiated as the defined type. The cache for this mapping property is emptied.
        /// </summary>
        /// <param name="mapping">Mapping property which should be loaded from cache.</param>
        /// <returns>List of formerly cached resources.</returns>
        public void LoadCachedValues(IPropertyMapping mapping)
        {
            if (!Cache.ContainsKey(mapping))
            {
                return;
            }

            Type baseType = (mapping.IsList) ? mapping.GenericType : mapping.DataType;

            HashSet<UriRef> cachedUris = Cache[mapping];

            if (!mapping.IsList && cachedUris.Count > 1)
            {
                throw new Exception(string.Format("An error occured while loading the cached resources for property {0}. Found {1} elements but it is mapped to a non-list property. Try to map to a list of objects.", mapping.PropertyName, cachedUris.Count));
            }

            var res = Model.GetResources(cachedUris, baseType);

            try
            {
                foreach (IResource resource in res)
                {
                    cachedUris.Remove(resource.Uri);
                    AddToMapping(mapping, resource);
                }
            }
            catch
            {
                // A bulk read is issued one query per batch (ADR-0046), so a store failure partway
                // leaves the earlier batches already added to the mapping and removed from the set
                // above. That is recoverable — the cache entry survives, so the next read of this
                // property re-queries only what is left and AddToMapping dedupes — but until then the
                // collection is short, and a caller who swallows this exception would have no way to
                // tell. The flag is that way.
                IsPartiallyLoaded = true;

                throw;
            }

            // Whatever is left did not come back from the store: the link points at a resource that was
            // never written. It still has to be materialized so the mapping is complete, but it is
            // flagged so callers can tell a dangling reference from a genuinely empty resource.
            foreach( var uri in cachedUris)
            {
                var resource = Activator.CreateInstance(baseType, uri) as IResource;

                if (resource is Resource unresolved)
                {
                    unresolved.IsUnresolved = true;
                }

                AddToMapping(mapping, resource);
            }

            Cache.Remove(mapping);
        }

        private void AddToMapping(IPropertyMapping mapping, IResource resource)
        {
            if (mapping.IsList)
            {
                // Getting the reference to the mapped list object
                IList list = mapping.GetValueObject() as IList;

                if (list != null)
                {
                    // Make sure the resource exits only one time
                    if (list.Contains(resource))
                        list.Remove(resource);

                    // Add ther resource to the mapped list
                    list.Add(resource);
                }
            }
            else
            {
                mapping.SetOrAddMappedValue(resource);
            }
        }

        /// <summary>
        /// Tests if the mapping has cached values.
        /// </summary>
        /// <param name="mapping"></param>
        /// <returns></returns>
        public bool HasCachedValues(IPropertyMapping mapping)
        {
            return Cache.ContainsKey(mapping);
        }

        /// <summary>
        /// Tests if the mapping has a certain cached values.
        /// </summary>
        /// <param name="mapping"></param>
        /// <param name="uri"></param>
        /// <returns></returns>
        public bool HasCachedValues(IPropertyMapping mapping, UriRef uri)
        {
            return Cache.ContainsKey(mapping) ? Cache[mapping].Contains(uri) : false;
        }

        /// <summary>
        /// 
        /// </summary>
        /// <param name="uri"></param>
        /// <returns></returns>
        public bool HasCachedValue(UriRef uri)
        {
            return Cache.Values.Any(set => set.Contains(uri));
        }

        /// <summary>
        /// Forgets the links waiting to be loaded into a mapping, because its value was replaced.
        /// </summary>
        public void Remove(IPropertyMapping mapping)
        {
            Cache.Remove(mapping);
        }

        /// <summary>
        /// Forgets one link waiting to be loaded into a mapping.
        /// </summary>
        public void Remove(IPropertyMapping mapping, UriRef uri)
        {
            if (Cache.TryGetValue(mapping, out HashSet<UriRef> uris) && uris.Remove(uri) && uris.Count == 0)
            {
                Cache.Remove(mapping);
            }
        }

        public IEnumerable<UriRef> ListCachedValues(IPropertyMapping mapping)
        {
            return Cache[mapping];
        }

        #endregion
    }
}
