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

namespace Semiodesk.Trinity
{
    /// <summary>
    /// Exposes the results of a SPARQL query.
    /// </summary>
    /// <remarks>
    /// The accessor has to match the query form — this type does not adapt one form to another, and
    /// calling the wrong one yields an empty result rather than an error:
    ///
    /// <list type="table">
    ///   <item><term>SELECT</term><description><see cref="GetBindings()"/>, or <see cref="GetResources()"/>
    ///   when the projection is shaped so resources can be marshalled from it</description></item>
    ///   <item><term>DESCRIBE / CONSTRUCT</term><description><see cref="GetResources()"/> or its typed
    ///   overloads, or <see cref="GetStatements"/> and <see cref="Write"/> for the triples as they
    ///   are</description></item>
    ///   <item><term>ASK</term><description><see cref="GetAnwser"/></description></item>
    ///   <item><term>any</term><description><see cref="Count"/></description></item>
    /// </list>
    ///
    /// The <c>offset</c>/<c>limit</c> overloads page in the store rather than in memory.
    /// </remarks>
    public interface ISparqlQueryResult : IDisposable
    {
        #region Methods

        /// <summary>
        /// Number of items in the result set.
        /// </summary>
        /// <returns></returns>
        int Count();

        /// <summary>
        /// Enumerate the resource objects in the result.
        /// </summary>
        /// <param name="offset"></param>
        /// <param name="limit"></param>
        /// <returns></returns>
        IEnumerable<Resource> GetResources(int offset = -1, int limit = -1);

        /// <summary>
        /// Enumerate the resource objects of a given type in the result.
        /// </summary>
        /// <typeparam name="T"></typeparam>
        /// <param name="offset"></param>
        /// <param name="limit"></param>
        /// <returns></returns>
        IEnumerable<T> GetResources<T>(int offset = -1, int limit = -1) where T : Resource;

        /// <summary>
        /// Returns the bool value from ASK query forms.
        /// </summary>
        /// <remarks>
        /// The misspelling is preserved from 1.x for source compatibility; it is "answer".
        /// Meaningful only for ASK — other query forms do not produce a boolean.
        /// </remarks>
        /// <returns>True on success, False otherwise.</returns>
        bool GetAnwser();

        /// <summary>
        /// Returns marshalled Resource objects returned from DESCRIBE, CONSTRUCT 
        /// or interpretable SELECT query forms.
        /// </summary>
        /// <returns>An enumeration of Resource objects.</returns>
        IEnumerable<Resource> GetResources();

        /// <summary>
        /// Returns marshalled Resource objects returned from DESCRIBE, CONSTRUCT 
        /// or interpretable SELECT query forms.
        /// </summary>
        /// <param name="type">The type that is required.</param>
        /// <returns>An enumeration of Resource objects.</returns>
        IEnumerable<Resource> GetResources(Type type);

        /// <summary>
        /// Returns marshalled instances of the given Resource type which were 
        /// returned from DESCRIBE, CONSTRUCT or interpretable SELECT query forms.
        /// </summary>
        /// <typeparam name="T">The Resource type object.</typeparam>
        /// <returns>An enumeration of instances of the given type.</returns>
        IEnumerable<T> GetResources<T>() where T : Resource;

        /// <summary>
        /// Returns a set of bound values (bindings) returned from SELECT query forms.
        /// </summary>
        /// <returns>An enumeration of bound solution variables (BindingSet).</returns>
        IEnumerable<BindingSet> GetBindings();

        /// <summary>
        /// Returns the bindings of a SELECT query, as .NET values or as the exact RDF terms.
        /// </summary>
        /// <remarks>
        /// <para>
        /// An exact term is one of four types, and nothing about it is converted:
        /// </para>
        /// <list type="table">
        ///   <item><term><see cref="UriRef"/></term><description>An IRI, or a blank node if its
        ///   <see cref="UriRef.IsBlankId"/> is set.</description></item>
        ///   <item><term><see cref="string"/></term><description>A literal with neither a datatype nor a
        ///   language, which under RDF 1.1 is an <c>xsd:string</c>. Virtuoso keeps an <c>xsd:string</c> stored
        ///   with its datatype apart from one stored without, so there the former is a
        ///   <see cref="TypedLiteral"/>.</description></item>
        ///   <item><term><see cref="LangString"/></term><description>A literal with a language tag. The tag is
        ///   in lower case; RDF does not tell the two apart.</description></item>
        ///   <item><term><see cref="TypedLiteral"/></term><description>Any other literal, with its text and
        ///   its datatype.</description></item>
        /// </list>
        /// <para>
        /// Each but a blank node can be bound as a query parameter, and is then written as the same term. So a
        /// value can be deleted with <c>DELETE DATA</c>, or copied into another graph, as it is stored
        /// (ADR-0056). A blank node's label means nothing to another query: in a pattern it is a variable, which
        /// matches everything.
        /// </para>
        /// </remarks>
        /// <param name="exactTerms"><c>true</c> for the exact terms, <c>false</c> for the same values as
        /// <see cref="GetBindings()"/>.</param>
        /// <returns>An enumeration of bound solution variables (BindingSet).</returns>
        IEnumerable<BindingSet> GetBindings(bool exactTerms);

        /// <summary>
        /// Returns the triples of a CONSTRUCT or DESCRIBE query, or of a SELECT query that projects a subject,
        /// predicate and object, with their exact RDF terms.
        /// </summary>
        /// <remarks>
        /// The object of a statement is an exact term, as described for <see cref="GetBindings(bool)"/>.
        /// </remarks>
        /// <returns>An enumeration of statements.</returns>
        /// <exception cref="ArgumentException">The query does not return triples.</exception>
        IEnumerable<Statement> GetStatements();

        /// <summary>
        /// Writes the triples <see cref="GetStatements"/> returns to a stream, without converting their values.
        /// </summary>
        /// <remarks>
        /// The text and datatype of a literal are written as they are stored, in every format. Turtle, N3, TriG,
        /// N-Triples and N-Quads write an IRI as the store returned it. RDF/XML and RDF/JSON normalize it, for
        /// example to a lower-case host and without a default port, which makes it another resource to RDF;
        /// <see cref="RdfSerializationFormat.JsonLd"/> does so only for datatypes. Some stores return an IRI
        /// normalized already. For full control, serialize <see cref="GetStatements"/> yourself.
        /// </remarks>
        /// <param name="stream">The stream to write to.</param>
        /// <param name="format">The serialization format.</param>
        /// <param name="leaveOpen">Set this to true to leave the stream open.</param>
        /// <exception cref="ArgumentException">The query does not return triples.</exception>
        void Write(Stream stream, RdfSerializationFormat format, bool leaveOpen = false);

        #endregion
    }
}
