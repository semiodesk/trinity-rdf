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
//
// Copyright (c) Semiodesk GmbH 2026

using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace Semiodesk.Trinity.Tests
{
    /// <summary>
    /// How a resource remembers the literals it was read from, without a store (ADR-0056).
    /// </summary>
    /// <remarks>
    /// <c>StoredTermEditTest</c> shows the outcome on every store. These pin the rules only one store or one path
    /// depends on, so the fast suite notices when they break.
    /// </remarks>
    [TestFixture]
    public class StoredTermsTest
    {
        #region Members

        private const string Xsd = "http://www.w3.org/2001/XMLSchema#";

        private StoredTermThing _thing;

        #endregion

        #region Methods

        [SetUp]
        public void SetUp()
        {
            _thing = new StoredTermThing(new Uri("http://example.org/a"));
        }

        /// <summary>
        /// The second spelling a reader cannot rule out is deleted with the value and never written.
        /// </summary>
        /// <remarks>
        /// Virtuoso's driver reports <c>10:15:00</c> and <c>10:15:00Z</c> alike.
        /// </remarks>
        [Test]
        public void AnAlternateIsDeletedButNeverWritten()
        {
            _thing.AddStoredValue(Property("stamp"), Literal("2026-09-21T10:15:00Z", "dateTime"), Literal("2026-09-21T10:15:00", "dateTime"));
            _thing.IsSynchronized = true;

            StringAssert.DoesNotContain("10:15:00\"", SparqlSerializer.SerializeResource(_thing));
            Assert.IsTrue(_thing.HasProperty(Property("stamp"), Literal("2026-09-21T10:15:00", "dateTime")));

            _thing.Stamp = _thing.Stamp.AddHours(1);

            Assert.IsTrue(_thing.HasProperty(Property("stamp"), Literal("2026-09-21T11:15:00Z", "dateTime")));
            Assert.IsFalse(_thing.HasProperty(Property("stamp"), Literal("2026-09-21T10:15:00", "dateTime")));

            AssertDelta(
                new[] { Fragment("stamp", "2026-09-21T10:15:00Z", "dateTime"), Fragment("stamp", "2026-09-21T10:15:00", "dateTime") },
                new[] { Fragment("stamp", "2026-09-21T11:15:00Z", "dateTime") });
        }

        /// <summary>
        /// A term that another value still writes is neither deleted nor inserted.
        /// </summary>
        [Test]
        public void ATermAnotherValueWritesIsNotDeleted()
        {
            _thing.AddStoredValue(Property("link"), Literal("https://example.org/a", "anyURI"));
            _thing.IsSynchronized = true;

            _thing.Link = null;
            _thing.AddProperty(Property("link"), new AnyUri("https://example.org/a"));

            AssertDelta(new string[0], new string[0]);
        }

        /// <summary>
        /// A resource written as a whole keeps the literals nobody edited.
        /// </summary>
        [Test]
        public void AWholeResourceIsWrittenAsItIsStored()
        {
            _thing.AddStoredValue(Property("number"), Literal("007", "integer"));
            _thing.AddStoredValue(Property("text"), Literal("a", "token"));
            _thing.Note = "new";

            string text = SparqlSerializer.SerializeResource(_thing);

            StringAssert.Contains(Fragment("number", "007", "integer"), text);
            StringAssert.Contains(Fragment("text", "a", "token"), text);
            StringAssert.Contains("<semio:test:term:note> \"new\"", text);
        }

        /// <summary>
        /// A value the store holds under two terms is written as both, in whichever order they were read.
        /// </summary>
        [Test]
        public void AValueStoredTwiceIsWrittenAsBothTerms([Values] bool ownFirst)
        {
            string[] datatypes = ownFirst ? new[] { "int", "integer" } : new[] { "integer", "int" };

            foreach (string datatype in datatypes)
            {
                _thing.AddStoredValue(Property("number"), Literal("7", datatype));
            }

            _thing.IsSynchronized = true;

            string text = SparqlSerializer.SerializeResource(_thing);

            StringAssert.Contains(Fragment("number", "7", "int"), text);
            StringAssert.Contains(Fragment("number", "7", "integer"), text);
            Assert.IsTrue(_thing.HasProperty(Property("number"), Literal("7", "int")));
            Assert.IsTrue(_thing.HasProperty(Property("number"), Literal("7", "integer")));
            Assert.IsFalse(_thing.HasProperty(Property("number"), Literal("7", "long")));
        }

        /// <summary>
        /// A literal the caller adds is written as it is, also when a value of the same text was stored
        /// differently.
        /// </summary>
        [Test]
        public void ALiteralTheCallerAddsIsWrittenAsItIs()
        {
            _thing.AddStoredValue(Property("number"), Literal("7", "integer"));
            _thing.IsSynchronized = true;

            _thing.Number = null;
            _thing.AddProperty(Property("number"), Literal("7", "int"));

            AssertDelta(new[] { Fragment("number", "7", "integer") }, new[] { Fragment("number", "7", "int") });
        }

        /// <summary>
        /// A literal with the same term as the value it replaces changes nothing.
        /// </summary>
        [Test]
        public void ALiteralEqualToTheStoredTermChangesNothing()
        {
            _thing.AddStoredValue(Property("unmapped"), Literal("7", "int"));
            _thing.AddStoredValue(Property("text"), "a");
            _thing.IsSynchronized = true;

            _thing.RemoveProperty(Property("unmapped"), 7);
            _thing.AddProperty(Property("unmapped"), Literal("7", "int"));
            _thing.Text = null;
            _thing.AddProperty(Property("text"), Literal("a", "string"));

            AssertDelta(new string[0], new string[0]);
            Assert.IsFalse(_thing.HasUnsavedChanges());
        }

        /// <summary>
        /// A resource Trinity wrote needs no records, so reading it costs no memory for them.
        /// </summary>
        [Test]
        public void ALiteralTrinityWouldWriteIsNotRecorded()
        {
            _thing.AddStoredValue(Property("number"), Literal("7", "int"));
            _thing.AddStoredValue(Property("text"), "a");
            _thing.AddStoredValue(Property("title"), new LangString("a", "de"));
            _thing.AddStoredValue(Property("unmapped"), Literal("true", "boolean"));

            Assert.IsNull(_thing.StoredTerms);
        }

        /// <summary>
        /// A literal whose datatype cannot be written must not make the resource unreadable: the commit snapshot
        /// serializes every value.
        /// </summary>
        [Test]
        public void ADatatypeThatCannotBeWrittenLeavesTheResourceReadable()
        {
            _thing.AddStoredValue(Property("text"), new TypedLiteral("a", new Uri("http://example.org/a b")));

            Assert.DoesNotThrow(() => _thing.IsSynchronized = true);
            Assert.AreEqual("a", _thing.Text);
        }

        /// <summary>
        /// A value the caller adds stays what it is, so it is written as that datatype.
        /// </summary>
        [Test]
        public void ALiteralTheCallerAddsDoesNotLandInAStringProperty()
        {
            _thing.AddProperty(Property("text"), Literal("a", "token"));

            Assert.IsNull(_thing.Text);
            CollectionAssert.AreEqual(new[] { Literal("a", "token") }, _thing.ListValues(Property("text")));
        }

        /// <summary>
        /// What can be added to a property can be found on it and removed from it.
        /// </summary>
        /// <remarks>
        /// Adding converted a <c>long</c> into an <c>int</c> property; looking it up compared the two types, and
        /// removing it threw.
        /// </remarks>
        [Test]
        public void AConvertedNumberCanBeFoundAndRemoved()
        {
            _thing.AddProperty(Property("number"), 7L);
            _thing.AddProperty(Property("numbers"), 7L);

            Assert.AreEqual(7, _thing.Number);
            Assert.IsTrue(_thing.HasProperty(Property("number"), 7L));
            Assert.IsTrue(_thing.HasProperty(Property("numbers"), 7L));
            Assert.IsFalse(_thing.HasProperty(Property("numbers"), 8L));

            _thing.RemoveProperty(Property("number"), 7L);
            _thing.RemoveProperty(Property("numbers"), 7L);

            Assert.IsNull(_thing.Number);
            CollectionAssert.IsEmpty(_thing.Numbers);
        }

        /// <summary>
        /// Each value the unmapped API takes can be added, found and removed.
        /// </summary>
        [Test]
        public void AnUnmappedValueCanBeAddedAndRemoved()
        {
            Property property = Property("unmapped");

            _thing.AddProperty(property, (sbyte)-1);
            _thing.AddProperty(property, (byte)200);
            _thing.AddProperty(property, new TimeOnly(10, 15));
            _thing.AddProperty(property, Literal("a", "token"));

            CollectionAssert.AreEqual(new object[] { (sbyte)-1, (byte)200, new TimeOnly(10, 15), Literal("a", "token") }, _thing.ListValues(property));

            _thing.RemoveProperty(property, (sbyte)-1);
            _thing.RemoveProperty(property, (byte)200);
            _thing.RemoveProperty(property, new TimeOnly(10, 15));
            _thing.RemoveProperty(property, Literal("a", "token"));

            CollectionAssert.IsEmpty(_thing.ListValues(property));
        }

        /// <summary>
        /// A statement compares by its terms, so a string and a literal of the same text differ.
        /// </summary>
        [Test]
        public void AStatementComparesByItsTerms()
        {
            var subject = new UriRef("http://example.org/a#1");
            var statement = new Statement(subject, Property("text").Uri, "a");

            Assert.IsTrue(statement == new Statement(new UriRef("http://example.org/a#1"), Property("text").Uri, "a"));
            Assert.IsTrue(statement != new Statement(new UriRef("http://example.org/a#2"), Property("text").Uri, "a"));
            Assert.IsTrue(statement != new Statement(subject, Property("note").Uri, "a"));
            Assert.IsTrue(statement != new Statement(subject, Property("text").Uri, Literal("a", "token")));
            Assert.IsFalse(statement == null);
            Assert.AreEqual("http://example.org/a#1 semio:test:term:text a", statement.ToString());

            Assert.Throws<ArgumentNullException>(() => new Statement(subject, Property("text").Uri, null));
            Assert.Throws<ArgumentException>(() => new Statement(subject, Property("text").Uri, 7));
        }

        #region Helpers

        private static Property Property(string name)
        {
            return new Property(new Uri("semio:test:term:" + name));
        }

        private static TypedLiteral Literal(string lexical, string datatype)
        {
            return new TypedLiteral(lexical, new Uri(Xsd + datatype));
        }

        private static string Fragment(string property, string lexical, string datatype)
        {
            return "<semio:test:term:" + property + "> \"" + lexical + "\"^^<" + Xsd + datatype + ">";
        }

        private void AssertDelta(IEnumerable<string> deleted, IEnumerable<string> inserted)
        {
            Assert.IsTrue(SparqlSerializer.TrySerializeResourceDelta(_thing, false, out var actualDeleted, out var actualInserted));

            CollectionAssert.AreEquivalent(deleted, actualDeleted);
            CollectionAssert.AreEquivalent(inserted, actualInserted);
        }

        #endregion

        #endregion
    }
}
