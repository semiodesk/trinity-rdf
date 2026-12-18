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

using NUnit.Framework;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Semiodesk.Trinity.Tests.Store
{
    /// <summary>
    /// Round-trips the literals of each datatype through every store, on every read and write path (ADR-0053,
    /// ADR-0056).
    /// </summary>
    /// <remarks>
    /// <para>
    /// Each type used to read into something that could not write it back: a date into a
    /// <c>DateTime</c> Virtuoso shifted by the client's UTC offset, a zone-less dateTime into one the
    /// serializer then shifted, an anyURI into a <c>Uri</c> written back as an IRI. Each path is covered
    /// separately, because the stores disagree per path: Virtuoso hands a date back as a provider type of
    /// its own, and the dotNetRDF stores parse it from a lexical form.
    /// </para>
    /// <para>
    /// Literals another writer would produce are seeded with <c>INSERT DATA</c>, so the stored term is not
    /// Trinity's own serialization. CI runs these with <c>TZ=Europe/Berlin</c>: on a UTC machine the date
    /// shift read correctly.
    /// </para>
    /// </remarks>
    [TestFixture]
    public abstract class LiteralRoundTripTest<T> : StoreTest<T> where T : IStoreTestSetup
    {
        #region Members

        private const string Xsd = "http://www.w3.org/2001/XMLSchema#";

        private const string Term = "semio:test:term:";

        private const string StoredTermThing = "semio:test:StoredTermThing";

        private UriRef _r1;

        private UriRef _r2;

        #endregion

        #region Methods

        [SetUp]
        public override void SetUp()
        {
            base.SetUp();

            _r1 = BaseUri.GetUriRef("literal-1");
            _r2 = BaseUri.GetUriRef("literal-2");
        }

        #region xsd:date

        /// <summary>
        /// An <c>xsd:date</c> reads as its calendar date on every read path, with or without a zone.
        /// </summary>
        /// <remarks>
        /// It read as a <c>DateTime</c> with <c>Kind=Unspecified</c>, which Virtuoso converted as local
        /// midnight: <c>2026-09-21</c> came back as <c>2026-09-20T22:00Z</c> on a UTC+2 machine. A zone is
        /// dropped, because <c>DateOnly</c> cannot hold it.
        /// </remarks>
        [TestCase("2026-09-21")]
        [TestCase("2026-09-21Z")]
        [TestCase("2026-09-21+02:00")]
        [TestCase("2026-09-21-11:30")]
        public virtual void ADateReadsAsItsCalendarDate(string lexical)
        {
            SeedLiteral(_r1, "semio:test:day", Typed(lexical, "date"));

            var expected = new DateOnly(2026, 9, 21);

            Assert.AreEqual(expected, Model1.GetResource<DatedThing>(_r1).Day, "mapped");
            Assert.AreEqual(expected, Model1.GetResource(_r1).ListValues(Property("semio:test:day")).Single(), "unmapped");
            Assert.AreEqual(expected, SelectValue(_r1, "semio:test:day"), "binding");
        }

        /// <summary>
        /// A <c>DateTime</c> property over <c>xsd:date</c> data keeps reading it, as midnight UTC, scalar and
        /// collection alike.
        /// </summary>
        [Test]
        public virtual void ADateTimePropertyReadsADateAsMidnightUtc()
        {
            SeedLiteral(_r1, "semio:test:dayAsDateTime", Typed("2026-09-21", "date"));
            SeedLiteral(_r1, "semio:test:daysAsDateTimes", Typed("2026-09-21", "date"));
            SeedLiteral(_r1, "semio:test:daysAsDateTimes", Typed("2026-09-22", "date"));

            var thing = Model1.GetResource<DatedThing>(_r1);

            Assert.AreEqual(new DateTime(2026, 9, 21, 0, 0, 0, DateTimeKind.Utc), thing.DayAsDateTime);
            Assert.AreEqual(DateTimeKind.Utc, thing.DayAsDateTime.Kind);
            CollectionAssert.AreEquivalent(new[]
            {
                new DateTime(2026, 9, 21, 0, 0, 0, DateTimeKind.Utc),
                new DateTime(2026, 9, 22, 0, 0, 0, DateTimeKind.Utc)
            }, thing.DaysAsDateTimes);
            Assert.IsTrue(thing.DaysAsDateTimes.All(d => d.Kind == DateTimeKind.Utc));
        }

        /// <summary>
        /// A <c>DateTime</c> property over <c>xsd:date</c> data can be projected and aggregated in LINQ.
        /// </summary>
        /// <remarks>
        /// A projection reads the binding, not the mapping. The binding is a <c>DateOnly</c>, and only the
        /// mapping knew how to turn one into a <c>DateTime</c>, so both queries threw
        /// <see cref="InvalidCastException"/>.
        /// </remarks>
        [Test]
        public virtual void ADateTimePropertyOverADateCanBeProjected()
        {
            SeedLiteral(_r1, "semio:test:dayAsDateTime", Typed("2026-09-21", "date"));

            var expected = new DateTime(2026, 9, 21, 0, 0, 0, DateTimeKind.Utc);

            var projected = Model1.AsQueryable<DatedThing>().Select(d => d.DayAsDateTime).ToList().Single();

            Assert.AreEqual(expected, projected);
            Assert.AreEqual(DateTimeKind.Utc, projected.Kind);
            Assert.AreEqual(expected, Model1.AsQueryable<DatedThing>().Max(d => d.DayAsDateTime));
        }

        /// <summary>
        /// A <c>DateOnly</c> added to a <c>DateTime</c> property through the unmapped surface can be found and
        /// removed again, scalar and collection alike.
        /// </summary>
        /// <remarks>
        /// Adding converts it to midnight UTC. Removing did not, and threw; asking for it answered
        /// <c>false</c>.
        /// </remarks>
        [Test]
        public virtual void ADateAddedToADateTimePropertyCanBeFoundAndRemoved()
        {
            var day = new DateOnly(2026, 9, 21);
            var thing = Model1.CreateResource<DatedThing>(_r1);

            foreach (var property in new[] { Property("semio:test:dayAsDateTime"), Property("semio:test:daysAsDateTimes") })
            {
                thing.AddProperty(property, day);

                Assert.IsTrue(thing.HasProperty(property, day), property.Uri.OriginalString);
                Assert.IsFalse(thing.HasProperty(property, day.AddDays(1)), property.Uri.OriginalString);

                thing.RemoveProperty(property, day);

                Assert.IsFalse(thing.HasProperty(property, day), property.Uri.OriginalString);
                CollectionAssert.IsEmpty(thing.ListValues(property), property.Uri.OriginalString);
            }
        }

        /// <summary>
        /// A <c>DateOnly</c> property writes an <c>xsd:date</c>, scalar, nullable and collection, and editing
        /// or clearing it replaces the value.
        /// </summary>
        [Test]
        public virtual void AMappedDateRoundTripsAsADate()
        {
            var thing = Model1.CreateResource<DatedThing>(_r1);
            thing.Day = new DateOnly(2026, 9, 21);
            thing.MaybeDay = new DateOnly(2026, 1, 1);
            thing.Days.Add(new DateOnly(2026, 2, 2));
            thing.Days.Add(new DateOnly(2026, 3, 3));
            thing.Commit();

            var reloaded = Model1.GetResource<DatedThing>(_r1);

            Assert.AreEqual(new DateOnly(2026, 9, 21), reloaded.Day);
            Assert.AreEqual(new DateOnly(2026, 1, 1), reloaded.MaybeDay);
            CollectionAssert.AreEquivalent(new[] { new DateOnly(2026, 2, 2), new DateOnly(2026, 3, 3) }, reloaded.Days);

            foreach (string predicate in new[] { "semio:test:day", "semio:test:maybeDay", "semio:test:days" })
            {
                CollectionAssert.AreEqual(new[] { new UriRef(Xsd + "date") }, Datatypes(_r1, predicate).Distinct(), predicate);
            }

            reloaded.Day = new DateOnly(2026, 9, 22);
            reloaded.MaybeDay = null;
            reloaded.Days.Remove(new DateOnly(2026, 2, 2));
            reloaded.Commit();

            var edited = Model1.GetResource<DatedThing>(_r1);

            Assert.AreEqual(new DateOnly(2026, 9, 22), edited.Day);
            Assert.IsNull(edited.MaybeDay);
            CollectionAssert.AreEqual(new[] { new DateOnly(2026, 3, 3) }, edited.Days);
            Assert.AreEqual(1, Model1.GetResource(_r1).ListValues(Property("semio:test:day")).Count(),
                "Editing a date must replace it, not add a second one.");
        }

        /// <summary>
        /// An unset nullable date reads as <c>null</c>.
        /// </summary>
        [Test]
        public virtual void AnUnsetDateReadsAsNull()
        {
            var thing = Model1.CreateResource<DatedThing>(_r1);
            thing.Day = new DateOnly(2026, 9, 21);
            thing.Commit();

            Assert.IsNull(Model1.GetResource<DatedThing>(_r1).MaybeDay);
        }

        /// <summary>
        /// A <c>DateOnly</c> written through the unmapped surface is an <c>xsd:date</c> too.
        /// </summary>
        [Test]
        public virtual void AnUnmappedDateRoundTrips()
        {
            // The DateOnly overloads are on Resource only: IResource is the same in both builds.
            var resource = (Resource)Model1.CreateResource(_r1);
            resource.AddProperty(Property("semio:test:anyDay"), new DateOnly(2026, 9, 21));
            resource.AddProperty(Property("semio:test:kept"), "kept");
            resource.Commit();

            var reloaded = (Resource)Model1.GetResource(_r1);

            Assert.AreEqual(new DateOnly(2026, 9, 21), reloaded.ListValues(Property("semio:test:anyDay")).Single());
            CollectionAssert.AreEqual(new[] { new UriRef(Xsd + "date") }, Datatypes(_r1, "semio:test:anyDay"));

            reloaded.RemoveProperty(Property("semio:test:anyDay"), new DateOnly(2026, 9, 21));
            reloaded.Commit();

            CollectionAssert.IsEmpty(Model1.GetResource(_r1).ListValues(Property("semio:test:anyDay")));
        }

        /// <summary>
        /// A <c>DateOnly</c> finds its resource as a bound query parameter.
        /// </summary>
        [Test]
        public virtual void ADateFindsItsResourceAsAParameter()
        {
            var thing = Model1.CreateResource<DatedThing>(_r1);
            thing.Day = new DateOnly(2026, 9, 21);
            thing.Commit();

            var other = Model1.CreateResource<DatedThing>(_r2);
            other.Day = new DateOnly(2026, 9, 22);
            other.Commit();

            var bound = Model1.GetBindings(new SparqlQuery("SELECT ?s WHERE { ?s @p ?o FILTER(?o = @d) }")
                .Bind("@p", new Uri("semio:test:day"))
                .Bind("@d", new DateOnly(2026, 9, 21))).Single();

            Assert.AreEqual(_r1, bound["s"]);
        }

        /// <summary>
        /// A <c>DateOnly</c> finds its resource as a LINQ constant.
        /// </summary>
        [Test]
        public virtual void ADateFindsItsResourceInLinq()
        {
            var thing = Model1.CreateResource<DatedThing>(_r1);
            thing.Day = new DateOnly(2026, 9, 21);
            thing.Commit();

            var other = Model1.CreateResource<DatedThing>(_r2);
            other.Day = new DateOnly(2026, 9, 22);
            other.Commit();

            var day = new DateOnly(2026, 9, 21);

            Assert.AreEqual(_r1, Model1.AsQueryable<DatedThing>().Where(d => d.Day == day).Single().Uri);
        }

        #endregion

        #region xsd:dateTime

        /// <summary>
        /// An <c>xsd:dateTime</c> reads as its instant in UTC on every read path, whatever zone it was
        /// written with.
        /// </summary>
        /// <remarks>
        /// A zone-less value read as <c>Kind=Unspecified</c> on the dotNetRDF stores and as <c>Utc</c> on
        /// Virtuoso, so <c>ToUniversalTime()</c> on it gave a different instant per store (ADR-0053).
        /// </remarks>
        [TestCase("2026-09-21T10:15:00", 10, 15, 0)]
        [TestCase("2026-09-21T10:15:00Z", 10, 15, 0)]
        [TestCase("2026-09-21T10:15:00+02:00", 8, 15, 0)]
        [TestCase("2026-09-21T10:15:00-05:00", 15, 15, 0)]
        [TestCase("2026-09-21T10:15:00.250Z", 10, 15, 250)]
        public virtual void ADateTimeReadsAsItsInstantInUtc(string lexical, int hour, int minute, int millisecond)
        {
            SeedLiteral(_r1, "semio:test:stamp", Typed(lexical, "dateTime"));

            var expected = new DateTime(2026, 9, 21, hour, minute, 0, millisecond, DateTimeKind.Utc);

            foreach (var (path, value) in new (string, object)[]
            {
                ("mapped", Model1.GetResource<DatedThing>(_r1).Stamp),
                ("unmapped", Model1.GetResource(_r1).ListValues(Property("semio:test:stamp")).Single()),
                ("binding", SelectValue(_r1, "semio:test:stamp"))
            })
            {
                Assert.AreEqual(expected, value, path);
                Assert.AreEqual(DateTimeKind.Utc, ((DateTime)value).Kind, path);
            }
        }

        /// <summary>
        /// A <c>DateTime</c> written by Trinity reads back as the same instant, whatever its kind.
        /// </summary>
        /// <remarks>
        /// The serializer writes UTC: a <c>Local</c> value is converted, and an <c>Unspecified</c> one is
        /// written as it stands, as if it were UTC (ADR-0026). The instant is what survives, and the kind
        /// that comes back is always <c>Utc</c>.
        /// </remarks>
        [TestCase(DateTimeKind.Utc)]
        [TestCase(DateTimeKind.Local)]
        [TestCase(DateTimeKind.Unspecified)]
        public virtual void ADateTimeRoundTripsAsTheSameInstant(DateTimeKind kind)
        {
            var value = new DateTime(2026, 9, 21, 10, 15, 0, kind);

            var thing = Model1.CreateResource<DatedThing>(_r1);
            thing.Stamp = value;
            thing.Commit();

            var stamp = Model1.GetResource<DatedThing>(_r1).Stamp;

            var expected = kind == DateTimeKind.Local ? value.ToUniversalTime() : DateTime.SpecifyKind(value, DateTimeKind.Utc);

            Assert.AreEqual(expected, stamp);
            Assert.AreEqual(DateTimeKind.Utc, stamp.Kind);
            CollectionAssert.AreEqual(new[] { new UriRef(Xsd + "dateTime") }, Datatypes(_r1, "semio:test:stamp"));
        }

        /// <summary>
        /// A zone-less <c>xsd:dateTime</c> keeps its clock reading when it is written elsewhere.
        /// </summary>
        /// <remarks>
        /// It read as <c>Kind=Unspecified</c>, where Virtuoso returned <c>Utc</c>, and a caller converting it
        /// with <c>ToUniversalTime()</c> shifted it by the machine's UTC offset (ADR-0053).
        /// </remarks>
        [Test]
        public virtual void AZoneLessDateTimeKeepsItsClockReadingWhenCopied()
        {
            SeedLiteral(_r1, "semio:test:stamp", Typed("2026-09-21T10:15:00", "dateTime"));

            var copy = Model1.CreateResource<DatedThing>(_r2);
            copy.Stamp = Model1.GetResource<DatedThing>(_r1).Stamp;
            copy.Commit();

            Assert.AreEqual(new DateTime(2026, 9, 21, 10, 15, 0, DateTimeKind.Utc), Model1.GetResource<DatedThing>(_r2).Stamp);
        }

        /// <summary>
        /// A <c>DateTime</c> finds its resource as a bound query parameter.
        /// </summary>
        [Test]
        public virtual void ADateTimeFindsItsResourceAsAParameter()
        {
            var stamp = new DateTime(2026, 9, 21, 10, 15, 0, DateTimeKind.Utc);

            var thing = Model1.CreateResource<DatedThing>(_r1);
            thing.Stamp = stamp;
            thing.Commit();

            var other = Model1.CreateResource<DatedThing>(_r2);
            other.Stamp = stamp.AddHours(1);
            other.Commit();

            var bound = Model1.GetBindings(new SparqlQuery("SELECT ?s WHERE { ?s @p ?o FILTER(?o = @d) }")
                .Bind("@p", new Uri("semio:test:stamp"))
                .Bind("@d", stamp)).Single();

            Assert.AreEqual(_r1, bound["s"]);
        }

        /// <summary>
        /// A <c>DateTime</c> finds its resource as a LINQ constant.
        /// </summary>
        [Test]
        public virtual void ADateTimeFindsItsResourceInLinq()
        {
            var stamp = new DateTime(2026, 9, 21, 10, 15, 0, DateTimeKind.Utc);

            var thing = Model1.CreateResource<DatedThing>(_r1);
            thing.Stamp = stamp;
            thing.Commit();

            var other = Model1.CreateResource<DatedThing>(_r2);
            other.Stamp = stamp.AddHours(1);
            other.Commit();

            Assert.AreEqual(_r1, Model1.AsQueryable<DatedThing>().Where(d => d.Stamp == stamp).Single().Uri);
        }

        #endregion

        #region xsd:time

        /// <summary>
        /// An <c>xsd:time</c> reads as its time of day on every read path.
        /// </summary>
        /// <remarks>
        /// It read as text, which writes back as an <c>xsd:string</c>, and before that Virtuoso handed out its own
        /// <c>VirtuosoTimeSpan</c>, so any resource holding one threw on read (#83).
        /// </remarks>
        [TestCase("10:15:00", 0)]
        [TestCase("10:15:00.25", 250)]
        [TestCase("10:15:00+02:00", 0)]
        [TestCase("10:15:00Z", 0)]
        public virtual void ATimeReadsAsItsTimeOfDay(string lexical, int millisecond)
        {
            var expected = new TimeOnly(10, 15, 0, millisecond);

            foreach (string property in new[] { "time", "maybeTime", "times", "unmapped", "text" })
            {
                SeedLiteral(_r1, Term + property, Typed(lexical, "time"), StoredTermThing);
            }

            var thing = Model1.GetResource<StoredTermThing>(_r1);

            Assert.AreEqual(expected, thing.Time, "mapped");
            Assert.AreEqual(expected, thing.MaybeTime, "mapped, nullable");
            CollectionAssert.AreEqual(new[] { expected }, thing.Times, "mapped, list");
            Assert.AreEqual(expected, thing.ListValues(Property(Term + "unmapped")).Single(), "unmapped");
            Assert.AreEqual(expected, SelectValue(_r1, Term + "time"), "binding");
            StringAssert.StartsWith("10:15:00", thing.Text, "A string property keeps reading the text.");
        }

        /// <summary>
        /// A <c>TimeOnly</c> is written as an <c>xsd:time</c>, and can be changed and removed.
        /// </summary>
        [Test]
        public virtual void AMappedTimeRoundTripsAsATime()
        {
            var thing = Model1.CreateResource<StoredTermThing>(_r1);
            thing.Time = new TimeOnly(10, 15);
            thing.MaybeTime = new TimeOnly(10, 15, 30, 500);
            thing.Times.Add(new TimeOnly(1, 0));
            thing.Times.Add(new TimeOnly(2, 0));
            thing.Commit();

            foreach (string property in new[] { "time", "maybeTime" })
            {
                CollectionAssert.AreEqual(new[] { new UriRef(Xsd + "time") }, Datatypes(_r1, Term + property));
            }

            thing = Model1.GetResource<StoredTermThing>(_r1);

            Assert.AreEqual(new TimeOnly(10, 15), thing.Time);
            Assert.AreEqual(new TimeOnly(10, 15, 30, 500), thing.MaybeTime);
            CollectionAssert.AreEquivalent(new[] { new TimeOnly(1, 0), new TimeOnly(2, 0) }, thing.Times);

            thing.Time = new TimeOnly(11, 15);
            thing.MaybeTime = null;
            thing.Times.Remove(new TimeOnly(1, 0));
            thing.Commit();

            thing = Model1.GetResource<StoredTermThing>(_r1);

            Assert.AreEqual(new TimeOnly(11, 15), thing.Time);
            Assert.IsNull(thing.MaybeTime);
            CollectionAssert.AreEqual(new[] { new TimeOnly(2, 0) }, thing.Times);
        }

        [Test]
        public virtual void AnUnmappedTimeRoundTrips()
        {
            var property = Property("semio:test:unmapped");

            var resource = Model1.CreateResource(_r1) as Resource;
            resource.AddProperty(property, new TimeOnly(10, 15));
            resource.Commit();

            resource = Model1.GetResource(_r1) as Resource;

            Assert.AreEqual(new TimeOnly(10, 15), resource.ListValues(property).Single());

            resource.RemoveProperty(property, new TimeOnly(10, 15));
            resource.Commit();

            CollectionAssert.IsEmpty(Datatypes(_r1, "semio:test:unmapped"));
        }

        /// <summary>
        /// A resource that was never synchronized is replaced as a whole, which is an update of its own.
        /// </summary>
        [Test]
        public virtual void ATimeOnAReplacedResourceIsWritten()
        {
            SeedLiteral(_r1, Term + "time", Typed("10:15:00", "time"), StoredTermThing);

            var thing = new StoredTermThing(_r1) { Model = Model1, IsNew = false, Time = new TimeOnly(11, 15) };
            thing.Commit();

            Assert.AreEqual(new TimeOnly(11, 15), SelectValue(_r1, Term + "time"));
        }

        /// <summary>
        /// A <c>TimeOnly</c> finds its resource as a bound query parameter.
        /// </summary>
        [Test]
        public virtual void ATimeFindsItsResourceAsAParameter()
        {
            SeedLiteral(_r1, Term + "time", Typed("10:15:00", "time"), StoredTermThing);
            SeedLiteral(_r2, Term + "time", Typed("11:15:00", "time"), StoredTermThing);

            var bound = Model1.GetBindings(new SparqlQuery("SELECT ?s WHERE { ?s @p ?o FILTER(?o = @t) }")
                .Bind("@p", new Uri(Term + "time"))
                .Bind("@t", new TimeOnly(10, 15))).Single();

            Assert.AreEqual(_r1, bound["s"]);
        }

        /// <summary>
        /// A <c>TimeOnly</c> finds its resource as a LINQ constant.
        /// </summary>
        [Test]
        public virtual void ATimeFindsItsResourceInLinq()
        {
            SeedLiteral(_r1, Term + "time", Typed("10:15:00", "time"), StoredTermThing);
            SeedLiteral(_r2, Term + "time", Typed("11:15:00", "time"), StoredTermThing);

            var time = new TimeOnly(10, 15);

            Assert.AreEqual(_r1, Model1.AsQueryable<StoredTermThing>().Where(t => t.Time == time).Single().Uri);
        }

        /// <summary>
        /// A <c>TimeOnly</c> compares in LINQ as it does in .NET, also where the stored time has a zone.
        /// </summary>
        /// <remarks>
        /// With <c>!=</c>, <c>&lt;</c> and <c>&gt;</c>, the in-memory store returned nothing.
        /// </remarks>
        [Test]
        public virtual void TimesCompareInLinqAsInDotNet()
        {
            string[] times = { "00:00:00", "10:15:00", "10:15:00Z", "10:15:00.500", "12:15:00+02:00", "23:59:59.5-05:00" };

            for (int i = 0; i < times.Length; i++)
            {
                SeedLiteral(BaseUri.GetUriRef("time-" + i), Term + "time", Typed(times[i], "time"), StoredTermThing);
                SeedLiteral(BaseUri.GetUriRef("time-" + i), Term + "times", Typed(times[i], "time"), StoredTermThing);
            }

            SeedLiteral(BaseUri.GetUriRef("time-none"), Term + "note", "\"no time\"", StoredTermThing);

            var things = Model1.AsQueryable<StoredTermThing>();
            var expected = things.ToList().Select(t => new { t.Uri, t.Time }).ToList();

            Assert.AreEqual(times.Length + 1, expected.Count);

            foreach (TimeOnly time in new[] { new TimeOnly(0, 0), new TimeOnly(10, 15), new TimeOnly(10, 15, 0, 500), new TimeOnly(12, 0) })
            {
                var set = new[] { time, new TimeOnly(12, 15) };

                AssertSame(things.Where(t => t.Time == time), expected.Where(t => t.Time == time).Select(t => t.Uri), "== " + time);
                AssertSame(things.Where(t => t.Time != time), expected.Where(t => t.Time != time).Select(t => t.Uri), "!= " + time);
                AssertSame(things.Where(t => t.Time < time), expected.Where(t => t.Time < time).Select(t => t.Uri), "< " + time);
                AssertSame(things.Where(t => t.Time >= time), expected.Where(t => t.Time >= time).Select(t => t.Uri), ">= " + time);
                AssertSame(things.Where(t => set.Contains(t.Time)), expected.Where(t => set.Contains(t.Time)).Select(t => t.Uri), "in " + time);
                AssertSame(things.Where(t => t.Times.Any(x => x > time)), expected.Where(t => t.Time > time).Select(t => t.Uri), "any > " + time);
            }

            CollectionAssert.AreEqual(expected.Select(t => t.Time).OrderBy(t => t), things.OrderBy(t => t.Time).Select(t => t.Time).ToList());
            CollectionAssert.AreEquivalent(expected.Select(t => t.Time), things.Select(t => new { t.Time, t.Uri }).ToList().Select(t => t.Time));
            Assert.AreEqual(expected.Max(t => t.Time), things.Max(t => t.Time));
        }

        #endregion

        #region xsd:byte, xsd:unsignedByte and xsd:duration

        /// <summary>
        /// Both byte types can be written and read. They had no serializer, so a commit threw.
        /// </summary>
        [Test]
        public virtual void BytesRoundTrip()
        {
            var thing = Model1.CreateResource<StoredTermThing>(_r1);
            thing.UnsignedByte = 200;
            thing.SignedByte = -5;
            thing.AddProperty(Property("semio:test:unmapped"), (byte)200);
            thing.Commit();

            thing = Model1.GetResource<StoredTermThing>(_r1);

            Assert.AreEqual((byte)200, thing.UnsignedByte);
            Assert.AreEqual((sbyte)-5, thing.SignedByte);
            Assert.AreEqual(200, Convert.ToInt32(thing.ListValues(Property("semio:test:unmapped")).Single()),
                "Some stores turn every integer datatype into one, so the .NET type may differ.");

            thing.UnsignedByte = 201;
            thing.SignedByte = null;
            thing.Commit();

            Assert.AreEqual(201, Convert.ToInt32(SelectValue(_r1, Term + "unsignedByte")));
            CollectionAssert.IsEmpty(Datatypes(_r1, Term + "signedByte"));
        }

        /// <summary>
        /// A duration of years or months is no <c>TimeSpan</c>, so it stays what it is and out of a
        /// <c>TimeSpan</c> property.
        /// </summary>
        /// <remarks>
        /// <c>P1Y</c> read as 365 days and was written back as <c>P365D</c>, a different value (#85).
        /// </remarks>
        [Test]
        public virtual void ADurationOfYearsOrMonthsKeepsItsLiteral()
        {
            SeedLiteral(_r1, Term + "duration", Typed("P1Y", "duration"), StoredTermThing);
            SeedLiteral(_r2, Term + "duration", Typed("PT36H", "duration"), StoredTermThing);

            var year = Model1.GetResource<StoredTermThing>(_r1);
            var hours = Model1.GetResource<StoredTermThing>(_r2);

            Assert.IsNull(year.Duration);
            Assert.AreEqual(new TypedLiteral("P1Y", new Uri(Xsd + "duration")), year.ListValues(Property(Term + "duration")).Single());
            Assert.AreEqual(TimeSpan.FromHours(36), hours.Duration);

            var stored = StoredLiteral(_r2, Term + "duration");

            year.Note = hours.Note = "edited";
            year.Commit();
            hours.Commit();

            Assert.AreEqual("P1Y", StoredLiteral(_r1, Term + "duration").Value);
            Assert.AreEqual(stored, StoredLiteral(_r2, Term + "duration"), "Trinity itself would write P1DT12H.");
        }

        #endregion

        #region Datatypes with no .NET type

        /// <summary>
        /// Literals of the datatypes Trinity has no .NET type for, and of known ones in a form it does not write.
        /// </summary>
        protected static IEnumerable<TestCaseData> Literals()
        {
            var literals = new[]
            {
                new[] { "2026", "gYear" }, new[] { "2026-09", "gYearMonth" }, new[] { "--09", "gMonth" },
                new[] { "--09-21", "gMonthDay" }, new[] { "---21", "gDay" }, new[] { "---21+02:00", "gDay" },
                new[] { "a b", "normalizedString" }, new[] { "a", "token" }, new[] { "de", "language" },
                new[] { "a", "Name" }, new[] { "a", "NCName" }, new[] { "a", "NMTOKEN" },
                new[] { "a", "ID" }, new[] { "a", "IDREF" }, new[] { "a", "ENTITY" },
                new[] { "0FB7", "hexBinary" },
                new[] { "7", "positiveInteger" }, new[] { "-7", "negativeInteger" }, new[] { "-7", "nonPositiveInteger" },
                new[] { "7", "nonNegativeInteger" }, new[] { "7", "integer" }, new[] { "007", "integer" },
                new[] { "true", "boolean_" }
            };

            return literals.Select(l => new TestCaseData(l[0], new UriRef(Xsd + l[1])).SetName("{m}(" + l[1] + " " + l[0] + ")"))
                .Append(new TestCaseData("\"a\\\r\n", new UriRef("http://example.org/datatype#own")).SetName("{m}(datatype of one's own)"));
        }

        /// <summary>
        /// A literal keeps its text and datatype through a <see cref="TypedLiteral"/> property, an unmapped value
        /// and a bound parameter.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Each of these but the integers read as a string, so writing the value back made it an
        /// <c>xsd:string</c> (#85).
        /// </para>
        /// <para>
        /// Compared with what the server itself says it holds, not with what was sent: a store may rewrite a
        /// literal when it is stored. Oxigraph makes every integer an <c>xsd:integer</c>, and Virtuoso drops
        /// leading zeros.
        /// </para>
        /// </remarks>
        [TestCaseSource(nameof(Literals))]
        public virtual void ALiteralKeepsItsTextAndDatatype(string lexical, UriRef datatype)
        {
            string term = SparqlSerializer.SerializeTypedLiteral(lexical, datatype);

            SeedLiteral(_r1, Term + "literal", term, StoredTermThing);
            SeedLiteral(_r1, Term + "literals", term, StoredTermThing);
            SeedLiteral(_r1, Term + "unmapped", term, StoredTermThing);

            var stored = StoredLiteral(_r1, Term + "literal");
            var thing = Model1.GetResource<StoredTermThing>(_r1);

            Assert.AreEqual(stored, thing.Literal, "mapped");
            CollectionAssert.AreEqual(new[] { stored }, thing.Literals, "mapped, list");
            Assert.AreEqual(XsdTypeMapper.DeserializeTerm(stored), thing.ListValues(Property(Term + "unmapped")).Single(), "unmapped");
            Assert.AreEqual(XsdTypeMapper.DeserializeTerm(stored), SelectValue(_r1, Term + "literal"), "binding");

            var copy = Model1.CreateResource<StoredTermThing>(_r2);
            copy.Literal = thing.Literal;
            copy.AddProperty(Property(Term + "unmapped"), stored);
            copy.Commit();

            Assert.AreEqual(stored, StoredLiteral(_r2, Term + "literal"), "written by a mapped property");
            Assert.AreEqual(stored, StoredLiteral(_r2, Term + "unmapped"), "written as an unmapped value");

            var subjects = Model1.GetBindings(new SparqlQuery("SELECT ?s WHERE { ?s @p @v }")
                .Bind("@p", new Uri(Term + "literal"))
                .Bind("@v", stored)).Select(b => b["s"]);

            CollectionAssert.AreEquivalent(new[] { _r1, _r2 }, subjects, "bound parameter");
        }

        /// <summary>
        /// A <see cref="TypedLiteral"/> finds its resource as a LINQ constant.
        /// </summary>
        [TestCaseSource(nameof(Literals))]
        public virtual void ATypedLiteralFindsItsResourceInLinq(string lexical, UriRef datatype)
        {
            SeedLiteral(_r1, Term + "literal", SparqlSerializer.SerializeTypedLiteral(lexical, datatype), StoredTermThing);
            SeedLiteral(_r2, Term + "literal", "\"something else\"", StoredTermThing);

            var literal = StoredLiteral(_r1, Term + "literal");

            Assert.AreEqual(_r1, Model1.AsQueryable<StoredTermThing>().Where(t => t.Literal == literal).Single().Uri);
        }

        /// <summary>
        /// A <see cref="TypedLiteral"/> compares in LINQ as it does in .NET, by text and datatype.
        /// </summary>
        /// <remarks>
        /// SPARQL's <c>=</c> compares by value, so it also found another datatype with the same value, and
        /// <c>!=</c> dropped every datatype the store does not know.
        /// </remarks>
        [Test]
        public virtual void TypedLiteralsCompareInLinqAsInDotNet()
        {
            string[] terms =
            {
                Typed("7", "integer"), Typed("7.0", "decimal"), Typed("7.0E0", "double"), Typed("0.30000000000000004", "double"), Typed("NaN", "double"), Typed("INF", "double"),
                Typed("a", "token"), Typed("a", "string"), "\"a\"^^<http://example.org/datatype#own>", "\"a\"@de", "<http://example.org/a>",
                Typed("2026-09-21+02:00", "date"), Typed("2026-09-21T10:15:00Z", "dateTime"), Typed("10:15:00", "time"), Typed("2026", "gYear")
            };

            for (int i = 0; i < terms.Length; i++)
            {
                SeedLiteral(BaseUri.GetUriRef("term-" + i), Term + "literal", terms[i], StoredTermThing);
                SeedLiteral(BaseUri.GetUriRef("term-" + i), Term + "literals", terms[i], StoredTermThing);
            }

            var things = Model1.AsQueryable<StoredTermThing>();
            var expected = things.ToList().Select(t => new { t.Uri, t.Literal, Count = t.Literals.Count }).ToList();

            Assert.AreEqual(terms.Length, expected.Count);
            Assert.AreEqual(2, expected.Count(t => t.Literal == null), "Neither a tagged literal nor a link is read.");

            foreach (TypedLiteral literal in expected.Select(t => t.Literal).Where(l => l != null))
            {
                var set = new[] { literal, new TypedLiteral("a", new Uri(Xsd + "token")) };

                AssertSame(things.Where(t => t.Literal == literal), expected.Where(t => t.Literal == literal).Select(t => t.Uri), "== " + literal);
                AssertSame(things.Where(t => t.Literal != literal), expected.Where(t => t.Literal != literal).Select(t => t.Uri), "!= " + literal);
                AssertSame(things.Where(t => set.Contains(t.Literal)), expected.Where(t => set.Contains(t.Literal)).Select(t => t.Uri), "in " + literal);
                AssertSame(things.Where(t => t.Literals.Any(l => l == literal)), expected.Where(t => t.Literal == literal).Select(t => t.Uri), "any == " + literal);
            }

            AssertSame(things.Where(t => t.Literal == null), expected.Where(t => t.Literal == null).Select(t => t.Uri), "== null");
            AssertSame(things.Where(t => t.Literals.Count == 0), expected.Where(t => t.Count == 0).Select(t => t.Uri), "Count");

            var literals = expected.Select(t => t.Literal).Where(l => l != null).ToList();

            CollectionAssert.AreEquivalent(literals, things.Select(t => t.Literal).ToList());

            // A row for each, so the store must not have counted the tagged literal and the link.
            Assert.AreEqual(literals.Count, things.Select(t => t.Literal).Take(literals.Count).ToList().Count);
            Assert.AreEqual(literals.Count, things.Select(t => new { t.Literal }).Take(literals.Count).ToList().Count(t => t.Literal != null));
        }

        /// <summary>
        /// Two <see cref="TypedLiteral"/> members are compared by text and datatype, too.
        /// </summary>
        [Test]
        public virtual void TwoTypedLiteralMembersCompareInLinqAsInDotNet()
        {
            SeedLiteral(_r1, Term + "literal", Typed("7", "integer"), StoredTermThing);
            SeedLiteral(_r1, Term + "literals", Typed("7", "integer"), StoredTermThing);
            SeedLiteral(_r2, Term + "literal", Typed("7", "integer"), StoredTermThing);
            SeedLiteral(_r2, Term + "literals", Typed("7.0", "decimal"), StoredTermThing);

            var things = Model1.AsQueryable<StoredTermThing>();

            AssertSame(things.Where(t => t.Literals.Any(l => l == t.Literal)), new[] { _r1 }, "==");
            AssertSame(things.Where(t => t.Literals.Any(l => l != t.Literal)), new[] { _r2 }, "!=");
        }

        /// <summary>
        /// A literal the caller added can be found and removed again, before and after a reload.
        /// </summary>
        /// <remarks>
        /// An <c>xsd:integer</c> reads back as an <c>Int32</c>, so a caller holding the literal would no longer
        /// have found it.
        /// </remarks>
        [TestCase("7", "integer")]
        [TestCase("7", "int")]
        [TestCase("a", "token")]
        public virtual void ATypedLiteralCanBeFoundAndRemoved(string lexical, string datatype)
        {
            var property = Property(Term + "unmapped");
            var literal = new TypedLiteral(lexical, new Uri(Xsd + datatype));

            var thing = Model1.CreateResource<StoredTermThing>(_r1);
            thing.AddProperty(property, literal);

            Assert.IsTrue(thing.HasProperty(property, literal), "before the commit");

            thing.Commit();
            literal = StoredLiteral(_r1, Term + "unmapped");
            thing = Model1.GetResource<StoredTermThing>(_r1);

            Assert.IsTrue(thing.HasProperty(property, literal), "after a reload");
            Assert.IsFalse(thing.HasProperty(property, new TypedLiteral(lexical, new Uri(Xsd + "gDay"))), "another datatype");

            thing.RemoveProperty(property, literal);
            thing.Commit();

            CollectionAssert.IsEmpty(Datatypes(_r1, Term + "unmapped"));
        }

        /// <summary>
        /// A <see cref="string"/> property keeps reading the text of a datatype with no .NET type, in a projection
        /// too.
        /// </summary>
        [Test]
        public virtual void AStringPropertyReadsTheTextOfAnUnknownDatatype()
        {
            SeedLiteral(_r1, Term + "text", Typed("a", "token"), StoredTermThing);

            Assert.AreEqual("a", Model1.GetResource<StoredTermThing>(_r1).Text);
            CollectionAssert.AreEqual(new[] { "a" }, Model1.AsQueryable<StoredTermThing>().Select(t => t.Text).ToList());
        }

        #endregion

        #region xsd:anyURI

        /// <summary>
        /// An <c>xsd:anyURI</c> written by another writer reads as an <see cref="AnyUri"/> on every read path.
        /// </summary>
        /// <remarks>
        /// It read as a <see cref="Uri"/>, which is written back as an IRI, and the in-memory store's
        /// bindings could not tell it from an IRI.
        /// </remarks>
        [Test]
        public virtual void AnAnyUriReadsAsAnAnyUri()
        {
            SeedLiteral(_r1, "semio:test:location", Typed("https://example.org/ds.pdf", "anyURI"), "semio:test:Datasheet");

            var expected = new AnyUri("https://example.org/ds.pdf");

            Assert.AreEqual(expected, Model1.GetResource<Datasheet>(_r1).Location, "mapped");
            Assert.AreEqual(expected, Model1.GetResource(_r1).ListValues(Property("semio:test:location")).Single(), "unmapped");
            Assert.AreEqual(expected, SelectValue(_r1, "semio:test:location"), "binding");
        }

        /// <summary>
        /// An <see cref="AnyUri"/> property writes a literal, scalar and collection, relative references
        /// included, and editing or clearing it replaces the value. A <see cref="UriRef"/> stays an IRI.
        /// </summary>
        [Test]
        public virtual void AMappedAnyUriRoundTripsAsALiteral()
        {
            var sheet = Model1.CreateResource<Datasheet>(_r1);
            sheet.Location = new AnyUri("https://example.org/ds.pdf");
            sheet.Mirrors.Add(new AnyUri("https://mirror.example.org/ds.pdf"));
            sheet.Mirrors.Add(new AnyUri("ds.pdf"));
            sheet.Publisher = new UriRef("https://example.org/publisher");
            sheet.Commit();

            var reloaded = Model1.GetResource<Datasheet>(_r1);

            Assert.AreEqual(new AnyUri("https://example.org/ds.pdf"), reloaded.Location);
            CollectionAssert.AreEquivalent(new[] { new AnyUri("https://mirror.example.org/ds.pdf"), new AnyUri("ds.pdf") }, reloaded.Mirrors,
                "A relative reference is a valid anyURI and is kept verbatim.");
            Assert.AreEqual(new UriRef("https://example.org/publisher"), reloaded.Publisher, "A UriRef is still an IRI.");

            // An IRI has no datatype, so DATATYPE() leaves it unbound. Not isLiteral(): Virtuoso binds a
            // computed boolean as an integer (#80), and Oxigraph cannot parse "isLiteral (" (#78).
            CollectionAssert.AreEqual(new[] { new UriRef(Xsd + "anyURI") }, Datatypes(_r1, "semio:test:location"));
            CollectionAssert.AreEqual(new[] { new UriRef(Xsd + "anyURI"), new UriRef(Xsd + "anyURI") }, Datatypes(_r1, "semio:test:mirror"));
            CollectionAssert.IsEmpty(Datatypes(_r1, "semio:test:publisher"), "The UriRef must be written as an IRI.");

            reloaded.Location = new AnyUri("https://example.org/ds-v2.pdf");
            reloaded.Mirrors.Remove(new AnyUri("ds.pdf"));
            reloaded.Commit();

            var edited = Model1.GetResource<Datasheet>(_r1);

            Assert.AreEqual(new AnyUri("https://example.org/ds-v2.pdf"), edited.Location);
            CollectionAssert.AreEqual(new[] { new AnyUri("https://mirror.example.org/ds.pdf") }, edited.Mirrors);
            Assert.AreEqual(1, Model1.GetResource(_r1).ListValues(Property("semio:test:location")).Count(),
                "Editing an anyURI must replace it, not add a second one.");

            edited.Location = null;
            edited.Commit();

            Assert.IsNull(Model1.GetResource<Datasheet>(_r1).Location);
        }

        /// <summary>
        /// An <see cref="AnyUri"/> written through the unmapped surface is a literal too, and a
        /// <see cref="Uri"/> is still an IRI.
        /// </summary>
        [Test]
        public virtual void AnUnmappedAnyUriRoundTrips()
        {
            var resource = Model1.CreateResource(_r1);
            resource.AddProperty(Property("semio:test:anyLocation"), new AnyUri("https://example.org/ds.pdf"));
            resource.AddProperty(Property("semio:test:anyLink"), new Uri("https://example.org/ds.pdf"));
            resource.Commit();

            var reloaded = Model1.GetResource(_r1);

            Assert.AreEqual(new AnyUri("https://example.org/ds.pdf"), reloaded.ListValues(Property("semio:test:anyLocation")).Single());
            Assert.IsNotInstanceOf<AnyUri>(reloaded.ListValues(Property("semio:test:anyLink")).Single(), "A Uri value is an IRI.");
            CollectionAssert.AreEqual(new[] { new UriRef(Xsd + "anyURI") }, Datatypes(_r1, "semio:test:anyLocation"));
            CollectionAssert.IsEmpty(Datatypes(_r1, "semio:test:anyLink"));

            reloaded.RemoveProperty(Property("semio:test:anyLocation"), new AnyUri("https://example.org/ds.pdf"));
            reloaded.Commit();

            CollectionAssert.IsEmpty(Model1.GetResource(_r1).ListValues(Property("semio:test:anyLocation")));
            Assert.AreEqual(1, Model1.GetResource(_r1).ListValues(Property("semio:test:anyLink")).Count(),
                "Removing the literal must not remove the IRI with the same text.");
        }

        /// <summary>
        /// An <see cref="AnyUri"/> property can be projected in LINQ, alone and into an object.
        /// </summary>
        /// <remarks>
        /// It is the one mapped literal type that is a class, apart from <c>string</c>, and the translator
        /// took only strings and value types for literals. A resource without the property yields no row, as
        /// for a string.
        /// </remarks>
        [Test]
        public virtual void AnAnyUriCanBeProjected()
        {
            var sheet = Model1.CreateResource<Datasheet>(_r1);
            sheet.Location = new AnyUri("https://example.org/ds.pdf");
            sheet.Commit();

            Model1.CreateResource<Datasheet>(_r2).Commit();

            var expected = new[] { new AnyUri("https://example.org/ds.pdf") };

            CollectionAssert.AreEqual(expected, Model1.AsQueryable<Datasheet>().Select(d => d.Location).ToList());
            CollectionAssert.AreEqual(expected, Model1.AsQueryable<Datasheet>().Select(d => new { d.Location }).ToList().Select(d => d.Location));
        }

        /// <summary>
        /// A <see cref="UriRef"/> property over <c>xsd:anyURI</c> data reads it, scalar and collection alike, and
        /// a commit that doesn't touch the value leaves the literal as it is.
        /// </summary>
        /// <remarks>
        /// So a model declared before <see cref="AnyUri"/> existed keeps reading its data, as a <c>DateTime</c>
        /// property does over an <c>xsd:date</c>. It read <c>null</c> for a while, without an error.
        /// </remarks>
        [Test]
        public virtual void AUriRefPropertyReadsAnAnyUri()
        {
            SeedLiteral(_r1, "semio:test:publisher", Typed("https://Example.org/acme#us", "anyURI"), "semio:test:Datasheet");
            SeedLiteral(_r1, "semio:test:seeAlso", Typed("https://example.org/a", "anyURI"), "semio:test:Datasheet");
            SeedLiteral(_r1, "semio:test:seeAlso", "<https://example.org/b>", "semio:test:Datasheet");

            var sheet = Model1.GetResource<Datasheet>(_r1);

            Assert.AreEqual("https://Example.org/acme#us", sheet.Publisher?.OriginalString);
            CollectionAssert.AreEquivalent(new[] { new UriRef("https://example.org/a"), new UriRef("https://example.org/b") }, sheet.SeeAlso);
            Assert.AreEqual(1, sheet.ListValues(Property("semio:test:publisher")).Count());
            Assert.IsFalse(sheet.HasUnsavedChanges());

            sheet.Location = new AnyUri("ds.pdf");
            sheet.Commit();

            CollectionAssert.AreEqual(new[] { new UriRef(Xsd + "anyURI") }, Datatypes(_r1, "semio:test:publisher"),
                "Committing another property must not rewrite the literal.");
            Assert.AreEqual(sheet.Publisher, Model1.GetResource<Datasheet>(_r1).Publisher);
        }

        /// <summary>
        /// An anyURI that cannot be an IRI does not land in a <see cref="UriRef"/> property and stays reachable.
        /// </summary>
        /// <remarks>
        /// A relative reference has no resource identity, and <c>/ds.pdf</c> counts only because .NET takes a
        /// rooted path for an absolute file URI on Linux. An IRI with a character SPARQL forbids could not be
        /// written, so the snapshot taken on read would make the whole resource unreadable.
        /// </remarks>
        [TestCase("ds.pdf")]
        [TestCase("/ds.pdf")]
        [TestCase("https://example.org/a b\"c")]
        public virtual void AUriRefPropertyLeavesAnAnyUriThatIsNoIri(string lexical)
        {
            SeedLiteral(_r1, "semio:test:publisher", Typed(lexical, "anyURI"), "semio:test:Datasheet");

            var sheet = Model1.GetResource<Datasheet>(_r1);

            Assert.IsNull(sheet.Publisher);
            Assert.AreEqual(new AnyUri(lexical), sheet.ListValues(Property("semio:test:publisher")).Single());
        }

        /// <summary>
        /// An <see cref="AnyUri"/> the caller adds stays a literal, whatever the property is declared as.
        /// </summary>
        [Test]
        public virtual void AnAnyUriAddedToAUriRefPropertyIsWrittenAsALiteral()
        {
            var sheet = Model1.CreateResource<Datasheet>(_r1);
            sheet.AddProperty(Property("semio:test:publisher"), new AnyUri("https://example.org/acme"));

            Assert.IsNull(sheet.Publisher);

            sheet.Commit();

            CollectionAssert.AreEqual(new[] { new UriRef(Xsd + "anyURI") }, Datatypes(_r1, "semio:test:publisher"));
        }

        /// <summary>
        /// An anyURI and an IRI with the same text are two values, and the mapping takes only the literal.
        /// </summary>
        [Test]
        public virtual void AnAnyUriAndAnIriWithTheSameTextStayApart()
        {
            SeedLiteral(_r1, "semio:test:location", Typed("https://example.org/ds.pdf", "anyURI"), "semio:test:Datasheet");
            SeedLiteral(_r1, "semio:test:location", "<https://example.org/ds.pdf>", "semio:test:Datasheet");

            Assert.AreEqual(new AnyUri("https://example.org/ds.pdf"), Model1.GetResource<Datasheet>(_r1).Location);

            var values = Model1.GetResource(_r1).ListValues(Property("semio:test:location")).ToList();

            Assert.AreEqual(2, values.Count);
            Assert.AreEqual(1, values.OfType<AnyUri>().Count());
        }

        /// <summary>
        /// An anyURI holding quotes, an apostrophe and a backslash is stored exactly (ADR-0052).
        /// </summary>
        [Test]
        public virtual void AnAnyUriHoldingQuotesAndBackslashesRoundTrips()
        {
            var location = new AnyUri("https://example.org/a'b\"c\\d");

            var sheet = Model1.CreateResource<Datasheet>(_r1);
            sheet.Location = location;
            sheet.Commit();

            Assert.AreEqual(location, Model1.GetResource<Datasheet>(_r1).Location);
            Assert.AreEqual(1, Model1.GetResource(_r1).ListValues(Property("semio:test:location")).Count());
        }

        /// <summary>
        /// An <see cref="AnyUri"/> finds its resource as a bound query parameter and as a LINQ constant.
        /// </summary>
        [Test]
        public virtual void AnAnyUriFindsItsResourceInAQuery()
        {
            var sheet = Model1.CreateResource<Datasheet>(_r1);
            sheet.Location = new AnyUri("https://example.org/ds.pdf");
            sheet.Commit();

            var other = Model1.CreateResource<Datasheet>(_r2);
            other.Location = new AnyUri("https://example.org/other.pdf");
            other.Commit();

            var bound = Model1.GetBindings(new SparqlQuery("SELECT ?s WHERE { ?s @p ?o FILTER(?o = @u) }")
                .Bind("@p", new Uri("semio:test:location"))
                .Bind("@u", new AnyUri("https://example.org/ds.pdf"))).Single();

            Assert.AreEqual(_r1, bound["s"], "bound parameter");

            // A reference type, so no COALESCE: this runs on Oxigraph too (#78).
            var location = new AnyUri("https://example.org/ds.pdf");

            Assert.AreEqual(_r1, Model1.AsQueryable<Datasheet>().Where(d => d.Location == location).Single().Uri, "LINQ");
        }

        #endregion

        #region xsd:boolean_

        /// <summary>
        /// The update the changelog gives for legacy <c>xsd:boolean_</c> data rewrites it, in the model's graph.
        /// </summary>
        /// <remarks>
        /// Keep the two in step. The first version named no graph: it changed nothing on four stores, and on
        /// GraphDB it removed the values from the model.
        /// </remarks>
        [Test]
        public virtual void TheChangelogUpdateRewritesLegacyBooleans()
        {
            SeedLiteral(_r1, "semio:test:flag", Typed("true", "boolean_"));

            Assert.AreEqual(new TypedLiteral("true", new Uri(Xsd + "boolean_")), SelectValue(_r1, "semio:test:flag"));

            Model1.ExecuteUpdate(new SparqlUpdate(@"
                WITH @model
                DELETE { ?s ?p ?o } INSERT { ?s ?p ?b }
                WHERE { ?s ?p ?o FILTER(DATATYPE(?o) = <http://www.w3.org/2001/XMLSchema#boolean_>)
                        BIND(STRDT(STR(?o), <http://www.w3.org/2001/XMLSchema#boolean>) AS ?b) }")
                .Bind("@model", Model1));

            Assert.AreEqual(true, SelectValue(_r1, "semio:test:flag"));
        }

        #endregion

        #region Helpers

        private static string Typed(string lexical, string datatype)
        {
            return SparqlSerializer.SerializeTypedLiteral(lexical, new Uri(Xsd + datatype));
        }

        private static Property Property(string uri)
        {
            return new Property(new Uri(uri));
        }

        private void SeedLiteral(Uri subject, string predicate, string term, string type = "semio:test:DatedThing")
        {
            // The term is written as another writer would write it, so the stored term is not Trinity's own
            // serialization of the value it reads as.
            Model1.ExecuteUpdate(new SparqlUpdate("INSERT DATA { GRAPH @g { @s a @t ; @p " + term + " } }")
                .Bind("@g", Model1)
                .Bind("@s", subject)
                .Bind("@t", new Uri(type))
                .Bind("@p", new Uri(predicate)));
        }

        private static void AssertSame(IEnumerable<StoredTermThing> actual, IEnumerable<UriRef> expected, string message)
        {
            CollectionAssert.AreEquivalent(
                expected.Select(u => u.OriginalString), actual.ToList().Select(t => t.Uri.OriginalString), message);
        }

        private object SelectValue(Uri subject, string predicate)
        {
            return Model1.GetBindings(new SparqlQuery("SELECT ?o WHERE { @s @p ?o }")
                .Bind("@s", subject)
                .Bind("@p", new Uri(predicate))).Single()["o"];
        }

        /// <summary>
        /// The one literal a property holds, as the server itself describes it.
        /// </summary>
        private TypedLiteral StoredLiteral(Uri subject, string predicate)
        {
            var binding = Model1.GetBindings(new SparqlQuery("SELECT (STR(?o) AS ?text) (DATATYPE(?o) AS ?dt) WHERE { @s @p ?o }")
                .Bind("@s", subject)
                .Bind("@p", new Uri(predicate))).Single();

            return new TypedLiteral((string)binding["text"], (UriRef)binding["dt"]);
        }

        /// <summary>
        /// The datatype of each stored value; an IRI has none, so it contributes nothing.
        /// </summary>
        private List<object> Datatypes(Uri subject, string predicate)
        {
            return Model1.GetBindings(new SparqlQuery("SELECT (DATATYPE(?o) AS ?dt) WHERE { @s @p ?o }")
                .Bind("@s", subject)
                .Bind("@p", new Uri(predicate)))
                .Where(b => b.ContainsKey("dt"))
                .Select(b => b["dt"])
                .ToList();
        }

        #endregion

        #endregion
    }
}
