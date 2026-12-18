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
using System.ComponentModel;
using System.Linq;
using System.Text;
using System.Xml;
using System.Globalization;
using VDS.RDF;

namespace Semiodesk.Trinity
{
    /// <summary>
    /// Provides functionality for the serialization and deserialization of .NET 
    /// objects to XML Schema encoded strings.
    /// </summary>
    public class XsdTypeMapper
    {
        #region Fields

        /// <summary>
        /// XSD URI vocabulary.
        /// </summary>
        private struct Xsd
        {
            //static string Prefix = "xsd";
            public static string _namespace = "http://www.w3.org/2001/XMLSchema#";
            public static Uri ns = new Uri("http://www.w3.org/2001/XMLSchema");
            public static Uri datetime = new Uri(ns, "#dateTime");
            public static Uri date = new Uri(ns, "#date");
            public static Uri duration = new Uri(ns, "#duration");
            public static Uri base64Binary = new Uri(ns, "#base64Binary");
            public static Uri boolean = new Uri(ns, "#boolean");
            public static Uri _double = new Uri(ns, "#double");
            public static Uri _float = new Uri(ns, "#float");
            public static Uri _short = new Uri(ns, "#short");
            public static Uri _int = new Uri(ns, "#int");
            public static Uri integer = new Uri(ns, "#integer");
            public static Uri _long = new Uri(ns, "#long");
            public static Uri _ushort = new Uri(ns, "#unsignedShort");
            public static Uri _uint = new Uri(ns, "#unsignedInt");
            public static Uri _ulong = new Uri(ns, "#unsignedLong");
            public static Uri _decimal = new Uri(ns, "#decimal");
            public static Uri nonNegativeInteger = new Uri(ns, "#nonNegativeInteger");
            public static Uri anyUri = new Uri(ns, "#anyURI");
            public static Uri _byte = new Uri(ns, "#byte");
            public static Uri _ubyte = new Uri(ns, "#unsignedByte");
            public static Uri time = new Uri(ns, "#time");
            public static Uri _string = new Uri(ns, "#string");
        }

        /// <summary>
        /// Maps .NET types to XSD type URIs.
        /// </summary>
        protected static Dictionary<Type, Uri> NativeToXsd = new Dictionary<Type, Uri>()
        {
            {typeof(sbyte), Xsd._byte},
            {typeof(byte), Xsd._ubyte},
            {typeof(Int16), Xsd._short},
            {typeof(Int32), Xsd._int},
            {typeof(Int64), Xsd._long},
            {typeof(UInt16), Xsd._ushort},
            {typeof(UInt32), Xsd._uint},
            {typeof(UInt64), Xsd._ulong},
            {typeof(DateTime), Xsd.datetime},
            {typeof(TimeSpan), Xsd.duration},
            {typeof(byte[]), Xsd.base64Binary},
            {typeof(bool), Xsd.boolean},
            {typeof(decimal), Xsd._decimal},
            {typeof(double), Xsd._double},
            {typeof(float), Xsd._float},
            {typeof(AnyUri), Xsd.anyUri},
#if NET6_0_OR_GREATER
            {typeof(DateOnly), Xsd.date},
            {typeof(TimeOnly), Xsd.time},
#endif
        };

        /// <summary>
        /// Maps XSD type URIs to .NET types.
        /// </summary>
        protected static Dictionary<string, Type> XsdToNative = new Dictionary<string, Type>()
        {
            
            {Xsd.nonNegativeInteger.AbsoluteUri, typeof(UInt64)},
            {Xsd._byte.AbsoluteUri, typeof(sbyte)},
            {Xsd._ubyte.AbsoluteUri, typeof(byte)},
            {Xsd._short.AbsoluteUri, typeof(Int16)},
            {Xsd._int.AbsoluteUri, typeof(Int32)},
            {Xsd._long.AbsoluteUri, typeof(Int64)},
            {Xsd._ushort.AbsoluteUri, typeof(UInt16)},
            {Xsd._uint.AbsoluteUri, typeof(UInt32)},
            {Xsd._ulong.AbsoluteUri, typeof(UInt64)},
            {Xsd.datetime.AbsoluteUri,typeof(DateTime) },
            {Xsd.duration.AbsoluteUri,typeof(TimeSpan) },
            {Xsd.boolean.AbsoluteUri, typeof(bool)},
            {Xsd._decimal.AbsoluteUri, typeof(decimal)},
            {Xsd._double.AbsoluteUri, typeof(double)},
            {Xsd._float.AbsoluteUri, typeof(float)},
            {Xsd.base64Binary.AbsoluteUri, typeof(byte[])},
            {Xsd.anyUri.AbsoluteUri, typeof(AnyUri)},
#if NET6_0_OR_GREATER
            {Xsd.date.AbsoluteUri, typeof(DateOnly)},
            {Xsd.time.AbsoluteUri, typeof(TimeOnly)},
#endif
        };

        /// <summary>
        /// Maps .NET types to object serialization delegates.
        /// </summary>
        protected static Dictionary<Type, ObjectSerializationDelegate> Serializers = new Dictionary<Type, ObjectSerializationDelegate>()
        {
            {typeof(sbyte), SerializeSByte},
            {typeof(byte), SerializeByte},
            {typeof(Int16), SerializeInt16},
            {typeof(Int32), SerializeInt32},
            {typeof(Int64), SerializeInt64},
            {typeof(UInt16), SerializeUInt16},
            {typeof(UInt32), SerializeUInt32},
            {typeof(UInt64), SerializeUInt64},
            {typeof(DateTime), SerializeDateTime},
            {typeof(TimeSpan), SerializeTimeSpan},
            {typeof(bool), SerializeBool},
            {typeof(decimal), SerializeDecimal},
            {typeof(double), SerializeDouble},
            {typeof(float), SerializeSingle},
            {typeof(IResource), SerializeIResource},
            {typeof(IModel), SerializeIResource},
            {typeof(string), SerializeString},
            {typeof(LangString), SerializeLangString},
            {typeof(Uri), SerializeUri},
            {typeof(AnyUri), SerializeAnyUri},
            {typeof(byte[]), SerializeByteArray},
#if NET6_0_OR_GREATER
            {typeof(DateOnly), SerializeDate},
            {typeof(TimeOnly), SerializeTime},
#endif
        };

        /// <summary>
        /// Maps XSD type URIs to object deserialization delegates.
        /// </summary>
        static Dictionary<string, ObjectDeserializationDelegate> Deserializers = new Dictionary<string, ObjectDeserializationDelegate>()
        {
            {Xsd._string.AbsoluteUri, DeserializeString},
            {Xsd._byte.AbsoluteUri, DeserializeSByte},
            {Xsd._ubyte.AbsoluteUri, DeserializeByte},
            {Xsd._short.AbsoluteUri, DeserializeInt16},
            {Xsd._int.AbsoluteUri, DeserializeInt32},
            {Xsd._long.AbsoluteUri, DeserializeInt64},
            {Xsd._ushort.AbsoluteUri, DeserializeUInt16},
            {Xsd._uint.AbsoluteUri, DeserializeUInt32},
            {Xsd._ulong.AbsoluteUri, DeserializeUInt64},
            {Xsd.nonNegativeInteger.AbsoluteUri, DeserializeUInt64},
            {Xsd.integer.AbsoluteUri, DeserializeInteger},
            {Xsd.datetime.AbsoluteUri, DeserializeDateTime},
            {Xsd.date.AbsoluteUri, DeserializeDate},
#if NET6_0_OR_GREATER
            {Xsd.time.AbsoluteUri, DeserializeTime},
#endif
            {Xsd.duration.AbsoluteUri, DeserializeTimeSpan},
            {Xsd.boolean.AbsoluteUri, DeserializeBool},
            {Xsd._decimal.AbsoluteUri, DeserializeDecimal},
            {Xsd._double.AbsoluteUri, DeserializeDouble},
            {Xsd._float.AbsoluteUri, DeserializeSingle},
            {"http://www.w3.org/1999/02/22-rdf-syntax-ns#resource", DeserializeResource},
            {Xsd.base64Binary.AbsoluteUri, DeserializeByteArray},
            {Xsd.anyUri.AbsoluteUri, DeserializeAnyUri},
        };

        #endregion

        #region Methods

        /// <summary>
        /// Finds the nearest ancestor of <paramref name="type"/> that is a key in
        /// <paramref name="registry"/>, or <c>null</c> if there is none.
        /// </summary>
        /// <remarks>
        /// The type registries below are keyed on exact type identity, which silently excludes every
        /// subclass. That made <see cref="UriRef"/> -- the type ADR-0025 tells callers to prefer for
        /// resource identity -- unserializable, because <c>obj.GetType()</c> returns the subclass.
        /// Walking to the registered base type fixes that for any present or future subclass, rather
        /// than for <see cref="UriRef"/> specifically.
        /// </remarks>
        private static Type ResolveRegisteredType<TValue>(Type type, Dictionary<Type, TValue> registry)
        {
            for (Type candidate = type; candidate != null; candidate = candidate.BaseType)
            {
                if (registry.ContainsKey(candidate))
                {
                    return candidate;
                }
            }

            return null;
        }

        /// <summary>
        /// Provides the XML Schema type URI for a given .NET type.
        /// </summary>
        /// <param name="type">A .NET type object.</param>
        /// <returns>A XML Schema type URI.</returns>
        public static Uri GetXsdTypeUri(Type type)
        {
            Type registered = ResolveRegisteredType(type, NativeToXsd);

            // Indexing with the original type when nothing matched keeps the KeyNotFoundException
            // callers already handle, and keeps it naming the type that was actually asked for.
            return NativeToXsd[registered ?? type];
        }

        /// <summary>
        /// Indicates if there is a registered XML Schema type URI for the given .NET type.
        /// </summary>
        /// <param name="type">A .NET type object.</param>
        /// <returns><c>true</c> if there is a XML schema type, <c>false</c> otherwise.</returns>
        public static bool HasXsdTypeUri(Type type)
        {
            return ResolveRegisteredType(type, NativeToXsd) != null;
        }

        /// <summary>
        /// Provides the XML Schema type URI for a given .NET type.
        /// </summary>
        /// <param name="uri">A xsd type uri.</param>
        /// <returns>A XML Schema type URI.</returns>
        public static Type GetTypeFromXsd(Uri uri)
        {
            return XsdToNative[uri.AbsoluteUri];
        }

        #endregion

        #region Serialization

        /// <summary>
        /// The object serialization delegate
        /// </summary>
        /// <param name="obj"></param>
        /// <returns></returns>
        public delegate string ObjectSerializationDelegate(object obj);

        /// <summary>
        /// Serializes an object to an XML Schema encoded string.
        /// </summary>
        /// <param name="obj"></param>
        /// <returns></returns>
        public static string SerializeObject(object obj)
        {
            Type type = obj.GetType();
            Type registered = ResolveRegisteredType(type, Serializers);

            if (registered != null)
            {
                return Serializers[registered](obj);
            }
            else if (type.GetInterface("IResource") != null)
            {
                return SerializeObject(obj, typeof(IResource));
            }
            else
            {
                string msg = string.Format("No serialiser availabe for object of type {0}.", obj.GetType());
                throw new ArgumentException(msg);
            }
        }

        /// <summary>
        /// Serializes an object forcd to a given type to an XML Schema encoded string.
        /// </summary>
        /// <param name="obj"></param>
        /// <param name="type"></param>
        /// <returns></returns>
        public static string SerializeObject(object obj, Type type)
        {
            return Serializers[type](obj);
        }

        /// <summary>
        /// Serialize an IResource
        /// </summary>
        /// <param name="obj"></param>
        /// <returns></returns>
        public static string SerializeIResource(object obj)
        {

            if (obj is IResource resource)
            {
                // The .NET Uri class makes the host lower case, this is a problem for OpenLink Virtuoso
                return resource.Uri.OriginalString.ToString();
            }
            else
            {
                throw new ArgumentException("Argument 1 must be of type Semiodesk.Trinity.IResource");
            }
        }

        /// <summary>
        /// Serialize an Uri
        /// </summary>
        /// <param name="obj"></param>
        /// <returns></returns>
        public static string SerializeUri(object obj)
        {
            Uri uri = obj as Uri;

            if (uri != null)
            {
                return uri.OriginalString;
            }
            else
            {
                throw new ArgumentException("Argument 1 must be of type System.Uri");
            }
        }

        /// <summary>
        /// Serialize a string to its lexical form, which is the string itself.
        /// </summary>
        /// <remarks>
        /// Unquoted, like every other serializer here: these produce lexical forms, and the literal's
        /// syntax is <c>SparqlSerializer.SerializeString</c>'s to decide (ADR-0052). This used to return
        /// the value between quotes, unescaped, so a typed literal built from a string stored the quotes
        /// as part of its lexical form.
        /// </remarks>
        /// <param name="obj"></param>
        /// <returns></returns>
        public static string SerializeString(object obj)
        {
            return obj.ToString();
        }

        /// <summary>
        /// Serialize a language-tagged literal to its lexical form.
        /// </summary>
        /// <remarks>
        /// The tag is not emitted here. A literal's lexical form and its tag are written separately -
        /// <c>SparqlSerializer.SerializeTranslatedString</c> appends the <c>@lang</c> - so this returns the
        /// value alone, as the two serializers it replaced did. Unlike them it cannot lose the tag, because
        /// the tag never reaches this method: the previous <c>Tuple&lt;string,CultureInfo&gt;</c> serializer
        /// silently discarded a culture that no caller could recover (ADR-0048).
        /// </remarks>
        /// <param name="obj">A <see cref="LangString"/>.</param>
        /// <returns>The lexical form.</returns>
        public static string SerializeLangString(object obj)
        {
            if (obj is LangString langString)
            {
                return langString.Value;
            }
            else
            {
                throw new ArgumentException("Argument 1 must be of type Semiodesk.Trinity.LangString");
            }
        }

        /// <summary>
        /// Serialize a DateTime
        /// </summary>
        /// <param name="obj"></param>
        /// <returns></returns>
        public static string SerializeDateTime(object obj)
        {
            return XmlConvert.ToString((DateTime)obj, XmlDateTimeSerializationMode.Utc).ToString();
        }

#if NET6_0_OR_GREATER
        /// <summary>
        /// Serialize a DateOnly to the lexical form of an <c>xsd:date</c>.
        /// </summary>
        /// <param name="obj">A <c>DateOnly</c>.</param>
        /// <returns>The date as <c>yyyy-MM-dd</c>.</returns>
        public static string SerializeDate(object obj)
        {
            return ((DateOnly)obj).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// Serialize a TimeOnly to the lexical form of an <c>xsd:time</c>.
        /// </summary>
        /// <param name="obj">A <c>TimeOnly</c>.</param>
        /// <returns>The time as <c>HH:mm:ss</c>, with a fraction only if there is one, and no zone.</returns>
        public static string SerializeTime(object obj)
        {
            return ((TimeOnly)obj).ToString("HH:mm:ss.FFFFFFF", CultureInfo.InvariantCulture);
        }
#endif

        /// <summary>
        /// Serialize a TimeSpan
        /// </summary>
        /// <param name="obj"></param>
        /// <returns></returns>
        public static string SerializeTimeSpan(object obj)
        {
            return XmlConvert.ToString((TimeSpan)obj).ToString();
        }


        /// <summary>
        /// Serialize a byte array
        /// </summary>
        /// <param name="obj"></param>
        /// <returns></returns>
        public static string SerializeByteArray(object obj)
        {

            if (obj is byte[] array)
            {
                return Convert.ToBase64String(array);
            }
            else
            {
                throw new ArgumentException("Argument 1 must be of type byte[]");
            }
        }

        /// <summary>
        /// Serialize a bool
        /// </summary>
        /// <param name="obj"></param>
        /// <returns></returns>
        public static string SerializeBool(object obj)
        {
            return XmlConvert.ToString((bool)obj).ToString();
        }

        /// <summary>
        /// Serialize an sbyte, the .NET type of an <c>xsd:byte</c>.
        /// </summary>
        /// <param name="obj">An <see cref="sbyte"/>.</param>
        /// <returns>The lexical form.</returns>
        public static string SerializeSByte(object obj)
        {
            return XmlConvert.ToString((sbyte)obj);
        }

        /// <summary>
        /// Serialize a byte, the .NET type of an <c>xsd:unsignedByte</c>.
        /// </summary>
        /// <param name="obj">A <see cref="byte"/>.</param>
        /// <returns>The lexical form.</returns>
        public static string SerializeByte(object obj)
        {
            return XmlConvert.ToString((byte)obj);
        }

        /// <summary>
        /// Serialize an Int16
        /// </summary>
        /// <param name="obj"></param>
        /// <returns></returns>
        public static string SerializeInt16(object obj)
        {
            return XmlConvert.ToString((Int16)obj).ToString();
        }

        /// <summary>
        /// Serialize an Int32
        /// </summary>
        /// <param name="obj"></param>
        /// <returns></returns>
        public static string SerializeInt32(object obj)
        {
            return XmlConvert.ToString((Int32)obj).ToString();
        }

        /// <summary>
        /// Serialize an Int64
        /// </summary>
        /// <param name="obj"></param>
        /// <returns></returns>
        public static string SerializeInt64(object obj)
        {
            return XmlConvert.ToString((Int64)obj).ToString();
        }

        /// <summary>
        /// Serialize an Uint16
        /// </summary>
        /// <param name="obj"></param>
        /// <returns></returns>
        public static string SerializeUInt16(object obj)
        {
            return XmlConvert.ToString((UInt16)obj).ToString();
        }

        /// <summary>
        /// Serialize an Uint32
        /// </summary>
        /// <param name="obj"></param>
        /// <returns></returns>
        public static string SerializeUInt32(object obj)
        {
            return XmlConvert.ToString((UInt32)obj).ToString();
        }

        /// <summary>
        /// Serialize an Uint64
        /// </summary>
        /// <param name="obj"></param>
        /// <returns></returns>
        public static string SerializeUInt64(object obj)
        {
            return XmlConvert.ToString((UInt64)obj).ToString();
        }

        /// <summary>
        /// Serialize a decimal
        /// </summary>
        /// <param name="obj"></param>
        /// <returns></returns>
        public static string SerializeDecimal(object obj)
        {
            return XmlConvert.ToString((Decimal)obj).ToString();
        }

        /// <summary>
        /// Serialize a double
        /// </summary>
        /// <param name="obj"></param>
        /// <returns></returns>
        public static string SerializeDouble(object obj)
        {
            return XmlConvert.ToString((double)obj).ToString();
        }

        /// <summary>
        /// Serialize a float
        /// </summary>
        /// <param name="obj"></param>
        /// <returns></returns>
        public static string SerializeSingle(object obj)
        {
            return XmlConvert.ToString((float)obj).ToString();
        }

        #endregion

        #region Deserialization

        /// <summary>
        /// Deserialization delegate, format for deserialization functions. 
        /// </summary>
        /// <param name="str"></param>
        /// <returns></returns>
        public delegate object ObjectDeserializationDelegate(string str);

        /// <summary>
        /// Deserialize string, nothing to do.
        /// </summary>
        /// <param name="str">The string</param>
        /// <returns>The string</returns>
        public static object DeserializeString(string str)
        {
            return str;
        }

        /// <summary>
        /// Reads a literal, given its text and datatype, into the .NET type that holds it.
        /// </summary>
        /// <param name="str">The text of the literal.</param>
        /// <param name="typeUri">The datatype of the literal.</param>
        /// <returns>The value, or a <see cref="TypedLiteral"/> if no .NET type holds it.</returns>
        /// <remarks>
        /// <para>
        /// A datatype with no .NET type, and text its datatype cannot be read from - out of range, or
        /// malformed - both come back as a <see cref="TypedLiteral"/>. The first used to be a plain string,
        /// which is written back as an <c>xsd:string</c>; the second threw, and because every value of a
        /// query passes through here, one such literal failed the whole read (ADR-0053, ADR-0056).
        /// </para>
        /// <para>
        /// A datatype that cannot be written into SPARQL is the exception and still reads as a string. The
        /// commit snapshot serializes every value of a resource on read, so a literal holding one would make
        /// its resource unreadable.
        /// </para>
        /// </remarks>
        public static object DeserializeString(string str, Uri typeUri)
        {
            if (Deserializers.TryGetValue(typeUri.OriginalString, out var deserialize))
            {
                try
                {
                    return deserialize(str);
                }
                catch (FormatException) { }
                catch (OverflowException) { }
            }

            return SparqlSerializer.IsWritableIriRef(typeUri) ? new TypedLiteral(str, typeUri) : (object)str;
        }

        /// <summary>
        /// Reads a stored RDF term into the .NET value it is read as.
        /// </summary>
        /// <remarks>
        /// The second half of reading: a store's result reader turns what its driver returned into the exact
        /// term, and this turns that into a value, so every store decides it alike. Public because the store
        /// adapters are separate assemblies (ADR-0056).
        /// </remarks>
        /// <param name="term">A <see cref="TypedLiteral"/>, or any other term, which is its own value.</param>
        /// <returns>The value.</returns>
        [EditorBrowsable(EditorBrowsableState.Never)]
        public static object DeserializeTerm(object term)
        {
            return term is TypedLiteral literal ? DeserializeString(literal.Value, literal.Datatype) : term;
        }

        /// <summary>
        /// Indicates whether a term is what Trinity itself writes for a value.
        /// </summary>
        /// <remarks>
        /// Asked once per literal read, so it compares the parts instead of serializing both.
        /// </remarks>
        /// <param name="term">A stored term.</param>
        /// <param name="value">The value it was read as.</param>
        /// <returns><c>true</c> if writing the value would write the same term.</returns>
        internal static bool IsWrittenAs(object term, object value)
        {
            if (!(term is TypedLiteral literal) || value is TypedLiteral)
            {
                return term.Equals(value);
            }

            Type type = value.GetType();

            return HasXsdTypeUri(type)
                && string.Equals(GetXsdTypeUri(type).OriginalString, literal.Datatype.OriginalString, StringComparison.Ordinal)
                && string.Equals(SerializeObject(value), literal.Value, StringComparison.Ordinal);
        }

        /// <summary>
        /// Indicates whether a type is the one an <c>xsd:time</c> is read as.
        /// </summary>
        /// <param name="type">A .NET type, or <c>null</c>.</param>
        /// <returns><c>true</c> for <c>TimeOnly</c>, which the netstandard2.0 build does not have.</returns>
        internal static bool IsTime(Type type)
        {
#if NET6_0_OR_GREATER
            return type == typeof(TimeOnly);
#else
            return false;
#endif
        }

        /// <summary>
        /// Indicates whether a <see cref="string"/> member receives the text of a value from the store.
        /// </summary>
        /// <remarks>
        /// True for what had no .NET type before 2.0 and so always reached a <see cref="string"/> as text. A model
        /// declared then keeps reading its <c>xsd:token</c> or <c>xsd:time</c> data (ADR-0056).
        /// </remarks>
        /// <param name="value">The value a literal is read as.</param>
        /// <returns><c>true</c> if a <see cref="string"/> receives its text.</returns>
        internal static bool IsReadAsText(object value)
        {
#if NET6_0_OR_GREATER
            if (value is TimeOnly)
            {
                return true;
            }
#endif
            return value is TypedLiteral || value is byte || value is sbyte;
        }

        /// <summary>
        /// Deserialize an <c>xsd:byte</c>, which is signed.
        /// </summary>
        /// <param name="str">The serialized byte.</param>
        /// <returns>An <see cref="sbyte"/>.</returns>
        public static object DeserializeSByte(string str)
        {
            return XmlConvert.ToSByte(str);
        }

        /// <summary>
        /// Deserialize an <c>xsd:unsignedByte</c>.
        /// </summary>
        /// <param name="str">The serialized byte.</param>
        /// <returns>A <see cref="byte"/>.</returns>
        public static object DeserializeByte(string str)
        {
            return XmlConvert.ToByte(str);
        }

        /// <summary>
        /// Deserialize an int16 from a string.
        /// </summary>
        /// <param name="str">The serialized int16</param>
        /// <returns>An int16</returns>
        public static object DeserializeInt16(string str)
        {
            return XmlConvert.ToInt16(str);
        }

        /// <summary>
        /// Deserialize an int32 from a string.
        /// </summary>
        /// <param name="str">The serialized int32</param>
        /// <returns>a int32 value</returns>
        public static object DeserializeInt32(string str)
        {
            return XmlConvert.ToInt32(str);
        }

        /// <summary>
        /// Deserialize an <c>xsd:integer</c> into the narrowest of <c>Int32</c>, <c>Int64</c> and
        /// <c>decimal</c> that holds it.
        /// </summary>
        /// <remarks>
        /// <c>xsd:integer</c> is unbounded, and any SPARQL client or Turtle file writes a bare
        /// <c>5000000000</c> as one; Oxigraph also turns every integer-derived datatype into it, including
        /// the <c>xsd:long</c> Trinity writes. Reading it as an <c>Int32</c> overflowed (#54). A value that
        /// fits stays an <c>Int32</c>, so what an <c>int</c> property receives does not change, and ADR-0040's
        /// conversion narrows or widens the rest into the declared type. A value beyond <c>decimal</c>
        /// overflows, which <see cref="DeserializeString(string, Uri)"/> turns into a <see cref="TypedLiteral"/>.
        /// </remarks>
        /// <param name="str">The serialized integer.</param>
        /// <returns>An <c>Int32</c>, <c>Int64</c> or <c>decimal</c>.</returns>
        public static object DeserializeInteger(string str)
        {
            if (int.TryParse(str, NumberStyles.Integer, CultureInfo.InvariantCulture, out int i))
            {
                return i;
            }

            if (long.TryParse(str, NumberStyles.Integer, CultureInfo.InvariantCulture, out long l))
            {
                return l;
            }

            return decimal.Parse(str, NumberStyles.Integer, CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// Deserialize an int64 from a string.
        /// </summary>
        /// <param name="str">The serialized int64</param>
        /// <returns>A int64 value</returns>
        public static object DeserializeInt64(string str)
        {
            return XmlConvert.ToInt64(str);
        }

        /// <summary>
        /// Deserialize an uint6 from a string.
        /// </summary>
        /// <param name="str">The serialized int64</param>
        /// <returns>A uint16 value</returns>
        public static object DeserializeUInt16(string str)
        {
            return XmlConvert.ToUInt16(str);
        }

        /// <summary>
        /// Deserialize an int32 from a string.
        /// </summary>
        /// <param name="str">The serialized int32</param>
        /// <returns>A int32 value</returns>
        public static object DeserializeUInt32(string str)
        {
            return XmlConvert.ToUInt32(str);
        }

        /// <summary>
        /// Deserialize an uint64 from a string.
        /// </summary>
        /// <param name="str">The serialized uint64</param>
        /// <returns>A uint64 value</returns>
        public static object DeserializeUInt64(string str)
        {
            return XmlConvert.ToUInt64(str);
        }

        /// <summary>
        /// Deserialize a bool from a string.
        /// </summary>
        /// <param name="str">The serialized bool</param>
        /// <returns>A bool value</returns>
        public static object DeserializeBool(string str)
        {
            return XmlConvert.ToBoolean(str);
        }

        /// <summary>
        /// Deserialize a decimal from a string.
        /// </summary>
        /// <param name="str">The serialized decimal</param>
        /// <returns>A decimal value</returns>
        public static object DeserializeDecimal(string str)
        {
            return XmlConvert.ToDecimal(str);
        }

        /// <summary>
        /// Deserialize a double from a string.
        /// </summary>
        /// <param name="str">The serialized double</param>
        /// <returns>A double value</returns>
        public static object DeserializeDouble(string str)
        {
            return XmlConvert.ToDouble(str);
        }

        /// <summary>
        /// Deserialize a single from a string.
        /// </summary>
        /// <param name="str">The serialized single</param>
        /// <returns>A single value</returns>
        public static object DeserializeSingle(string str)
        {
            return XmlConvert.ToSingle(str);
        }

        /// <summary>
        /// Deserialize a DateTime from a string.
        /// </summary>
        /// <param name="str">The serialized DateTime</param>
        /// <returns>A DateTime value</returns>
        public static object DeserializeDateTime(string str)
        {
            // Always read as UTC. A value with a designator ("...Z", "+02:00") is adjusted to its UTC
            // reading; without these styles DateTime.TryParse converted it to the local time zone, so a
            // stored UTC midnight came back an hour off in UTC+1 (ADR-0026). A value with none is taken to
            // be UTC, which is how SerializeDateTime writes an Unspecified value and how Virtuoso hands it
            // back. As Kind=Unspecified the stores disagreed, and a caller's ToUniversalTime() took it for
            // local time, shifting it by the machine's UTC offset (ADR-0053). InvariantCulture keeps
            // parsing culture-independent, as the rest of this mapper is.
            if (DateTime.TryParse(str, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var value))
            {
                return value;
            }

            return XmlConvert.ToDateTime(str, XmlDateTimeSerializationMode.Utc);
        }

        /// <summary>
        /// Deserialize an <c>xsd:date</c>: a <c>DateOnly</c> on .NET 6 and later, otherwise a
        /// <see cref="DateTime"/> at midnight UTC.
        /// </summary>
        /// <remarks>
        /// It used to read as a <c>DateTime</c> with <c>Kind=Unspecified</c>, which Virtuoso shifted by the
        /// client's UTC offset and every store shifted when the value was written back, as an
        /// <c>xsd:dateTime</c>. A date has no time and no instant, so it is read as a calendar date. A
        /// zone offset is accepted and dropped: <c>DateOnly</c> cannot hold it, so a zoned date writes back
        /// zone-less. A year outside 1 to 9999 is a <see cref="FormatException"/>, which
        /// <see cref="DeserializeString(string, Uri)"/> turns into a <see cref="TypedLiteral"/> (ADR-0056).
        /// </remarks>
        /// <param name="str">The serialized date.</param>
        /// <returns>A <c>DateOnly</c>, or a <see cref="DateTime"/> on netstandard2.0.</returns>
        public static object DeserializeDate(string str)
        {
            // The calendar date before any zone designator: yyyy-MM-dd, then Z or +hh:mm or -hh:mm.
            int zone = str.Length > 10 ? 10 : -1;

            if (str.Length < 10 || (zone > 0 && !IsZoneDesignator(str.Substring(zone))) ||
                !DateTime.TryParseExact(str.Substring(0, 10), "yyyy-MM-dd", CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out DateTime date))
            {
                throw new FormatException($"'{str}' is not an xsd:date with a year from 1 to 9999.");
            }

#if NET6_0_OR_GREATER
            return DateOnly.FromDateTime(date);
#else
            return DateTime.SpecifyKind(date, DateTimeKind.Utc);
#endif
        }

        private static bool IsZoneDesignator(string zone)
        {
            return zone == "Z" ||
                (zone.Length == 6 && (zone[0] == '+' || zone[0] == '-') && zone[3] == ':' &&
                 char.IsDigit(zone[1]) && char.IsDigit(zone[2]) && char.IsDigit(zone[4]) && char.IsDigit(zone[5]));
        }

#if NET6_0_OR_GREATER
        /// <summary>
        /// Deserialize an <c>xsd:time</c> into a <c>TimeOnly</c>.
        /// </summary>
        /// <remarks>
        /// As for a date, a zone offset is accepted and dropped, because <c>TimeOnly</c> cannot hold it; an
        /// unedited value keeps it in the store. <c>24:00:00</c>, which is midnight at the end of the day, and
        /// a fraction finer than 100 ns have no <c>TimeOnly</c> and are a <see cref="FormatException"/>, which
        /// <see cref="DeserializeString(string, Uri)"/> turns into a <see cref="TypedLiteral"/> (ADR-0056).
        /// </remarks>
        /// <param name="str">The serialized time.</param>
        /// <returns>A <c>TimeOnly</c>.</returns>
        public static object DeserializeTime(string str)
        {
            int zone = str.IndexOfAny(new[] { 'Z', '+', '-' });
            string time = zone < 0 ? str : str.Substring(0, zone);

            if ((zone >= 0 && !IsZoneDesignator(str.Substring(zone))) ||
                !TimeOnly.TryParseExact(time, "HH:mm:ss.FFFFFFF", CultureInfo.InvariantCulture, DateTimeStyles.None, out TimeOnly result))
            {
                throw new FormatException($"'{str}' is not an xsd:time a TimeOnly can hold.");
            }

            return result;
        }
#endif

        /// <summary>
        /// Deserialize an <c>xsd:duration</c> into a <see cref="TimeSpan"/>.
        /// </summary>
        /// <remarks>
        /// A duration of years or months is refused: how long it is depends on when it starts, so a
        /// <see cref="TimeSpan"/> cannot hold one. .NET counts a year as 365 days and a month as 30, and
        /// <c>P1Y</c> was written back as <c>P365D</c>, a different value. The <see cref="FormatException"/>
        /// makes <see cref="DeserializeString(string, Uri)"/> return a <see cref="TypedLiteral"/> (ADR-0056).
        /// </remarks>
        /// <param name="str">The serialized duration.</param>
        /// <returns>A <see cref="TimeSpan"/>.</returns>
        public static object DeserializeTimeSpan(string str)
        {
            bool nonZero = false;

            // Up to the 'T', where an 'M' stops meaning months and starts meaning minutes.
            foreach (char c in str)
            {
                if (c == 'T')
                {
                    break;
                }

                if ((c == 'Y' || c == 'M') && nonZero)
                {
                    throw new FormatException($"'{str}' has years or months, which a TimeSpan cannot hold.");
                }

                nonZero = char.IsDigit(c) && (nonZero || c != '0');
            }

            return XmlConvert.ToTimeSpan(str);
        }

        /// <summary>
        /// Deserialize a Resource from a string.
        /// </summary>
        /// <param name="str">The serialized Resource</param>
        /// <returns>A Resource value</returns>
        public static object DeserializeResource(string str)
        {
            return new Resource(new Uri(str));
        }

        /// <summary>
        /// Deserialize a uri from a string.
        /// </summary>
        /// <param name="str">The serialized uri</param>
        /// <returns>A uri value</returns>
        public static object DeserializeUri(string str)
        {
            return new Uri(str);
        }

        /// <summary>
        /// Deserialize an <c>xsd:anyURI</c> literal.
        /// </summary>
        /// <remarks>
        /// Not a <see cref="Uri"/>, which is written back as an IRI: the literal became a link to a
        /// resource (ADR-0053).
        /// </remarks>
        /// <param name="str">The lexical form.</param>
        /// <returns>An <see cref="AnyUri"/>.</returns>
        public static object DeserializeAnyUri(string str)
        {
            return new AnyUri(str);
        }

        /// <summary>
        /// Serialize an <see cref="AnyUri"/> to its lexical form.
        /// </summary>
        /// <param name="obj">An <see cref="AnyUri"/>.</param>
        /// <returns>The lexical form.</returns>
        public static string SerializeAnyUri(object obj)
        {
            if (obj is AnyUri anyUri)
            {
                return anyUri.Value;
            }
            else
            {
                throw new ArgumentException("Argument 1 must be of type Semiodesk.Trinity.AnyUri");
            }
        }

        /// <summary>
        /// Deserialize a ByteArray from a string.
        /// </summary>
        /// <param name="str">The serialized ByteArray</param>
        /// <returns>A ByteArray value</returns>
        public static object DeserializeByteArray(string str)
        {
            return Convert.FromBase64String(str);
        }

        /// <summary>
        /// Deserialize a XmlNode from a string.
        /// </summary>
        /// <param name="node">The serialized XmlNode</param>
        /// <returns>A XmlNode value</returns>
        public static object DeserializeXmlNode(XmlNode node)
        {
            object result = node.InnerText;

            XmlAttribute resource = node.Attributes["rdf:resource"];
            XmlAttribute dataType = node.Attributes["rdf:datatype"];
            XmlAttribute lang = node.Attributes["xml:lang"];

            if (dataType != null)
            {
                try
                {

                    string key = dataType.Value;
                    result = Deserializers[key](node.InnerText);
                }
                catch
                {
                    string msg = string.Format("No converter found for following type: {0}", dataType.Value);
                    throw new ArgumentException(msg);
                }
            }
            else if (resource != null)
            {
                try
                {
                    result = new Resource(new Uri(resource.Value));
                }
                catch
                {
                    result = resource.Value;
                }
            }
            else if (!string.IsNullOrEmpty(lang?.Value))
            {
                return new LangString(result.ToString(), lang.Value);
            }

            // An empty xml:lang is legal RDF/XML and means "no language" -- it undoes an inherited
            // xml:lang from an ancestor element. Testing the attribute for null alone made that throw,
            // because a LangString cannot carry an empty tag: an untagged literal is a plain string.
            return result;
        }

        /// <summary>
        /// Deserialize a LiteralNode from a string.
        /// </summary>
        /// <param name="node">The serialized LiteralNode</param>
        /// <returns>A LiteralNode value</returns>
        public static object DeserializeLiteralNode(BaseLiteralNode node)
        {
            if (node.DataType != null)
            {
                try
                {
                    return Deserializers[node.DataType.OriginalString](node.Value);
                }catch
                {
                    return node.Value;
                }
            }
            return node.Value;
        }

        #endregion
    }
}
