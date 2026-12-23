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
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Semiodesk.Trinity.Ontologies;
using Semiodesk.Trinity.Tests.Linq;

namespace Semiodesk.Trinity.Tests.Store
{
    /// <summary>
    /// Store-independent behaviour of <see cref="ILayeredModel"/>: a read view over
    /// <c>baseline</c> + <c>additions</c> - <c>removals</c>.
    /// </summary>
    /// <remarks>
    /// These run against every backend that has a fixture, because the union half of the overlay is
    /// exactly where backends differ — an in-memory-only test would prove very little here. That is
    /// not a theoretical concern: adding the Fuseki fixture (ADR-0043) found that the overlay's
    /// dataset clause was emitted twice, which Virtuoso and GraphDB tolerate and Jena rejects.
    /// </remarks>
    [TestFixture]
    public abstract class LayeredModelTest<T> : StoreTest<T> where T : IStoreTestSetup
    {
        #region Members

        protected IModel Baseline;

        protected IModel Additions;

        protected IModel Removals;

        protected ILayeredModel View;

        protected UriRef R1;

        protected UriRef R2;

        #endregion

        #region Setup

        [SetUp]
        public override void SetUp()
        {
            base.SetUp();

            OntologyDiscovery.AddNamespace("ex", new Uri("http://example.org/"));

            Baseline = Store.GetModel(BaseUri.GetUriRef("layer-baseline"));
            Additions = Store.GetModel(BaseUri.GetUriRef("layer-additions"));
            Removals = Store.GetModel(BaseUri.GetUriRef("layer-removals"));

            if (!Baseline.IsEmpty) Baseline.Clear();
            if (!Additions.IsEmpty) Additions.Clear();
            if (!Removals.IsEmpty) Removals.Clear();

            View = Store.CreateLayeredModel(Baseline.Uri, Additions.Uri, Removals.Uri);

            R1 = BaseUri.GetUriRef("lr1");
            R2 = BaseUri.GetUriRef("lr2");
        }

        // Named differently from the base TearDown, which is not virtual. NUnit runs both.
        [TearDown]
        public void TearDownLayers()
        {
            Baseline.Clear();
            Additions.Clear();
            Removals.Clear();
        }

        #endregion

        #region Helpers

        /// <summary>
        /// Stages a removal by copying the matching triples out of the baseline into the removals
        /// graph.
        /// </summary>
        /// <remarks>
        /// Copying rather than re-serializing the value is deliberate: the staged triple has to be
        /// term-identical to the baseline's, and stores do not agree on literal normalization —
        /// Virtuoso 7 turns a plain literal into <c>xsd:string</c> and does not equate the two. A
        /// server-side copy is immune to that, and is also how a real staging layer would record a
        /// removal.
        /// </remarks>
        protected void StageRemoval(Uri subject, Property predicate)
        {
            var update = new SparqlUpdate(
                "INSERT { GRAPH @removals { ?s ?p ?o } } " +
                "WHERE { GRAPH @baseline { ?s ?p ?o . FILTER (?s = @subject && ?p = @predicate) } }")
                .Bind("@removals", Removals)
                .Bind("@baseline", Baseline)
                .Bind("@subject", subject)
                .Bind("@predicate", predicate.Uri);

            Removals.ExecuteUpdate(update);
        }

        /// <summary>
        /// Stages every triple of a subject for removal.
        /// </summary>
        protected void StageRemovalOfEverything(Uri subject)
        {
            var update = new SparqlUpdate(
                "INSERT { GRAPH @removals { ?s ?p ?o } } " +
                "WHERE { GRAPH @baseline { ?s ?p ?o . FILTER (?s = @subject) } }")
                .Bind("@removals", Removals)
                .Bind("@baseline", Baseline)
                .Bind("@subject", subject);

            Removals.ExecuteUpdate(update);
        }

        /// <summary>
        /// Asserts whether a triple is visible through the view, without going through the mapped
        /// API — so a failure points at the overlay rather than at resource materialization.
        /// </summary>
        protected bool VisibleThroughView(Uri subject, Property predicate)
        {
            return View.GetResource(subject).ListValues(predicate).Any();
        }

        protected bool PresentIn(IModel model, Uri subject, Property predicate)
        {
            var query = new SparqlQuery("ASK FROM @graph { @subject @predicate ?o . }")
                .Bind("@graph", model)
                .Bind("@subject", subject)
                .Bind("@predicate", predicate.Uri);

            return model.ExecuteQuery(query).GetAnwser();
        }

        /// <summary>
        /// Creates a typed resource with a single string value in the baseline.
        /// </summary>
        protected MappingTestClass GivenBaselineResource(UriRef uri, string value)
        {
            var resource = Baseline.CreateResource<MappingTestClass>(uri);
            resource.uniqueStringTest = value;
            resource.Commit();

            return resource;
        }

        /// <summary>
        /// Creates an attribute-mapped resource in the baseline. The LINQ provider resolves
        /// predicates from <c>[RdfProperty]</c>, which the <c>PropertyMapping</c>-style test classes
        /// do not carry, so LINQ assertions use this object model instead.
        /// </summary>
        protected Agent GivenBaselineAgent(UriRef uri, string firstName)
        {
            var agent = Baseline.CreateResource<Agent>(uri);
            agent.FirstName = firstName;
            agent.Commit();

            return agent;
        }

        #endregion

        #region Acceptance criteria

        [Test]
        public virtual void RemovedTripleIsInvisibleThroughViewButRemainsInBaseline()
        {
            GivenBaselineResource(R1, "baseline value");

            Assert.IsTrue(VisibleThroughView(R1, to.uniqueStringTest), "precondition: visible before staging");

            StageRemoval(R1, to.uniqueStringTest);

            Assert.IsFalse(VisibleThroughView(R1, to.uniqueStringTest), "removed triple must be invisible through the view");
            Assert.IsTrue(PresentIn(Baseline, R1, to.uniqueStringTest), "the baseline must be untouched");
        }

        [Test]
        public virtual void AddedTripleIsVisibleThroughViewButAbsentFromBaseline()
        {
            var resource = Additions.CreateResource<MappingTestClass>(R1);
            resource.uniqueStringTest = "staged value";
            resource.Commit();

            Assert.IsTrue(VisibleThroughView(R1, to.uniqueStringTest), "added triple must be visible through the view");
            Assert.IsFalse(PresentIn(Baseline, R1, to.uniqueStringTest), "the baseline must not have gained the triple");
        }

        [Test]
        public virtual void AdditionWinsOverRemovalForTheSameTriple()
        {
            GivenBaselineResource(R1, "baseline value");

            // Stage the exact baseline triple for removal, then stage it right back as an addition.
            StageRemoval(R1, to.uniqueStringTest);

            var update = new SparqlUpdate(
                "INSERT { GRAPH @additions { ?s ?p ?o } } " +
                "WHERE { GRAPH @removals { ?s ?p ?o } }")
                .Bind("@additions", Additions)
                .Bind("@removals", Removals);

            Additions.ExecuteUpdate(update);

            Assert.IsTrue(VisibleThroughView(R1, to.uniqueStringTest),
                "a triple in both additions and removals must be visible: additions win");
        }

        /// <summary>
        /// Re-adding a triple that is already in the baseline must not double it.
        /// </summary>
        /// <remarks>
        /// SPARQL <c>UNION</c> is a bag union, so an overlay whose branches overlap yields two
        /// solutions for one triple: <c>COUNT</c> inflates and rows duplicate, with nothing to signal
        /// it. The view promises the <i>set</i> <c>(baseline - removals) union additions</c>, and an
        /// idempotent re-add is exactly what "additions win" invites a caller to do - so this is the
        /// ordinary case rather than an exotic one.
        /// </remarks>
        [Test]
        public virtual void AnIdenticalReAddDoesNotDuplicateSolutions()
        {
            GivenBaselineResource(R1, "same value");

            // Stage the identical triple as an addition.
            Additions.ExecuteUpdate(new SparqlUpdate(
                "INSERT { GRAPH @additions { ?s ?p ?o } } WHERE { GRAPH @baseline { ?s ?p ?o } }")
                .Bind("@additions", Additions)
                .Bind("@baseline", Baseline));

            Assert.AreEqual(1, View.GetResource(R1).ListValues(to.uniqueStringTest).Count(),
                "a triple in both the baseline and the additions must yield one value, not two");

            var count = View.GetBindings(new SparqlQuery(
                $"SELECT (COUNT(*) AS ?n) WHERE {{ ?s <{to.uniqueStringTest.Uri}> ?o }}", declarePrefixes: false))
                .First();

            Assert.AreEqual("1", count["n"].ToString(), "COUNT must not be inflated by the overlay");
        }

        /// <summary>
        /// The same triple in all three graphs is still visible exactly once.
        /// </summary>
        [Test]
        public virtual void ATripleInAllThreeLayersIsVisibleOnce()
        {
            GivenBaselineResource(R1, "same value");

            foreach (IModel target in new[] { Removals, Additions })
            {
                target.ExecuteUpdate(new SparqlUpdate(
                    "INSERT { GRAPH @target { ?s ?p ?o } } WHERE { GRAPH @baseline { ?s ?p ?o } }")
                    .Bind("@target", target)
                    .Bind("@baseline", Baseline));
            }

            Assert.AreEqual(1, View.GetResource(R1).ListValues(to.uniqueStringTest).Count(),
                "additions win over removals, but only once");
        }

        /// <summary>
        /// A union reached as an alternative of another union keeps its disjunction.
        /// </summary>
        /// <remarks>
        /// <c>A UNION B UNION C</c> parses left-nested, so this is the ordinary three-way case rather
        /// than an unusual one. Emitting the inner union as a group would turn it into a join and
        /// quietly drop solutions.
        /// </remarks>
        [Test]
        public virtual void NestedUnionKeepsItsDisjunction()
        {
            GivenBaselineResource(R1, "one");
            GivenBaselineResource(R2, "two");

            string p = to.uniqueStringTest.Uri.OriginalString;

            var seen = View.GetBindings(new SparqlQuery(
                $"SELECT ?s WHERE {{ {{ {{ ?s <{p}> 'one' }} UNION {{ ?s <{p}> 'two' }} }} UNION {{ ?s <{p}> 'three' }} }}",
                declarePrefixes: false))
                .Select(b => b["s"].ToString())
                .OrderBy(x => x)
                .ToList();

            Assert.AreEqual(2, seen.Count, "both alternatives of the inner union must survive");
        }

        #endregion

        #region Mapped-object reads

        [Test]
        public virtual void GetResourceReflectsAStagedValueChange()
        {
            GivenBaselineResource(R1, "old");

            StageRemoval(R1, to.uniqueStringTest);

            var staged = Additions.CreateResource<MappingTestClass>(R1);
            staged.uniqueStringTest = "new";
            staged.Commit();

            var seen = View.GetResource<MappingTestClass>(R1);

            Assert.AreEqual("new", seen.uniqueStringTest, "the view must show the staged value, not the baseline's");
            Assert.AreEqual("old", Baseline.GetResource<MappingTestClass>(R1).uniqueStringTest,
                "the baseline must still hold the original value");
        }

        [Test]
        public virtual void GetResourceReadsARemovedValueAsUnset()
        {
            GivenBaselineResource(R1, "baseline value");

            StageRemoval(R1, to.uniqueStringTest);

            var seen = View.GetResource<MappingTestClass>(R1);

            Assert.IsNull(seen.uniqueStringTest, "a mapped property whose only value is staged for removal must read as unset");
        }

        [Test]
        public virtual void ContainsResourceHonoursTheOverlay()
        {
            Assert.IsFalse(View.ContainsResource(R1));

            GivenBaselineResource(R1, "baseline value");

            Assert.IsTrue(View.ContainsResource(R1));

            StageRemovalOfEverything(R1);

            Assert.IsFalse(View.ContainsResource(R1), "a fully removed resource must not be contained in the view");
            Assert.IsTrue(Baseline.ContainsResource(R1), "the baseline must still contain it");
        }

        [Test]
        public virtual void IsEmptyHonoursTheOverlay()
        {
            Assert.IsTrue(View.IsEmpty);

            GivenBaselineResource(R1, "baseline value");

            Assert.IsFalse(View.IsEmpty);

            StageRemovalOfEverything(R1);

            Assert.IsTrue(View.IsEmpty, "a baseline whose every triple is staged for removal must read as empty");
            Assert.IsFalse(Baseline.IsEmpty, "the baseline itself is not empty");
        }

        [Test]
        public virtual void GetResourcesOfTypeHonoursTheOverlay()
        {
            GivenBaselineResource(R1, "one");
            GivenBaselineResource(R2, "two");

            Assert.AreEqual(2, View.GetResources<MappingTestClass>().Count());

            StageRemovalOfEverything(R1);

            var seen = View.GetResources<MappingTestClass>().ToList();

            Assert.AreEqual(1, seen.Count, "a removed resource must not be enumerated");
            Assert.AreEqual(R2, seen[0].Uri);
        }

        /// <summary>
        /// A layered view reads mapped collections through the same bulk path as a plain model —
        /// <c>Attach</c> makes the view the resource's model, so a dereference lands here — and it
        /// was the one implementation the ADR-0046 fix initially missed, leaving it to issue a
        /// single unbounded <c>VALUES</c> block that Virtuoso refuses past ~4094 operands (SP030).
        /// </summary>
        /// <remarks>
        /// More subjects than fit one batch, none of which need exist: the failure was in compiling
        /// the query, not in answering it, so this stays cheap enough to run on every store.
        /// </remarks>
        [Test]
        public virtual void GetResourcesByUriBatchesBeyondOneBlock()
        {
            GivenBaselineResource(R1, "one");

            var uris = new List<Uri> { R1 };

            for (int i = 1; i <= SparqlSerializer.SubjectBindingBatchSize; i++)
            {
                uris.Add(BaseUri.GetUriRef("layer-absent" + i));
            }

            var seen = View.GetResources(uris, typeof(MappingTestClass))
                .Cast<MappingTestClass>()
                .ToList();

            Assert.AreEqual(1, seen.Count, "only the subject that exists should come back");
            Assert.AreEqual("one", seen[0].uniqueStringTest);
        }

        /// <summary>
        /// A blank node among many is skipped rather than refusing the whole read. This path used to
        /// throw for the entire call, so one blank-node member of a mapped collection read through a
        /// view hid every addressable member with it — while a plain model returned them and flagged
        /// the blank one unresolved.
        /// </summary>
        [Test]
        public virtual void GetResourcesByUriSkipsBlankSubjectsRatherThanRefusingTheRead()
        {
            GivenBaselineResource(R1, "one");
            GivenBaselineResource(R2, "two");

            var subjects = new Uri[] { R1, new UriRef("_:0", true), R2 };

            var seen = View.GetResources(subjects, typeof(MappingTestClass))
                .Cast<MappingTestClass>()
                .ToDictionary(r => r.Uri);

            Assert.AreEqual(2, seen.Count, "a blank member must not hide the addressable ones");
            Assert.AreEqual("one", seen[R1].uniqueStringTest);
            Assert.AreEqual("two", seen[R2].uniqueStringTest);
        }

        /// <summary>
        /// Asking for one blank node by identity stays an error on a view, exactly as on a plain
        /// model: the caller named that resource, so returning nothing would answer a different
        /// question.
        /// </summary>
        [Test]
        public virtual void GetResourceRefusesASingleBlankSubject()
        {
            Assert.Throws<ArgumentException>(() => View.GetResource(new UriRef("_:0", true)));
        }

        /// <summary>
        /// Deleting through a view refuses a blank subject — and the assertion that matters is the
        /// second one, that nothing was staged.
        /// </summary>
        /// <remarks>
        /// This guard is the one place in the branch whose removal is <b>silently destructive</b>
        /// rather than merely wrong. <c>DeleteResource</c> interpolates the subject into
        /// <c>INSERT { GRAPH removals { _:b0 ?p ?o } } WHERE { GRAPH baseline { _:b0 ?p ?o } }</c>,
        /// where a bare label is not a reference but an existential variable — it matches every triple
        /// in the baseline, and a delete of one resource stages the entire baseline for removal,
        /// without error. A bound term fails closed; an interpolated label fails open.
        /// </remarks>
        [Test]
        public virtual void DeleteResourceRefusesABlankSubjectWithoutStagingAnything()
        {
            GivenBaselineResource(R1, "one");
            GivenBaselineResource(R2, "two");

            Assert.IsTrue(Removals.IsEmpty, "precondition: nothing staged yet");

            ArgumentException refused = null;

            try
            {
                View.DeleteResource(new UriRef("_:0", true));
            }
            catch (ArgumentException e)
            {
                refused = e;
            }

            // Checked first, and whether or not the call threw: if the guard ever goes, this is the
            // assertion that says what it was protecting. Virtuoso accepts the interpolated label and
            // stages every triple the baseline holds, silently and without error.
            Assert.IsTrue(Removals.IsEmpty,
                "a delete that was not carried out must stage nothing - an interpolated blank label "
                + "is an existential variable matching every triple in the baseline");
            Assert.IsFalse(Baseline.IsEmpty, "and must leave the baseline intact");

            Assert.IsNotNull(refused, "a blank subject must be refused as ArgumentException");
        }

        /// <summary>
        /// And it refuses a store-minted identifier too, on every backend — the same uniform contract
        /// as a plain model, so a view cannot be the one place where blank nodes half work.
        /// </summary>
        [Test]
        public virtual void RequireQueryableSubjectRefusesAStoreMintedBlankIdentifier()
        {
            var child = (Resource)Baseline.CreateResource(new UriRef("_:0", true));
            child.AddProperty(new Property(BaseUri.GetUriRef("label")), "blank");
            child.Commit();

            var minted = child.Uri;

            Assert.IsTrue(minted.IsBlankId(), "the minted identifier is still a blank node");

            Assert.Throws<ArgumentException>(() => View.ContainsResource(minted));
            Assert.Throws<ArgumentException>(() => View.GetResource(minted));
        }

        [Test]
        public virtual void GetResourcesByUriHonoursTheOverlay()
        {
            GivenBaselineResource(R1, "one");
            GivenBaselineResource(R2, "two");

            StageRemoval(R1, to.uniqueStringTest);

            var seen = View.GetResources(new Uri[] { R1, R2 }, typeof(MappingTestClass))
                .Cast<MappingTestClass>()
                .ToDictionary(r => r.Uri);

            Assert.IsNull(seen[R1].uniqueStringTest, "the removed value must not come back");
            Assert.AreEqual("two", seen[R2].uniqueStringTest);
        }

        #endregion

        #region LINQ

        [Test]
        public virtual void LinqWhereDoesNotMatchARemovedValue()
        {
            GivenBaselineAgent(R1, "findme");

            Assert.AreEqual(1, View.AsQueryable<Agent>().Count(a => a.FirstName == "findme"),
                "precondition: matches before staging");

            StageRemoval(R1, foaf.firstName);

            // The selection-vs-materialization case: the value appears only in the WHERE clause, so
            // it is the overlay on the *selection* pattern that has to subtract it. Without that,
            // the resource would still be selected and only its triples would come back subtracted.
            Assert.AreEqual(0, View.AsQueryable<Agent>().Count(a => a.FirstName == "findme"),
                "a resource whose matching value is staged for removal must not be selected");
        }

        [Test]
        public virtual void LinqWhereMatchesAStagedAddition()
        {
            var staged = Additions.CreateResource<Agent>(R1);
            staged.FirstName = "findme";
            staged.Commit();

            var found = View.AsQueryable<Agent>().Where(a => a.FirstName == "findme").ToList();

            Assert.AreEqual(1, found.Count, "a staged addition must be selectable");
            Assert.AreEqual(R1, found[0].Uri);
        }

        /// <summary>
        /// A page holds each resource with exactly the values the view shows, whatever layers a value is in.
        /// </summary>
        /// <remarks>
        /// The triples of a page are read by an overlay of their own, whose text differs between stores
        /// (<see cref="StoreBase.MaxPageForRemovalLookup"/>). A list-valued property, because it keeps a value that
        /// is returned twice.
        /// </remarks>
        [Test]
        public virtual void APageHoldsTheEffectiveValues()
        {
            var expected = new Dictionary<UriRef, string[]>
            {
                { BaseUri.GetUriRef("page-1"), new[] { "added", "in both", "kept", "removed and added again" } },
                { BaseUri.GetUriRef("page-2"), new[] { "untouched" } },
                { BaseUri.GetUriRef("page-4"), new[] { "only in the additions" } }
            };

            UriRef removed = BaseUri.GetUriRef("page-3");

            CommitDocument(Baseline, BaseUri.GetUriRef("page-1"), "kept", "removed", "removed and added again", "in both");
            CommitDocument(Baseline, BaseUri.GetUriRef("page-2"), "untouched");
            CommitDocument(Baseline, removed, "removed with its resource");
            CommitDocument(Additions, BaseUri.GetUriRef("page-1"), "removed and added again", "in both", "added");
            CommitDocument(Additions, BaseUri.GetUriRef("page-4"), "only in the additions");

            StageRemovalOfEverything(removed);

            foreach (string value in new[] { "removed", "removed and added again" })
            {
                Removals.ExecuteUpdate(new SparqlUpdate(
                    "INSERT { GRAPH @removals { ?s ?p ?o } } " +
                    "WHERE { GRAPH @baseline { ?s ?p ?o . FILTER (?s = @subject && STR(?o) = @value) } }")
                    .Bind("@removals", Removals)
                    .Bind("@baseline", Baseline)
                    .Bind("@subject", BaseUri.GetUriRef("page-1"))
                    .Bind("@value", value));
            }

            // One resource, all of them, and a page beyond any limit a store looks removals up for.
            foreach (int limit in new[] { 1, 3, 100000 })
            {
                List<Document> page = View.AsQueryable<Document>().Take(limit).ToList();

                Assert.AreEqual(Math.Min(limit, expected.Count), page.Select(d => d.Uri).Distinct().Count(), "resources in a page of " + limit);

                foreach (Document document in page)
                {
                    CollectionAssert.AreEqual(expected[document.Uri], document.Subjects.OrderBy(v => v, StringComparer.Ordinal),
                        $"values of <{document.Uri}> in a page of {limit}");
                }
            }
        }

        private static void CommitDocument(IModel model, UriRef uri, params string[] subjects)
        {
            var document = model.CreateResource<Document>(uri);
            document.Subjects.AddRange(subjects);
            document.Commit();
        }

        #endregion

        #region Refusals

        [Test]
        public virtual void CallerSuppliedSparqlIsRewrittenToHonourTheOverlay()
        {
            GivenBaselineResource(R1, "baseline value");
            StageRemoval(R1, to.uniqueStringTest);

            // A caller query is rewritten rather than refused, so the removal applies to it too.
            var query = new SparqlQuery(
                $"SELECT ?s WHERE {{ ?s <{to.uniqueStringTest.Uri}> ?o }}", declarePrefixes: false);

            Assert.IsEmpty(View.GetBindings(query).ToList(),
                "the staged removal must apply to a caller-supplied query as well");
        }

        [Test]
        public virtual void CallerSuppliedSparqlThatCannotBeRewrittenThrows()
        {
            // A form the rewriter cannot handle must throw rather than answer without the overlay -
            // silently returning triples staged for removal is the one failure this design excludes.
            var path = new SparqlQuery(
                $"SELECT ?s WHERE {{ ?s <{to.resourceTest.Uri}>/<{to.uniqueStringTest.Uri}> ?o }}",
                declarePrefixes: false);

            Assert.Throws<NotSupportedException>(() => View.ExecuteQuery(path));

            var graphBlock = new SparqlQuery(
                $"SELECT ?s WHERE {{ GRAPH <{Baseline.Uri}> {{ ?s ?p ?o }} }}", declarePrefixes: false);

            Assert.Throws<NotSupportedException>(() => View.GetBindings(graphBlock).ToList());
        }

        /// <summary>
        /// A blank node in a triple pattern is refused, and says why.
        /// </summary>
        /// <remarks>
        /// The overlay repeats each pattern across three basic graph patterns, and SPARQL forbids a
        /// blank-node label appearing in more than one BGP - so the rewrite could not be legal SPARQL.
        /// The <c>[ ... ]</c> property-list form is the same thing spelled differently.
        /// </remarks>
        [Test]
        public virtual void BlankNodePatternsAreRefusedWithAReason()
        {
            foreach (string sparql in new[]
            {
                $"SELECT ?o WHERE {{ _:b <{to.uniqueStringTest.Uri}> ?o }}",
                $"SELECT ?o WHERE {{ ?s <{to.resourceTest.Uri}> [ <{to.uniqueStringTest.Uri}> ?o ] }}",
            })
            {
                var ex = Assert.Throws<NotSupportedException>(
                    () => View.GetBindings(new SparqlQuery(sparql, declarePrefixes: false)).ToList(), sparql);

                Assert.That(ex.Message, Does.Contain("blank node"),
                    $"the refusal must name the cause, not report a rewriter defect:\n{ex.Message}");
            }
        }

        /// <summary>
        /// A negation inside GROUP BY or ORDER BY is refused rather than answered differently.
        /// </summary>
        /// <remarks>
        /// Those clauses reach the output through dotNetRDF's own serialization of the query head,
        /// which mangles a negation wrapped around a comparison, so they can only be detected - the
        /// same treatment HAVING and projected expressions get.
        /// </remarks>
        [Test]
        public virtual void NegationInGroupByOrOrderByIsRefused()
        {
            GivenBaselineResource(R1, "one");

            string p = to.uniqueStringTest.Uri.OriginalString;

            Assert.Throws<NotSupportedException>(() => View.GetBindings(new SparqlQuery(
                $"SELECT ?g (COUNT(?s) AS ?n) WHERE {{ ?s <{p}> ?o }} GROUP BY (!(?o = 'x') AS ?g)",
                declarePrefixes: false)).ToList(), "GROUP BY");

            Assert.Throws<NotSupportedException>(() => View.GetBindings(new SparqlQuery(
                $"SELECT ?s WHERE {{ ?s <{p}> ?o }} ORDER BY DESC(!(?o = 'x'))",
                declarePrefixes: false)).ToList(), "ORDER BY");
        }

        [Test]
        public virtual void InferenceEnabledThrows()
        {
            Assert.Throws<NotSupportedException>(() => View.GetResources<MappingTestClass>(inferenceEnabled: true).ToList());
            Assert.Throws<NotSupportedException>(() => View.AsQueryable<MappingTestClass>(inferenceEnabled: true));
        }

        /// <summary>
        /// Writes are staged rather than refused; only the operations that cannot be routed into the
        /// layers still throw.
        /// </summary>
        /// <remarks>
        /// This test asserted the read-only surface until staging landed. A caller's SPARQL update
        /// cannot be routed, because there is no way to tell which of its effects should become an
        /// addition and which a removal; <c>Clear</c> is ambiguous on a view (<c>Discard</c> is the
        /// meaningful operation); and reading into or writing out a view is a different operation from
        /// doing so to a model. Staging behaviour itself is covered by <c>LayeredModelStagingTest</c>.
        /// </remarks>
        [Test]
        public virtual void OnlyUnroutableOperationsThrow()
        {
            Assert.Throws<NotSupportedException>(
                () => View.ExecuteUpdate(new SparqlUpdate($"CLEAR GRAPH <{Additions.Uri}>")));
            Assert.Throws<NotSupportedException>(() => View.Clear());
            Assert.Throws<NotSupportedException>(
                () => View.Write(new System.IO.MemoryStream(), RdfSerializationFormat.Turtle));
            Assert.Throws<NotSupportedException>(
                () => View.Read(new Uri("file:///nonexistent.ttl"), RdfSerializationFormat.Turtle, false));

            // And the write paths that used to throw now stage instead.
            Assert.DoesNotThrow(() => View.CreateResource<MappingTestClass>(R2));
        }

        [Test]
        public virtual void OverlappingLayersAreRejected()
        {
            Assert.Throws<ArgumentException>(() => Store.CreateLayeredModel(Baseline.Uri, Baseline.Uri, Removals.Uri));
            Assert.Throws<ArgumentException>(() => Store.CreateLayeredModel(Baseline.Uri, Additions.Uri, Additions.Uri));
        }

        #endregion

        #region Regressions

        [Test]
        public virtual void LazyLoadedResourceHonoursTheOverlay()
        {
            var target = Baseline.CreateResource<ResourceMappingTestClass>(R2);
            target.IntegerValue = 42;
            target.Commit();

            var source = Baseline.CreateResource<ResourceMappingTestClass>(R1);
            source.Resource = target;
            source.Commit();

            StageRemoval(R2, to.intTest);

            var seen = View.GetResource<ResourceMappingTestClass>(R1);

            Assert.IsNotNull(seen.Resource, "the link itself is not staged for removal");
            Assert.AreEqual(0, seen.Resource.IntegerValue,
                "a lazily loaded linked resource must also be read through the overlay");
            Assert.AreEqual(42, Baseline.GetResource<ResourceMappingTestClass>(R2).IntegerValue,
                "the baseline must still hold the linked value");
        }

        #endregion
    }
}
