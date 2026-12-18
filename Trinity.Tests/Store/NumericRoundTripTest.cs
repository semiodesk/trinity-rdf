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
// Copyright (c) Semiodesk GmbH 2026

using System;
using System.Linq;
using NUnit.Framework;

namespace Semiodesk.Trinity.Tests.Store
{
    /// <summary>
    /// Round-trips numeric values through a real store and asserts both the value and the CLR type that
    /// comes back.
    /// </summary>
    /// <remarks>
    /// Generic on purpose: one definition runs against dotNetRDF, Virtuoso and GraphDB, which makes the
    /// per-store type-fidelity differences visible in the suite rather than in a customer's logs. That
    /// divergence is how the original defect survived — a whole-number <c>decimal?</c> was fine in-memory
    /// and threw against Virtuoso, because dotNetRDF preserves <c>xsd:decimal</c> while Virtuoso hands the
    /// value back in an integer box.
    ///
    /// The store is entitled to do that: <c>"400"</c> is a valid lexical form for <c>xsd:decimal</c> and its
    /// value space contains the integers. These tests therefore assert what the *mapping* must tolerate,
    /// not what the store must return.
    /// </remarks>
    [TestFixture]
    public abstract class NumericRoundTripTest<T> : StoreTest<T> where T : IStoreTestSetup
    {
        #region Methods

        /// <summary>
        /// The reported case. A whole-number decimal is written, and reading it back must produce the value
        /// whatever numeric type the store chose to store it as.
        /// </summary>
        [Test]
        public void WholeNumberDecimalRoundTrips()
        {
            var uri = BaseUri.GetUriRef("numeric-decimal");

            var thing = Model1.CreateResource<NumericThing>(uri);
            thing.NullableDecimal = 400m;
            thing.Commit();

            var reloaded = Model1.GetResource<NumericThing>(uri);

            Assert.IsTrue(reloaded.NullableDecimal.HasValue,
                "The value must land in the mapped property, not in the unmapped bag. " +
                "Raw marshalled type was: " + RawType(reloaded, "nullableDecimal"));
            Assert.AreEqual(400m, reloaded.NullableDecimal.Value);
        }

        /// <summary>
        /// A fractional decimal is the control: no store canonicalizes it to an integer, so this passes
        /// everywhere and isolates whole numbers as the trigger.
        /// </summary>
        [Test]
        public void FractionalDecimalRoundTrips()
        {
            var uri = BaseUri.GetUriRef("numeric-fraction");

            var thing = Model1.CreateResource<NumericThing>(uri);
            thing.NullableDecimal = 400.5m;
            thing.Commit();

            var reloaded = Model1.GetResource<NumericThing>(uri);

            Assert.IsTrue(reloaded.NullableDecimal.HasValue);
            Assert.AreEqual(400.5m, reloaded.NullableDecimal.Value);
        }

        /// <summary>
        /// The rest of the nullable numeric family, which shares the conversion path.
        /// </summary>
        [Test]
        public void NullableNumericFamilyRoundTrips()
        {
            var uri = BaseUri.GetUriRef("numeric-family");

            var thing = Model1.CreateResource<NumericThing>(uri);
            thing.NullableInt = 400;
            thing.NullableLong = 400L;
            thing.NullableDouble = 400d;
            thing.NullableFloat = 400f;
            thing.NullableShort = 400;
            thing.Commit();

            var reloaded = Model1.GetResource<NumericThing>(uri);

            Assert.AreEqual(400, reloaded.NullableInt, "int?");
            Assert.AreEqual(400L, reloaded.NullableLong, "long?");
            Assert.AreEqual(400d, reloaded.NullableDouble, "double?");
            Assert.AreEqual(400f, reloaded.NullableFloat, "float?");
            Assert.AreEqual((short)400, reloaded.NullableShort, "short?");
        }

        /// <summary>
        /// The collection branch converts independently of the scalar one.
        /// </summary>
        [Test]
        public void WholeNumberDecimalCollectionRoundTrips()
        {
            var uri = BaseUri.GetUriRef("numeric-list");

            var thing = Model1.CreateResource<NumericThing>(uri);
            thing.DecimalList.Add(400m);
            thing.Commit();

            var reloaded = Model1.GetResource<NumericThing>(uri);

            Assert.AreEqual(1, reloaded.DecimalList.Count,
                "The collection value must survive the round trip. Raw marshalled type was: " +
                RawType(reloaded, "decimalList"));
            Assert.AreEqual(400m, reloaded.DecimalList.First());
        }

        /// <summary>
        /// An <c>xsd:integer</c> beyond <c>Int32</c> reads into a <c>long</c>, on every read path.
        /// </summary>
        /// <remarks>
        /// It overflowed on read, and the mapped <c>long</c> never got the chance to hold it, because
        /// deserialization picked <c>Int32</c> from the datatype before ADR-0040's conversion ran (#54). The
        /// literal is written bare, as any SPARQL client or Turtle file writes it, and as Oxigraph turns
        /// every <c>xsd:long</c> into.
        /// </remarks>
        [TestCase("2147483648", 2147483648L)]
        [TestCase("-2147483649", -2147483649L)]
        public void IntegerBeyondInt32ReadsIntoALong(string lexical, long expected)
        {
            var uri = BaseUri.GetUriRef("numeric-integer-wide");

            SeedInteger(uri, "nullableLong", lexical);

            Assert.AreEqual(expected, Model1.GetResource<NumericThing>(uri).NullableLong, "mapped long?");
            Assert.AreEqual(expected, Model1.GetResource(uri).ListValues(Property("nullableLong")).Single(), "unmapped");
            Assert.AreEqual(expected, Model1.GetBindings(SelectValue(uri, "nullableLong")).Single()["o"], "binding");
        }

        /// <summary>
        /// An <c>xsd:integer</c> that fits still reads as an <c>Int32</c>, up to its bounds, so an <c>int</c>
        /// property sees no change.
        /// </summary>
        [TestCase("42", 42)]
        [TestCase("2147483647", int.MaxValue)]
        [TestCase("-2147483648", int.MinValue)]
        public void IntegerThatFitsStillReadsAsAnInt(string lexical, int expected)
        {
            var uri = BaseUri.GetUriRef("numeric-integer-narrow");

            SeedInteger(uri, "nullableInt", lexical);

            Assert.AreEqual(expected, Model1.GetResource<NumericThing>(uri).NullableInt, "mapped int?");

            object binding = Model1.GetBindings(SelectValue(uri, "nullableInt")).Single()["o"];

            Assert.IsInstanceOf<int>(binding);
            Assert.AreEqual(expected, binding, "binding");
        }

        /// <summary>
        /// An <c>xsd:integer</c> at the bounds of <c>Int64</c> reads into a <c>long</c>.
        /// </summary>
        [TestCase("9223372036854775807", long.MaxValue)]
        [TestCase("-9223372036854775808", long.MinValue)]
        public virtual void IntegerAtTheInt64BoundsReadsIntoALong(string lexical, long expected)
        {
            var uri = BaseUri.GetUriRef("numeric-integer-int64");

            SeedInteger(uri, "nullableLong", lexical);

            Assert.AreEqual(expected, Model1.GetResource<NumericThing>(uri).NullableLong, "mapped long?");
            Assert.AreEqual(expected, Model1.GetBindings(SelectValue(uri, "nullableLong")).Single()["o"], "binding");
        }

        /// <summary>
        /// An <c>xsd:integer</c> beyond <c>Int64</c> reads into a <c>decimal</c>.
        /// </summary>
        [Test]
        public virtual void IntegerBeyondInt64ReadsIntoADecimal()
        {
            var uri = BaseUri.GetUriRef("numeric-integer-decimal");

            SeedInteger(uri, "nullableDecimal", "9223372036854775808");

            Assert.AreEqual(9223372036854775808m, Model1.GetResource<NumericThing>(uri).NullableDecimal, "mapped decimal?");
            Assert.AreEqual(9223372036854775808m, Model1.GetBindings(SelectValue(uri, "nullableDecimal")).Single()["o"], "binding");
        }

        /// <summary>
        /// An <c>xsd:integer</c> beyond <c>Int32</c> never reaches an <c>int</c> property truncated: the
        /// property reads as unset, and the value is kept among the unmapped values (ADR-0040).
        /// </summary>
        [Test]
        public void IntegerBeyondInt32IsNotTruncatedIntoAnInt()
        {
            var uri = BaseUri.GetUriRef("numeric-integer-refused");

            SeedInteger(uri, "nullableInt", "2147483648");

            var thing = Model1.GetResource<NumericThing>(uri);

            Assert.IsNull(thing.NullableInt);
            Assert.AreEqual(2147483648L, thing.ListValues(Property("nullableInt")).Single());
        }

        /// <summary>
        /// A <c>long</c> beyond <c>Int32</c> that Trinity writes reads back, mapped and unmapped.
        /// </summary>
        /// <remarks>
        /// Oxigraph stores every <c>xsd:long</c> as an <c>xsd:integer</c>, so this was #54's case on that
        /// store: Trinity could not read back a value it had written.
        /// </remarks>
        [TestCase(5000000000L)]
        [TestCase(-5000000000L)]
        [TestCase(long.MaxValue)]
        public void ALongWrittenByTrinityRoundTrips(long value)
        {
            var mapped = BaseUri.GetUriRef("numeric-long-mapped");
            var unmapped = BaseUri.GetUriRef("numeric-long-unmapped");

            var thing = Model1.CreateResource<NumericThing>(mapped);
            thing.NullableLong = value;
            thing.Commit();

            var resource = Model1.CreateResource(unmapped);
            resource.AddProperty(Property("anyLong"), value);
            resource.Commit();

            Assert.AreEqual(value, Model1.GetResource<NumericThing>(mapped).NullableLong, "mapped");

            object read = Model1.GetResource(unmapped).ListValues(Property("anyLong")).Single();

            Assert.IsInstanceOf<long>(read, "unmapped");
            Assert.AreEqual(value, read, "unmapped");
        }

        /// <summary>
        /// A <c>long</c> beyond <c>Int32</c> finds its resource as a bound query parameter.
        /// </summary>
        [Test]
        public void ALongFindsItsResourceAsAParameter()
        {
            var wide = BaseUri.GetUriRef("numeric-query-wide");

            var thing = Model1.CreateResource<NumericThing>(wide);
            thing.NullableLong = 5000000000L;
            thing.Commit();

            var bound = Model1.GetBindings(new SparqlQuery("SELECT ?s WHERE { ?s @p ?o FILTER(?o = @v) }")
                .Bind("@p", new Uri("http://example.org/numeric/nullableLong"))
                .Bind("@v", 5000000000L)).Single();

            Assert.AreEqual(wide, bound["s"]);
        }

        /// <summary>
        /// A <c>long</c> beyond <c>Int32</c>, and an <c>int</c> stored as an <c>xsd:integer</c>, find their
        /// resource as a LINQ constant.
        /// </summary>
        /// <remarks>
        /// On non-nullable members: a comparison on a nullable value-type member throws (#84).
        /// </remarks>
        [Test]
        public virtual void IntegersFindTheirResourceInLinq()
        {
            var wide = BaseUri.GetUriRef("numeric-linq-wide");
            var narrow = BaseUri.GetUriRef("numeric-linq-narrow");

            var thing = Model1.CreateResource<NumericThing>(wide);
            thing.LongValue = 5000000000L;
            thing.Commit();

            SeedInteger(narrow, "intValue", "42");

            Assert.AreEqual(wide, Model1.AsQueryable<NumericThing>().Where(t => t.LongValue == 5000000000L).Single().Uri, "long");
            Assert.AreEqual(narrow, Model1.AsQueryable<NumericThing>().Where(t => t.IntValue == 42).Single().Uri, "int over xsd:integer");
        }

        /// <summary>
        /// A malformed literal of a numeric datatype fails neither its own resource nor the rest of the
        /// read: it reads as it is stored, among the unmapped values.
        /// </summary>
        [Test]
        public void AMalformedIntegerFailsNeitherItsResourceNorTheRead()
        {
            var malformed = BaseUri.GetUriRef("numeric-malformed");
            var sibling = BaseUri.GetUriRef("numeric-malformed-sibling");

            SeedInteger(malformed, "nullableInt", "\"abc\"^^<http://www.w3.org/2001/XMLSchema#int>");
            SeedInteger(sibling, "nullableInt", "7");

            var thing = Model1.GetResource<NumericThing>(malformed);

            Assert.IsNull(thing.NullableInt);
            Assert.AreEqual(new TypedLiteral("abc", new Uri("http://www.w3.org/2001/XMLSchema#int")), thing.ListValues(Property("nullableInt")).Single());
            Assert.AreEqual(7, Model1.GetResource<NumericThing>(sibling).NullableInt);

            var bindings = Model1.GetBindings(new SparqlQuery("SELECT ?s ?o WHERE { ?s @p ?o }")
                .Bind("@p", new Uri("http://example.org/numeric/nullableInt"))).ToList();

            Assert.AreEqual(2, bindings.Count);
        }

        /// <summary>
        /// An integer too large for any numeric type fails neither its own resource nor the rest of the
        /// read.
        /// </summary>
        /// <remarks>
        /// One out-of-range literal made the whole <c>GetBindings</c> call throw, so a query over many
        /// subjects failed for all of them. The value now lands among the unmapped values as it is stored, and
        /// the numeric property reads as unset, as a refused conversion does (ADR-0040).
        /// </remarks>
        [Test]
        public virtual void IntegerBeyondDecimalFailsNeitherItsResourceNorTheRead()
        {
            var huge = BaseUri.GetUriRef("numeric-integer-huge");
            var sibling = BaseUri.GetUriRef("numeric-integer-sibling");

            SeedInteger(huge, "nullableDecimal", "123456789012345678901234567890");
            SeedInteger(sibling, "nullableDecimal", "7");

            Assert.IsNull(Model1.GetResource<NumericThing>(huge).NullableDecimal);
            Assert.AreEqual(7m, Model1.GetResource<NumericThing>(sibling).NullableDecimal);

            var bindings = Model1.GetBindings(new SparqlQuery("SELECT ?s ?o WHERE { ?s @p ?o }")
                .Bind("@p", new Uri("http://example.org/numeric/nullableDecimal"))).ToList();

            Assert.AreEqual(2, bindings.Count);
        }

        #endregion

        #region Helpers

        private void SeedInteger(Uri subject, string localName, string term)
        {
            // The term is the syntax under test: a bare numeral is what makes the literal an xsd:integer.
            Model1.ExecuteUpdate(new SparqlUpdate(
                "INSERT DATA { GRAPH @g { @s a <http://example.org/numeric/Thing> ; @p " + term + " } }")
                .Bind("@g", Model1)
                .Bind("@s", subject)
                .Bind("@p", new Uri("http://example.org/numeric/" + localName)));
        }

        private static ISparqlQuery SelectValue(Uri subject, string localName)
        {
            return new SparqlQuery("SELECT ?o WHERE { @s @p ?o }")
                .Bind("@s", subject)
                .Bind("@p", new Uri("http://example.org/numeric/" + localName));
        }

        private static Property Property(string localName)
        {
            return new Property(new Uri("http://example.org/numeric/" + localName));
        }

        /// <summary>
        /// The CLR type the store actually handed back, for failure messages — this is what differs between
        /// backends and what the matrix in the investigation records.
        /// </summary>
        private static string RawType(Resource resource, string localName)
        {
            var property = new Property(new Uri("http://example.org/numeric/" + localName));
            var value = resource.ListValues(property).FirstOrDefault();

            return value == null ? "<nothing>" : value.GetType().Name;
        }

        #endregion
    }
}
