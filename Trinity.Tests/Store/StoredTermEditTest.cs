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

namespace Semiodesk.Trinity.Tests.Store
{
    /// <summary>
    /// Editing a value replaces the literal the store holds, however another writer spelled it (ADR-0056).
    /// </summary>
    /// <remarks>
    /// A commit deleted Trinity's own serialization of the old value, not the stored literal. For data
    /// another writer stored - a bare <c>7</c>, a <c>dateTime</c> with no zone - that is a different RDF
    /// term, so nothing was deleted and both values remained (#79). Every other write test stores its data
    /// through Trinity first, which is why none of them noticed. So each test here seeds with
    /// <c>INSERT DATA</c>, and then asks the store, not the mapping, what is left.
    /// </remarks>
    [TestFixture]
    public abstract class StoredTermEditTest<T> : StoreTest<T> where T : IStoreTestSetup
    {
        #region Members

        private const string Xsd = "http://www.w3.org/2001/XMLSchema#";

        private const string Prefix = "semio:test:term:";

        private UriRef _r1;

        private UriRef _r2;

        #endregion

        #region Methods

        [SetUp]
        public override void SetUp()
        {
            base.SetUp();

            _r1 = BaseUri.GetUriRef("stored-term-1");
            _r2 = BaseUri.GetUriRef("stored-term-2");
        }

        /// <summary>
        /// Each stored literal, the property it is mapped to, an edit, and the one value left afterwards.
        /// </summary>
        protected static IEnumerable<TestCaseData> Edits()
        {
            TestCaseData Case(string name, string property, string term, Action<StoredTermThing> edit, string expected)
            {
                return new TestCaseData(property, term, edit, expected).SetName("{m}(" + name + ")");
            }

            yield return Case("integer in an int", "number", Typed("7", "integer"), t => t.Number = 8, "8");
            yield return Case("int with leading zeros", "number", Typed("007", "int"), t => t.Number = 8, "8");
            yield return Case("long in an int", "number", Typed("7", "long"), t => t.Number = 8, "8");
            yield return Case("decimal as Trinity writes it", "amount", Typed("400", "decimal"), t => t.Amount = 401, "401");
            yield return Case("decimal with a fraction of zero", "amount", Typed("400.0", "decimal"), t => t.Amount = 401, "401");
            yield return Case("nonNegativeInteger", "count", Typed("7", "nonNegativeInteger"), t => t.Count = 8, "8");
            yield return Case("dateTime with no zone", "stamp", Typed("2026-09-21T10:15:00", "dateTime"), t => t.Stamp = t.Stamp.AddDays(1), "2026-09-22T10:15:00Z");
            yield return Case("dateTime with an offset", "stamp", Typed("2026-09-21T10:15:00+02:00", "dateTime"), t => t.Stamp = t.Stamp.AddDays(1), "2026-09-22T08:15:00Z");
            yield return Case("dateTime with a padded fraction", "stamp", Typed("2026-09-21T10:15:00.000", "dateTime"), t => t.Stamp = t.Stamp.AddDays(1), "2026-09-22T10:15:00Z");
            yield return Case("date with Z", "day", Typed("2026-09-21Z", "date"), t => t.Day = t.Day.AddDays(1), "2026-09-22");
            yield return Case("date with an offset", "day", Typed("2026-09-21+02:00", "date"), t => t.Day = t.Day.AddDays(1), "2026-09-22");
            yield return Case("date in a DateTime", "dayAsDateTime", Typed("2026-09-21", "date"), t => t.DayAsDateTime = t.DayAsDateTime.AddDays(1), "2026-09-22T00:00:00Z");
            yield return Case("xsd:string", "text", Typed("a", "string"), t => t.Text = "b", "b");
            yield return Case("token in a string", "text", Typed("a", "token"), t => t.Text = "b", "b");
            yield return Case("anyURI in a UriRef", "link", Typed("https://example.org/a", "anyURI"), t => t.Link = new UriRef("https://example.org/b"), "https://example.org/b");
            yield return Case("time", "time", Typed("10:15:00", "time"), t => t.Time = t.Time.AddHours(1), "11:15:00");
            yield return Case("time with Z", "time", Typed("10:15:00Z", "time"), t => t.Time = t.Time.AddHours(1), "11:15:00");
            yield return Case("time with an offset", "time", Typed("10:15:00+02:00", "time"), t => t.Time = t.Time.AddHours(1), "11:15:00");
            yield return Case("time on the next day in UTC", "time", Typed("20:00:00-05:00", "time"), t => t.Time = t.Time.AddHours(1), "21:00:00");
            yield return Case("time on the previous day in UTC", "time", Typed("01:00:00+02:00", "time"), t => t.Time = t.Time.AddHours(1), "02:00:00");
            yield return Case("time with a padded fraction", "time", Typed("10:15:00.50", "time"), t => t.Time = new TimeOnly(11, 15), "11:15:00");
            yield return Case("time in a string", "text", Typed("10:15:00+02:00", "time"), t => t.Text = "b", "b");
            yield return Case("gYear", "literal", Typed("2026", "gYear"), t => t.Literal = new TypedLiteral("2027", t.Literal.Datatype), "2027");
            yield return Case("gMonthDay with Z", "literal", Typed("--09-21Z", "gMonthDay"), t => t.Literal = new TypedLiteral("--09-22", t.Literal.Datatype), "--09-22");
            yield return Case("integer in a TypedLiteral", "literal", Typed("7", "integer"), t => t.Literal = new TypedLiteral("8", t.Literal.Datatype), "8");
            yield return Case("plain string in a TypedLiteral", "literal", "\"a\"", t => t.Literal = new TypedLiteral("b", t.Literal.Datatype), "b");
            yield return Case("datatype of one's own", "literal", "\"a\"^^<http://example.org/datatype#own>", t => t.Literal = new TypedLiteral("b", t.Literal.Datatype), "b");
            yield return Case("datatype of one's own in a string", "text", "\"a\"^^<http://example.org/datatype#own>", t => t.Text = "b", "b");
            yield return Case("language tag in upper case", "title", "\"Hallo\"@de-DE", t => t.Title["de-DE"] = "Servus", "Servus");
        }

        /// <summary>
        /// Editing a mapped value leaves the new value only.
        /// </summary>
        [TestCaseSource(nameof(Edits))]
        public virtual void EditingReplacesTheStoredTerm(string property, string term, Action<StoredTermThing> edit, string expected)
        {
            Seed(_r1, property, term);

            var thing = Model1.GetResource<StoredTermThing>(_r1);

            edit(thing);
            thing.Commit();

            CollectionAssert.AreEqual(new[] { expected }, Stored(_r1, property));
        }

        /// <summary>
        /// Committing another property leaves a literal as another writer spelled it.
        /// </summary>
        [TestCaseSource(nameof(Edits))]
        public virtual void AnUntouchedTermStaysAsItIs(string property, string term, Action<StoredTermThing> edit, string expected)
        {
            Seed(_r1, property, term);

            var before = StoredTerms(Model1, _r1, property);
            var thing = Model1.GetResource<StoredTermThing>(_r1);

            Assert.IsFalse(thing.HasUnsavedChanges());

            thing.Note = "edited";
            thing.Commit();

            CollectionAssert.AreEqual(before, StoredTerms(Model1, _r1, property));
        }

        /// <summary>
        /// The same edit through the bulk update, which builds its own text from the same delta.
        /// </summary>
        [TestCaseSource(nameof(Edits))]
        public virtual void ABulkUpdateReplacesTheStoredTerm(string property, string term, Action<StoredTermThing> edit, string expected)
        {
            Seed(_r1, property, term);

            var thing = Model1.GetResource<StoredTermThing>(_r1);

            edit(thing);
            Model1.UpdateResources(new[] { thing });

            CollectionAssert.AreEqual(new[] { expected }, Stored(_r1, property));
        }

        /// <summary>
        /// The same edit staged through a layered view and accepted.
        /// </summary>
        [TestCaseSource(nameof(Edits))]
        public virtual void AStagedEditReplacesTheStoredTerm(string property, string term, Action<StoredTermThing> edit, string expected)
        {
            Seed(_r1, property, term);

            var additions = Store.GetModel(BaseUri.GetUriRef("stored-term-additions"));
            var removals = Store.GetModel(BaseUri.GetUriRef("stored-term-removals"));

            try
            {
                var view = Store.CreateLayeredModel(Model1.Uri, additions.Uri, removals.Uri);
                var thing = view.GetResource<StoredTermThing>(_r1);

                edit(thing);
                thing.Commit();
                view.Accept();

                CollectionAssert.AreEqual(new[] { expected }, Stored(_r1, property));
            }
            finally
            {
                additions.Clear();
                removals.Clear();
            }
        }

        /// <summary>
        /// A value stored under two datatypes is one value to the mapping, so editing it removes both.
        /// </summary>
        [Test]
        public virtual void AValueStoredUnderTwoDatatypesIsReplacedOnce()
        {
            Seed(_r1, "number", Typed("7", "int"));
            Seed(_r1, "number", Typed("7", "integer"));

            var thing = Model1.GetResource<StoredTermThing>(_r1);
            thing.Number = 8;
            thing.Commit();

            CollectionAssert.AreEqual(new[] { "8" }, Stored(_r1, "number"));
        }

        /// <summary>
        /// A time and a number in one commit are both replaced, in a resource this process wrote itself.
        /// </summary>
        /// <remarks>
        /// Virtuoso takes the two in different forms of update, and one of them changes the datatype of a number.
        /// </remarks>
        [Test]
        public virtual void EditingATimeBesideANumberReplacesBoth()
        {
            var thing = Model1.CreateResource<StoredTermThing>(_r1);
            thing.Number = 7;
            thing.Time = new TimeOnly(10, 15);
            thing.Commit();

            thing.Number = 8;
            thing.Time = new TimeOnly(11, 15);
            thing.Commit();

            CollectionAssert.AreEqual(new[] { "8" }, Stored(_r1, "number"));
            CollectionAssert.AreEqual(new[] { "11:15:00" }, Stored(_r1, "time"));
        }

        /// <summary>
        /// Replacing a value with a literal of another datatype writes that datatype.
        /// </summary>
        /// <remarks>
        /// The <see cref="int"/> read from an <c>xsd:integer</c> and the <c>xsd:int</c> that replaces it have the
        /// same text in Trinity's own serialization, and were taken for one value: the commit wrote nothing.
        /// </remarks>
        [TestCase("7", "integer", "7", "int")]
        [TestCase("7", "int", "7", "integer")]
        [TestCase("007", "int", "7", "int")]
        [TestCase("7", "integer", "7.0", "decimal")]
        [TestCase("2026-09-21T10:15:00", "dateTime", "2026-09-21T10:15:00Z", "dateTime")]
        [TestCase("a", "string", "a", "token")]
        [TestCase("a", "token", "a", "string")]
        public virtual void ALiteralOfAnotherDatatypeReplacesTheStoredTerm(string text, string datatype, string newText, string newDatatype)
        {
            Seed(_r1, "unmapped", Typed(text, datatype));
            Seed(_r2, "unmapped", Typed(newText, newDatatype));

            var property = new Property(new Uri(Prefix + "unmapped"));
            var thing = Model1.GetResource<StoredTermThing>(_r1);

            thing.RemoveProperty(property, ExactTerms(_r1, "unmapped").Single());

            CollectionAssert.IsEmpty(thing.ListValues(property));

            thing.AddProperty(property, new TypedLiteral(newText, new Uri(Xsd + newDatatype)));
            thing.Commit();

            CollectionAssert.AreEqual(StoredTerms(Model1, _r2, "unmapped"), StoredTerms(Model1, _r1, "unmapped"));
            Assert.IsFalse(thing.HasUnsavedChanges());
        }

        /// <summary>
        /// A literal is found and removed by the term the store holds, whatever value it was read as.
        /// </summary>
        [TestCase("text", "a", "token")]
        [TestCase("text", "a", "string")]
        [TestCase("number", "7", "integer")]
        [TestCase("unmapped", "a", "string")]
        [TestCase("unmapped", "007", "int")]
        [TestCase("literal", "7", "integer")]
        public virtual void AStoredTermCanBeFoundAndRemoved(string name, string text, string datatype)
        {
            Seed(_r1, name, Typed(text, datatype));

            var property = new Property(new Uri(Prefix + name));
            var literal = ExactTerms(_r1, name).Single();
            var thing = Model1.GetResource<StoredTermThing>(_r1);

            Assert.IsTrue(thing.HasProperty(property, literal));
            Assert.IsFalse(thing.HasProperty(property, new TypedLiteral(literal.Value, new Uri("http://example.org/other"))));

            thing.RemoveProperty(property, literal);
            thing.Commit();

            CollectionAssert.IsEmpty(Stored(_r1, name));
        }

        /// <summary>
        /// A new blank node keeps its time, and both are one node.
        /// </summary>
        /// <remarks>
        /// On Virtuoso a time needs an update of its own, and a blank node label names another node in each.
        /// </remarks>
        [Test]
        public virtual void ANewBlankNodeKeepsItsTime()
        {
            var time = new Property(new Uri(Prefix + "time"));
            var number = new Property(new Uri(Prefix + "number"));

            var node = (Resource)Model1.CreateResource(new UriRef("_:timed", true));
            node.AddProperty(time, new TimeOnly(10, 15));
            node.AddProperty(number, 7);
            node.Commit();

            var row = Model1.GetBindings(new SparqlQuery("SELECT ?time ?number WHERE { ?s @time ?time . ?s @number ?number }")
                .Bind("@time", time.Uri)
                .Bind("@number", number.Uri)).Single();

            Assert.AreEqual(new TimeOnly(10, 15), row["time"]);
            Assert.AreEqual(7, row["number"]);
            Assert.AreEqual(1, Model1.GetBindings(new SparqlQuery("SELECT DISTINCT ?s WHERE { ?s ?p ?o }")).Count());
        }

        /// <summary>
        /// Replacing a resource that has not been read drops what it does not carry, also when it has a time.
        /// </summary>
        [Test]
        public virtual void ReplacingAnUnreadResourceWithATimeReplacesItOnly()
        {
            Seed(_r1, "number", Typed("7", "integer"));
            Seed(_r1, "time", Typed("10:15:00", "time"));
            Seed(_r2, "number", Typed("7", "integer"));

            var thing = new StoredTermThing(_r1) { Time = new TimeOnly(11, 15) };
            thing.SetModel(Model1);
            thing.IsNew = false;
            thing.Commit();

            CollectionAssert.IsEmpty(Stored(_r1, "number"));
            CollectionAssert.AreEqual(new[] { "11:15:00" }, Stored(_r1, "time"));
            CollectionAssert.AreEqual(new[] { "7" }, Stored(_r2, "number"));
        }

        /// <summary>
        /// Clearing a property removes the stored literal.
        /// </summary>
        [Test]
        public virtual void ClearingRemovesTheStoredTerm()
        {
            Seed(_r1, "number", Typed("7", "integer"));
            Seed(_r1, "text", Typed("a", "token"));

            var thing = Model1.GetResource<StoredTermThing>(_r1);
            thing.Number = null;
            thing.Text = null;
            thing.Commit();

            CollectionAssert.IsEmpty(Stored(_r1, "number"));
            CollectionAssert.IsEmpty(Stored(_r1, "text"));
        }

        /// <summary>
        /// Removing one element of a collection removes its literal and leaves the others as they were.
        /// </summary>
        [Test]
        public virtual void RemovingAListElementRemovesItsStoredTerm()
        {
            Seed(_r1, "numbers", Typed("7", "integer"));
            Seed(_r1, "numbers", Typed("8", "integer"));
            Seed(_r1, "numbers", Typed("009", "int"));

            var thing = Model1.GetResource<StoredTermThing>(_r1);

            CollectionAssert.AreEquivalent(new[] { 7, 8, 9 }, thing.Numbers);

            var before = StoredTerms(Model1, _r1, "numbers");

            thing.Numbers.Remove(7);
            thing.Commit();

            var after = StoredTerms(Model1, _r1, "numbers");

            Assert.AreEqual(2, after.Count);
            CollectionAssert.IsSubsetOf(after, before);
        }

        /// <summary>
        /// A value with no mapping is removed as it is stored, too.
        /// </summary>
        [Test]
        public virtual void RemovingAnUnmappedValueRemovesItsStoredTerm()
        {
            Seed(_r1, "unmapped", Typed("007", "int"));
            Seed(_r1, "unmapped", Typed("2026-09-21T10:15:00", "dateTime"));

            var property = new Property(new Uri(Prefix + "unmapped"));
            var thing = Model1.GetResource<StoredTermThing>(_r1);

            thing.RemoveProperty(property, 7);
            thing.RemoveProperty(property, new DateTime(2026, 9, 21, 10, 15, 0, DateTimeKind.Utc));
            thing.Commit();

            CollectionAssert.IsEmpty(Stored(_r1, "unmapped"));
        }

        /// <summary>
        /// Setting a value back to what it was leaves exactly one value, whether or not a commit came between.
        /// </summary>
        [Test]
        public virtual void EditingBackLeavesOneValue([Values] bool commitBetween)
        {
            Seed(_r1, "number", Typed("7", "integer"));

            var thing = Model1.GetResource<StoredTermThing>(_r1);
            thing.Number = 8;

            if (commitBetween)
            {
                thing.Commit();
            }

            thing.Number = 7;

            Assert.AreEqual(commitBetween, thing.HasUnsavedChanges());

            thing.Commit();

            CollectionAssert.AreEqual(new[] { "7" }, Stored(_r1, "number"));
        }

        /// <summary>
        /// A rolled-back resource can be edited again: the snapshot holds what the store holds.
        /// </summary>
        /// <remarks>
        /// <c>Rollback()</c> took the snapshot before it restored the mapped values, so it recorded the
        /// abandoned edit as stored. The next commit then deleted that, and left the real value behind.
        /// </remarks>
        [Test]
        public virtual void EditingAfterARollbackLeavesOneValue()
        {
            Seed(_r1, "number", Typed("7", "integer"));
            Seed(_r1, "note", Typed("as Trinity writes it", "string"));

            var thing = Model1.GetResource<StoredTermThing>(_r1);
            thing.Number = 8;
            thing.Note = "abandoned";
            thing.Rollback();

            Assert.AreEqual(7, thing.Number);
            Assert.IsFalse(thing.HasUnsavedChanges(), "Nothing differs from the store after a rollback.");

            thing.Number = 9;
            thing.Note = "kept";
            thing.Commit();

            CollectionAssert.AreEqual(new[] { "9" }, Stored(_r1, "number"));
            CollectionAssert.AreEqual(new[] { "kept" }, Stored(_r1, "note"));
        }

        /// <summary>
        /// A link stored as an IRI and as an <c>xsd:anyURI</c> literal is one value of a <see cref="UriRef"/>
        /// property, so replacing it replaces both.
        /// </summary>
        [Test]
        public virtual void ReplacingALinkStoredTwiceReplacesBothTerms()
        {
            Seed(_r1, "link", "<https://example.org/a>");
            Seed(_r1, "link", Typed("https://example.org/a", "anyURI"));

            var thing = Model1.GetResource<StoredTermThing>(_r1);
            thing.Link = new UriRef("https://example.org/b");
            thing.Commit();

            CollectionAssert.AreEqual(new[] { "https://example.org/b" }, Stored(_r1, "link"));
        }

        /// <summary>
        /// A value stored under two datatypes is copied as both, whichever was read last.
        /// </summary>
        [Test]
        public virtual void AddingToAnotherModelKeepsBothTermsOfAValue()
        {
            foreach (string datatype in new[] { "int", "integer" })
            {
                Seed(_r1, "numbers", Typed("7", datatype));
                Seed(_r1, "unmapped", Typed("7", datatype));
            }

            var thing = Model1.GetResource<StoredTermThing>(_r1);

            foreach (TypedLiteral literal in ExactTerms(_r1, "unmapped"))
            {
                Assert.IsTrue(thing.HasProperty(new Property(new Uri(Prefix + "unmapped")), literal));
            }

            Model2.AddResource(thing);

            CollectionAssert.AreEqual(StoredTerms(Model1, _r1, "numbers"), StoredTerms(Model2, _r1, "numbers"));
            CollectionAssert.AreEqual(StoredTerms(Model1, _r1, "unmapped"), StoredTerms(Model2, _r1, "unmapped"));
        }

        /// <summary>
        /// Adding a resource to another model copies its literals as they are stored.
        /// </summary>
        [TestCase(true)]
        [TestCase(false)]
        public virtual void AddingToAnotherModelKeepsTheStoredTerm(bool typed)
        {
            Seed(_r1, "number", Typed("7", "integer"));
            Seed(_r1, "day", Typed("2026-09-21+02:00", "date"));

            if (typed)
            {
                Model2.AddResource(Model1.GetResource<StoredTermThing>(_r1));
            }
            else
            {
                Model2.AddResource(Model1.GetResource(_r1));
            }

            CollectionAssert.AreEqual(StoredTerms(Model1, _r1, "number"), StoredTerms(Model2, _r1, "number"));
            CollectionAssert.AreEqual(StoredTerms(Model1, _r1, "day"), StoredTerms(Model2, _r1, "day"));

            var copy = Model2.GetResource<StoredTermThing>(_r1);
            copy.Number = 8;
            copy.Commit();

            CollectionAssert.AreEqual(new[] { "8" }, StoredTerms(Model2, _r1, "number").Select(t => t.Item1));
        }

        #region Helpers

        protected static string Typed(string lexical, string datatype)
        {
            return SparqlSerializer.SerializeTypedLiteral(lexical, new Uri(Xsd + datatype));
        }

        protected void Seed(Uri subject, string property, string term)
        {
            // As another writer would store it, so the stored term is not Trinity's own serialization.
            Model1.ExecuteUpdate(new SparqlUpdate("INSERT DATA { GRAPH @g { @s a @t ; @p " + term + " } }")
                .Bind("@g", Model1)
                .Bind("@s", subject)
                .Bind("@t", new Uri("semio:test:StoredTermThing"))
                .Bind("@p", new Uri(Prefix + property)));
        }

        /// <summary>
        /// The text of every stored value, which tells two terms with the same value apart.
        /// </summary>
        protected List<string> Stored(Uri subject, string property)
        {
            return StoredTerms(Model1, subject, property).Select(t => t.Item1).ToList();
        }

        /// <summary>
        /// Every stored value as the store hands it out, which is not always what it was given: Oxigraph turns an
        /// <c>xsd:int</c> into an <c>xsd:integer</c>.
        /// </summary>
        protected List<TypedLiteral> ExactTerms(Uri subject, string property)
        {
            return Model1.ExecuteQuery(new SparqlQuery("SELECT ?o WHERE { @s @p ?o }")
                .Bind("@s", subject)
                .Bind("@p", new Uri(Prefix + property)))
                .GetBindings(exactTerms: true)
                .Select(b => b["o"] as TypedLiteral ?? new TypedLiteral((string)b["o"], new Uri(Xsd + "string")))
                .ToList();
        }

        /// <summary>
        /// The text and datatype of every stored value.
        /// </summary>
        protected static List<Tuple<string, string>> StoredTerms(IModel model, Uri subject, string property)
        {
            return model.GetBindings(new SparqlQuery("SELECT (STR(?o) AS ?text) (STR(DATATYPE(?o)) AS ?type) WHERE { @s @p ?o }")
                .Bind("@s", subject)
                .Bind("@p", new Uri(Prefix + property)))
                .Select(b => Tuple.Create(b["text"].ToString(), b.TryGetValue("type", out object type) ? type.ToString() : null))
                .OrderBy(t => t.Item1, StringComparer.Ordinal)
                .ThenBy(t => t.Item2, StringComparer.Ordinal)
                .ToList();
        }

        #endregion

        #endregion
    }
}
