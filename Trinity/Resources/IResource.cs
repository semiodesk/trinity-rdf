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
using System.Globalization;
using System.Collections.Generic;

namespace Semiodesk.Trinity
{
    /// <summary>
    /// This interface encapsulates the access to the methods of a RDF resource.
    /// </summary>
    public interface IResource : IDisposable, ITransactional
    {
        #region Properties

        /// <summary>
        /// Uniform Resource Identifier (URI).
        /// </summary>
        UriRef Uri { get; set; }

        /// <summary>
        /// Model from which the resource was instantiated.
        /// </summary>
        IModel Model { get; }

        /// <summary>
        /// Indicates that this resource is not writable, thus Commit() is illegal.
        /// </summary>
        bool IsReadOnly { get; }

        /// <summary>
        /// Indicates if the resources has been disposed.
        /// </summary>
        bool IsDisposed { get; set; }

        #endregion

        #region Methods

        /// <summary>
        /// Adds a new property with the given value to the resource.
        /// </summary>
        /// <param name="property">Property the value should be associated with.</param>
        /// <param name="value">A instance of IResource.</param>
        void AddProperty(Property property, IResource value);

        /// <summary>
        /// Adds a new property with the given value to the resource.
        /// </summary>
        /// <param name="property">Property the value should be associated with.</param>
        /// <param name="value">A string literal.</param>
        void AddProperty(Property property, string value);

        /// <summary>
        /// Adds a new property with the given value to the resource.
        /// </summary>
        /// <param name="property">Property the value should be associated with.</param>
        /// <param name="value">A string literal.</param>
        /// <param name="language">The culture of the string literal.</param>
        void AddProperty(Property property, string value, CultureInfo language);

        /// <summary>
        /// Adds a new property with the given value to the resource.
        /// </summary>
        /// <param name="property">Property the value should be associated with.</param>
        /// <param name="value">A string literal.</param>
        /// <param name="language">The language of the string literal.</param>
        void AddProperty(Property property, string value, string language);

        /// <summary>
        /// Adds a new property with the given value to the resource.
        /// </summary>
        /// <param name="property">Property the value should be associated with.</param>
        /// <param name="value">A 16-bit integer value.</param>
        void AddProperty(Property property, Int16 value);

        /// <summary>
        /// Adds a new property with the given value to the resource.
        /// </summary>
        /// <param name="property">Property the value should be associated with.</param>
        /// <param name="value">A 32-bit integer value.</param>
        void AddProperty(Property property, Int32 value);

        /// <summary>
        /// Adds a new property with the given value to the resource.
        /// </summary>
        /// <param name="property">Property the value should be associated with.</param>
        /// <param name="value">A 64-bit integer value.</param>
        void AddProperty(Property property, Int64 value);

        /// <summary>
        /// Adds a new property with the given value to the resource.
        /// </summary>
        /// <param name="property">Property the value should be associated with.</param>
        /// <param name="value">A 16-bit unsigned integer value.</param>
        void AddProperty(Property property, UInt16 value);

        /// <summary>
        /// Adds a new property with the given value to the resource.
        /// </summary>
        /// <param name="property">Property the value should be associated with.</param>
        /// <param name="value">A 32-bit unsigned integer value.</param>
        void AddProperty(Property property, UInt32 value);

        /// <summary>
        /// Adds a new property with the given value to the resource.
        /// </summary>
        /// <param name="property">Property the value should be associated with.</param>
        /// <param name="value">A 64-bit unsigned integer value.</param>
        void AddProperty(Property property, UInt64 value);

        /// <summary>
        /// Adds a new property with the given value to the resource.
        /// </summary>
        /// <param name="property">Property the value should be associated with.</param>
        /// <param name="value">A single precision float value.</param>
        void AddProperty(Property property, float value);

        /// <summary>
        /// Adds a new property with the given value to the resource.
        /// </summary>
        /// <param name="property">Property the value should be associated with.</param>
        /// <param name="value">A double precision float value.</param>
        void AddProperty(Property property, double value);

        /// <summary>
        /// Adds a new property with the given value to the resource.
        /// </summary>
        /// <param name="property">Property the value should be associated with.</param>
        /// <param name="value">A decimal value.</param>
        void AddProperty(Property property, decimal value);

        /// <summary>
        /// Adds a new property with the given value to the resource.
        /// </summary>
        /// <param name="property">Property the value should be associated with.</param>
        /// <param name="value">A boolean value.</param>
        void AddProperty(Property property, bool value);

        /// <summary>
        /// Adds a new property with the given value to the resource.
        /// </summary>
        /// <param name="property">Property the value should be associated with.</param>
        /// <param name="value">A datetime value.</param>
        void AddProperty(Property property, DateTime value);

        /// <summary>
        /// Adds a new property with the given value to the resource.
        /// </summary>
        /// <param name="property">Property the value should be associated with.</param>
        /// <param name="value">A timespan value.</param>
        void AddProperty(Property property, TimeSpan value);

        /// <summary>
        /// Adds a new property with the given value to the resource.
        /// </summary>
        /// <param name="property">Property the value should be associated with.</param>
        /// <param name="value">Arbitrary data in form of a byte array.</param>
        void AddProperty(Property property, byte[] value);

        /// <summary>
        /// Adds a new property with the given value to the resource.
        /// </summary>
        /// <param name="property">Property the value should be associated with.</param>
        /// <param name="value">An Uri.</param>
        void AddProperty(Property property, Uri value);

        /// <summary>
        /// Adds a new property with the given <c>xsd:anyURI</c> literal to the resource.
        /// </summary>
        /// <param name="property">Property the value should be associated with.</param>
        /// <param name="value">An anyURI literal; unlike a <see cref="Uri"/>, it is written as a literal.</param>
        void AddProperty(Property property, AnyUri value);

        /// <summary>
        /// Adds a new property with a literal of a given text and datatype to the resource.
        /// </summary>
        /// <param name="property">Property the value should be associated with.</param>
        /// <param name="value">A literal, written exactly as given.</param>
        void AddProperty(Property property, TypedLiteral value);

        /// <summary>
        /// Adds a new property with the given <c>xsd:byte</c> value to the resource.
        /// </summary>
        /// <param name="property">Property the value should be associated with.</param>
        /// <param name="value">A signed byte.</param>
        void AddProperty(Property property, sbyte value);

        /// <summary>
        /// Adds a new property with the given <c>xsd:unsignedByte</c> value to the resource.
        /// </summary>
        /// <param name="property">Property the value should be associated with.</param>
        /// <param name="value">An unsigned byte.</param>
        void AddProperty(Property property, byte value);

        /// <summary>
        /// Removes an associated property from the resource.
        /// </summary>
        /// <param name="property">Property the given value is associated with.</param>
        /// <param name="value">An IResource instance.</param>
        void RemoveProperty(Property property, IResource value);

        /// <summary>
        /// Removes an associated property from the resource.
        /// </summary>
        /// <param name="property">Property the given value is associated with.</param>
        /// <param name="value">A instance of IResource.</param>
        void RemoveProperty(Property property, string value);

        /// <summary>
        /// Removes an associated property from the resource.
        /// </summary>
        /// <param name="property">Property the given value is associated with.</param>
        /// <param name="value">A string literal.</param>
        /// <param name="language">The culture of the string</param>
        void RemoveProperty(Property property, string value, CultureInfo language);


        /// <summary>
        /// Removes an associated property from the resource.
        /// </summary>
        /// <param name="property">Property the given value is associated with.</param>
        /// <param name="value">A string literal.</param>
        /// <param name="language">The language of the string.</param>
        void RemoveProperty(Property property, string value, string language);

        /// <summary>
        /// Removes an associated property from the resource.
        /// </summary>
        /// <param name="property">Property the given value is associated with.</param>
        /// <param name="value">A 16-bit integer value.</param>
        void RemoveProperty(Property property, Int16 value);

        /// <summary>
        /// Removes an associated property from the resource.
        /// </summary>
        /// <param name="property">Property the given value is associated with.</param>
        /// <param name="value">A 32-bit integer value.</param>
        void RemoveProperty(Property property, Int32 value);

        /// <summary>
        /// Removes an associated property from the resource.
        /// </summary>
        /// <param name="property">Property the given value is associated with.</param>
        /// <param name="value">A 64-bit integer value.</param>
        void RemoveProperty(Property property, Int64 value);

        /// <summary>
        /// Removes an associated property from the resource.
        /// </summary>
        /// <param name="property">Property the given value is associated with.</param>
        /// <param name="value">A 16-bit unsigned integer value.</param>
        void RemoveProperty(Property property, UInt16 value);

        /// <summary>
        /// Removes an associated property from the resource.
        /// </summary>
        /// <param name="property">Property the given value is associated with.</param>
        /// <param name="value">A 32-bit unsigned integer value.</param>
        void RemoveProperty(Property property, UInt32 value);

        /// <summary>
        /// Removes an associated property from the resource.
        /// </summary>
        /// <param name="property">Property the given value is associated with.</param>
        /// <param name="value">A 64-bit unsigned integer value.</param>
        void RemoveProperty(Property property, UInt64 value);

        /// <summary>
        /// Removes an associated property from the resource.
        /// </summary>
        /// <param name="property">Property the given value is associated with.</param>
        /// <param name="value">A single precision float value.</param>
        void RemoveProperty(Property property, float value);

        /// <summary>
        /// Removes an associated property from the resource.
        /// </summary>
        /// <param name="property">Property the given value is associated with.</param>
        /// <param name="value">A double precision float value.</param>
        void RemoveProperty(Property property, double value);

        /// <summary>
        /// Removes an associated property from the resource.
        /// </summary>
        /// <param name="property">Property the given value is associated with.</param>
        /// <param name="value">A decimal value.</param>
        void RemoveProperty(Property property, decimal value);

        /// <summary>
        /// Removes an associated property from the resource.
        /// </summary>
        /// <param name="property">Property the given value is associated with.</param>
        /// <param name="value">A blooean value.</param>
        void RemoveProperty(Property property, bool value);

        /// <summary>
        /// Removes an associated property from the resource.
        /// </summary>
        /// <param name="property">Property the given value is associated with.</param>
        /// <param name="value">A date value.</param>
        void RemoveProperty(Property property, DateTime value);

        /// <summary>
        /// Removes an associated property from the resource.
        /// </summary>
        /// <param name="property">Property the given value is associated with.</param>
        /// <param name="value">Arbitrary data in form of a byte array.</param>
        void RemoveProperty(Property property, byte[] value);

        /// <summary>
        /// Removes an associated property from the resource.
        /// </summary>
        /// <param name="property">Property the given value is associated with.</param>
        /// <param name="value">An Uri.</param>
        void RemoveProperty(Property property, Uri value);

        /// <summary>
        /// Removes an associated <c>xsd:anyURI</c> literal from the resource.
        /// </summary>
        /// <param name="property">Property the given value is associated with.</param>
        /// <param name="value">An anyURI literal.</param>
        void RemoveProperty(Property property, AnyUri value);

        /// <summary>
        /// Removes an associated literal of a given text and datatype from the resource.
        /// </summary>
        /// <param name="property">Property the given value is associated with.</param>
        /// <param name="value">A literal.</param>
        void RemoveProperty(Property property, TypedLiteral value);

        /// <summary>
        /// Removes an associated <c>xsd:byte</c> value from the resource.
        /// </summary>
        /// <param name="property">Property the given value is associated with.</param>
        /// <param name="value">A signed byte.</param>
        void RemoveProperty(Property property, sbyte value);

        /// <summary>
        /// Removes an associated <c>xsd:unsignedByte</c> value from the resource.
        /// </summary>
        /// <param name="property">Property the given value is associated with.</param>
        /// <param name="value">An unsigned byte.</param>
        void RemoveProperty(Property property, byte value);

        /// <summary>
        /// Indicates if the resource has at least one property of the given type.
        /// </summary>
        /// <param name="property"></param>
        /// <returns>True on success, False otherwise.</returns>
        bool HasProperty(Property property);

        /// <summary>
        /// Indicates if the resource has a property with the given value.
        /// </summary>
        /// <param name="property"></param>
        /// <param name="value"></param>
        /// <returns>True on success, False otherwise.</returns>
        bool HasProperty(Property property, object value);

        /// <summary>
        /// Indicates if the resource has a property with the given translated string value.
        /// </summary>
        /// <param name="property"></param>
        /// <param name="value"></param>
        /// <param name="language"></param>
        /// <returns>True on success, False otherwise.</returns>
        bool HasProperty(Property property, string value, CultureInfo language);

        /// <summary>
        /// Indicates if the resource has a property with the given translated string value.
        /// </summary>
        /// <param name="property"></param>
        /// <param name="value"></param>
        /// <param name="language"></param>
        /// <returns>True on success, False otherwise.</returns>
        bool HasProperty(Property property, string value, string language);

        /// <summary>
        /// Enumerates all properties associated with this resource.
        /// </summary>

        /// <returns></returns>
        IEnumerable<Property> ListProperties();

        /// <summary>
        /// Enumerates all properties associated with this resource in form 
        /// of a tuple mapping properties to their corresponding values.
        /// </summary>
        /// <param name="forSerialization">Only return values which should be serialized.</param>
        /// <returns></returns>
        IEnumerable<Tuple<Property, object>> ListValues(bool forSerialization = false);


        /// <summary>
        /// Enumerates all property values associated with this resource.
        /// </summary>
        /// <param name="property"></param>
        /// <returns></returns>
        IEnumerable<object> ListValues(Property property);

        /// <summary>
        /// Lists the distinct language tags carried by any value of the given property.
        /// </summary>
        /// <remarks>
        /// The direct answer to "which languages does this resource have?", which the previous design
        /// could not give from the mapped surface at all (ADR-0048).
        /// </remarks>
        /// <param name="property">A RDF property.</param>
        /// <returns>The language tags, ordered. Empty when no value carries one.</returns>
        IEnumerable<string> ListLanguages(Property property);

        /// <summary>
        /// Lists the distinct language tags carried by any value of this resource.
        /// </summary>
        /// <returns>The language tags, ordered. Empty when no value carries one.</returns>
        IEnumerable<string> ListLanguages();

        /// <summary>
        /// Gets the value of a uniquely asserted property.
        /// </summary>
        /// <param name="property">A RDF property.</param>
        /// <returns></returns>
        object GetValue(Property property);

        /// <summary>
        /// Gets the value of a uniquely asserted property.
        /// </summary>
        /// <param name="property">A RDF property.</param>
        /// <param name="defaultValue">Specifies a default value that should be returned if no value exists.</param>
        /// <returns></returns>
        object GetValue(Property property, object defaultValue);

        #endregion
    }
}
