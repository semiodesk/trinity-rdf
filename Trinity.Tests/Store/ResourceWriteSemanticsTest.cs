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
// Copyright (c) Semiodesk GmbH 2023

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using NUnit.Framework;
using Semiodesk.Trinity.Tests.Linq;
using Semiodesk.Trinity.Tests.Query;
using System.Linq;

namespace Semiodesk.Trinity.Tests.Store
{
    /// <summary>
    /// Covers what a <c>Commit()</c> is allowed to touch in the backing store.
    ///
    /// A commit must write the caller's own changes and nothing else. Historically it replaced the
    /// whole resource (<c>DELETE { &lt;uri&gt; ?p ?o }</c> followed by a full re-serialization), so
    /// anything the in-memory copy did not know about was silently erased — see
    /// <c>doc/trinity-write-semantics.md</c>. These tests pin the property-level behaviour.
    ///
    /// They are deliberately sequential: the defect is a stale in-memory copy overwriting newer
    /// state, and interleaving two loaded copies reproduces it deterministically. Doing it with
    /// threads reproduces the same thing, only flakily.
    /// </summary>
    [TestFixture]
    public abstract class ResourceWriteSemanticsTest<T> : StoreTest<T> where T : IStoreTestSetup
    {
        #region Methods

        /// <summary>
        /// Two callers each load the parent, each add a different child, and each commit. Both links
        /// must survive: the second writer's serialization does not contain the first writer's child,
        /// so a whole-resource overwrite erases it.
        /// </summary>
        [Test]
        public void CommitDoesNotEraseCollectionValuesAddedByAnotherWriter()
        {
            var parentUri = BaseUri.GetUriRef("parent");

            var parent = Model1.CreateResource<Person>(parentUri);
            parent.FirstName = "Parent";
            parent.Commit();

            var child1 = Model1.CreateResource<Person>(BaseUri.GetUriRef("child1"));
            child1.FirstName = "Child 1";
            child1.Commit();

            var child2 = Model1.CreateResource<Person>(BaseUri.GetUriRef("child2"));
            child2.FirstName = "Child 2";
            child2.Commit();

            // Both callers read the parent before either writes it — the read-modify-write cycle
            // that a caller performs to add a single link.
            var first = Model1.GetResource<Person>(parentUri);
            var second = Model1.GetResource<Person>(parentUri);

            first.KnownPeople.Add(child1);
            first.Commit();

            second.KnownPeople.Add(child2);
            second.Commit();

            var reloaded = Model1.GetResource<Person>(parentUri);

            Assert.AreEqual(2, reloaded.KnownPeople.Count,
                "Both concurrently added links must survive; a whole-resource overwrite keeps only the last.");
        }

        /// <summary>
        /// A commit that changes one property must leave every other predicate on the resource alone,
        /// including predicates written by someone else after this copy was loaded.
        /// </summary>
        [Test]
        public void CommitDoesNotEraseUnrelatedPredicatesWrittenAfterLoad()
        {
            var resourceUri = BaseUri.GetUriRef("subject");

            var person = Model1.CreateResource<Person>(resourceUri);
            person.FirstName = "Original";
            person.Commit();

            // Loaded before the concurrent write below, so this copy has never seen the new predicate.
            var stale = Model1.GetResource<Person>(resourceUri);

            var other = new Property(BaseUri.GetUriRef("addedByAnotherWriter"));

            Model1.ExecuteUpdate(new SparqlUpdate(
                $"INSERT DATA {{ GRAPH <{Model1.Uri.OriginalString}> {{ <{resourceUri.OriginalString}> <{other.Uri.OriginalString}> 'kept' }} }}"));

            stale.FirstName = "Changed";
            stale.Commit();

            var reloaded = Model1.GetResource<Person>(resourceUri);

            Assert.AreEqual("Changed", reloaded.FirstName, "The committed change must be persisted.");
            Assert.IsTrue(reloaded.HasProperty(other, "kept"),
                "A predicate this copy never loaded must not be deleted by committing an unrelated property.");
        }

        /// <summary>
        /// Stores without transaction support used to return <c>null</c>, which forced every caller to
        /// null-check and made transaction handling untestable in the in-memory fixture. They now return
        /// a no-op handle instead.
        /// </summary>
        [Test]
        public void BeginTransactionReturnsAHandleRatherThanNull()
        {
            var transaction = Store.BeginTransaction(System.Data.IsolationLevel.ReadCommitted);

            Assert.IsNotNull(transaction,
                "BeginTransaction must never return null; stores without transaction support return a no-op handle.");

            // Must be callable without throwing, whether it is real or a no-op.
            transaction.Commit();
        }

        /// <summary>
        /// The dirty check the snapshot makes possible: a freshly loaded resource has nothing to write,
        /// a modified one does, and committing settles it again.
        /// </summary>
        [Test]
        public void HasUnsavedChangesTracksModification()
        {
            var resourceUri = BaseUri.GetUriRef("subject");

            var person = Model1.CreateResource<Person>(resourceUri);
            person.FirstName = "Original";

            Assert.IsTrue(person.HasUnsavedChanges(), "A resource that was never committed has unsaved changes.");

            person.Commit();

            Assert.IsFalse(person.HasUnsavedChanges(), "Committing settles the resource.");

            var loaded = Model1.GetResource<Person>(resourceUri);

            Assert.IsFalse(loaded.HasUnsavedChanges(), "A freshly loaded resource has nothing to write.");

            loaded.FirstName = "Changed";

            Assert.IsTrue(loaded.HasUnsavedChanges(), "A modified property must be reported.");

            loaded.Commit();

            Assert.IsFalse(loaded.HasUnsavedChanges(), "Committing settles it again.");
        }

        /// <summary>
        /// Committing a resource that links to an uncommitted one persists the link but no triples for
        /// the target, and reading it back materializes an empty instance. That must be distinguishable
        /// from a resource which genuinely exists and has no properties.
        /// </summary>
        [Test]
        public void UnresolvedLinksAreDistinguishableFromEmptyResources()
        {
            var parentUri = BaseUri.GetUriRef("parent");

            // Deliberately never committed, so the store holds no triples for it.
            var ghost = new Person(BaseUri.GetUriRef("ghost"));

            var parent = Model1.CreateResource<Person>(parentUri);
            parent.FirstName = "Parent";
            parent.KnownPeople.Add(ghost);
            parent.Commit();

            var reloaded = Model1.GetResource<Person>(parentUri);
            var link = reloaded.KnownPeople.Single();

            Assert.IsTrue(link.IsUnresolved,
                "A link to a resource that was never written must report itself as unresolved.");
        }

        /// <summary>
        /// The counterpart to the test above: a resource that really is in the store must never be
        /// reported as unresolved, however few properties it has.
        /// </summary>
        [Test]
        public void ResolvedLinksAreNotReportedAsUnresolved()
        {
            var parentUri = BaseUri.GetUriRef("parent");

            var child = Model1.CreateResource<Person>(BaseUri.GetUriRef("child1"));
            child.FirstName = "Child 1";
            child.Commit();

            var parent = Model1.CreateResource<Person>(parentUri);
            parent.FirstName = "Parent";
            parent.KnownPeople.Add(child);
            parent.Commit();

            var reloaded = Model1.GetResource<Person>(parentUri);
            var link = reloaded.KnownPeople.Single();

            Assert.IsFalse(link.IsUnresolved, "A link to a committed resource must resolve.");
        }

        /// <summary>
        /// The bulk API must write resources that do not exist yet, into a model that does not exist
        /// yet.
        /// </summary>
        /// <remarks>
        /// Two preconditions have to hold at once, and nothing else in this suite arranges either.
        ///
        /// <b>The resources have no baseline</b>, so they take the wholesale branch --
        /// <c>UpdateResources</c>' other one, and the one that had never run on any backend.
        /// The existing <c>UpdateResources</c> test passes resources that were committed and then
        /// reloaded, so it takes the delta path by construction.
        ///
        /// <b>The model holds no triples.</b> That is the precondition the defect needs and the
        /// reason this assertion is here: a graph-scoped modify against a graph with nothing in it
        /// matched nothing, applied nothing and returned success, so a bulk write into a fresh model
        /// was lost on Fuseki at any batch size. Every other write test inherits a graph an earlier
        /// operation filled, which is why the suite could not see it.
        ///
        /// <c>ContainsModel</c> rather than <c>IsEmpty</c>: the distinction the defect turns on is
        /// *absent* versus *empty*, and an <c>ASK</c> cannot tell them apart. Jena has no empty named
        /// graphs, so on Fuseki the two coincide -- but asserting the one that is actually meant is
        /// what keeps this test honest on the backends where they do not.
        /// </remarks>
        [Test]
        public void BulkUpdateWritesNewResourcesIntoAnEmptyModel()
        {
            // Load-bearing, not redundant with TearDown: an earlier fixture in the same run may
            // have left the graph populated, and this test is only meaningful starting from nothing.
            Model1.Clear();

            Assert.IsFalse(Store.ContainsModel(Model1.Uri),
                "precondition: the graph must hold nothing for the defect to be reachable");

            var firstUri = BaseUri.GetUriRef("bulk-new-1");
            var secondUri = BaseUri.GetUriRef("bulk-new-2");

            var first = Model1.CreateResource<Person>(firstUri);
            first.FirstName = "First";

            var second = Model1.CreateResource<Person>(secondUri);
            second.FirstName = "Second";

            Model1.UpdateResources(new Resource[] { first, second });

            Assert.IsFalse(Model1.IsEmpty, "a bulk write of new resources must reach the store");

            Assert.AreEqual("First", Model1.GetResource<Person>(firstUri).FirstName);
            Assert.AreEqual("Second", Model1.GetResource<Person>(secondUri).FirstName);
        }

        /// <summary>
        /// A bulk write mixing new resources with modified existing ones must land both.
        /// </summary>
        /// <remarks>
        /// The two branches are emitted as separate updates, so a batch spanning both is what says
        /// they compose. <c>replaced</c> is the case the wholesale branch exists for and the one that
        /// is easy to get wrong: a resource that is <i>already in the store</i> but was constructed
        /// rather than loaded has no baseline to diff against, so it must be <b>replaced</b>, not
        /// merged. Routing it to an insert leaves both the old and the new value on a single-valued
        /// property, and a mapped read then shows one of them -- silent, and exactly the failure
        /// ADR-0042 describes.
        ///
        /// A regression guard rather than a reproduction: it passes without the Fuseki fix, because
        /// the <c>Commit()</c> that seeds the store puts triples in the graph first, which is why the
        /// suite was blind to that defect for as long as it was.
        /// </remarks>
        [Test]
        public void BulkUpdateReplacesUnsynchronizedResourcesRatherThanMergingThem()
        {
            Model1.Clear();

            var replacedUri = BaseUri.GetUriRef("bulk-mixed-replaced");
            var modifiedUri = BaseUri.GetUriRef("bulk-mixed-modified");

            var seeded = Model1.CreateResource<Person>(replacedUri);
            seeded.FirstName = "Before";
            seeded.Commit();

            var alsoSeeded = Model1.CreateResource<Person>(modifiedUri);
            alsoSeeded.FirstName = "Loaded";
            alsoSeeded.Commit();

            // No baseline: constructed, not loaded, though the store already holds it. Wholesale.
            var replaced = new Person(replacedUri);
            replaced.SetModel(Model1);
            replaced.FirstName = "After";

            // Loaded, so it carries a snapshot. Delta.
            var modified = Model1.GetResource<Person>(modifiedUri);
            modified.FirstName = "Changed";

            Model1.UpdateResources(new Resource[] { replaced, modified });

            Assert.AreEqual("After", Model1.GetResource<Person>(replacedUri).FirstName);

            // Asked of the store, not of the mapped resource. A merge leaves two values on a
            // single-valued property and the mapped read surfaces exactly one of them -- so reading
            // it back through the mapping cannot see the corruption, which is the whole reason
            // ADR-0042 calls it silent. Counting the triples is the only probe that can.
            Assert.AreEqual(1, CountValues(replacedUri, foaf.firstName),
                "a resource with no baseline must be replaced, not merged -- two values for a "
                + "single-valued property is the silent corruption ADR-0042 warns about");

            Assert.AreEqual("Changed", Model1.GetResource<Person>(modifiedUri).FirstName);
        }

        /// <summary>
        /// Several resources replaced in one batch, where one of them is not in the store yet.
        /// </summary>
        /// <remarks>
        /// The guarantee under test is the same one
        /// <see cref="BulkUpdateReplacesUnsynchronizedResourcesRatherThanMergingThem"/> states, but at
        /// <c>n &gt; 1</c> -- and it used to hold only at <c>n = 1</c>. The wholesale branch put every
        /// resource's pattern in a single <c>OPTIONAL</c> block, which is a conjunction: one subject
        /// with no triples yields zero solutions for the whole group, every <c>DELETE</c> template
        /// triple is skipped for having an unbound variable, and the ground <c>INSERT</c> applies to
        /// all of them. So one absent resource turned every other replace in the batch into a merge.
        ///
        /// Counted in the store rather than read back through the mapping, for the reason given on
        /// the single-resource test: a single-valued mapping surfaces one value and cannot see a
        /// merge.
        /// </remarks>
        [Test]
        public void BulkUpdateReplacesEveryResourceEvenWhenOneIsAbsent()
        {
            Model1.Clear();

            var seededUri = BaseUri.GetUriRef("bulk-absent-seeded");
            var absentUri = BaseUri.GetUriRef("bulk-absent-new");

            var seeded = Model1.CreateResource<Person>(seededUri);
            seeded.FirstName = "Before";
            seeded.Commit();

            // Both constructed, so neither carries a baseline: both take the wholesale branch. Only
            // the first is in the store, and that asymmetry is the whole point.
            var replaced = new Person(seededUri);
            replaced.SetModel(Model1);
            replaced.FirstName = "After";

            var added = new Person(absentUri);
            added.SetModel(Model1);
            added.FirstName = "Added";

            Model1.UpdateResources(new Resource[] { replaced, added });

            Assert.AreEqual(1, CountValues(seededUri, foaf.firstName),
                "a resource absent from the batch's graph must not stop the others being replaced");
            Assert.AreEqual(1, CountValues(absentUri, foaf.firstName));

            Assert.AreEqual("After", Model1.GetResource<Person>(seededUri).FirstName);
            Assert.AreEqual("Added", Model1.GetResource<Person>(absentUri).FirstName);
        }

        /// <summary>
        /// A wholesale write must insert a blank-node-valued link once, however many triples the
        /// subject already had.
        /// </summary>
        /// <remarks>
        /// The wholesale branch used to carry both templates in one modify, and a modify instantiates
        /// its INSERT template <b>once per solution</b>. The template is ground, so repeated IRIs
        /// collapse into the same triples and nothing looked wrong -- but a blank node in a template
        /// is minted fresh per instantiation, so a blank-node-valued link became one link per
        /// existing triple on the subject, each to a different node.
        ///
        /// This fixture runs on every backend, and the behaviour was measured on every backend
        /// before it was described: through Trinity, the in-memory store, Fuseki 5.1.0 and GraphDB
        /// 10.8.0 each gave six links, to six distinct empty nodes, for six existing triples.
        /// Virtuoso 7.2.14
        /// gave six as well, but only when probed with a <c>_:</c> label in raw SPARQL -- a label
        /// Trinity never emits for it, because Virtuoso's blank ids are <c>nodeID://</c> IRIs. So
        /// Virtuoso passes here for a reason of its own, not because the shape is safe. Worth
        /// stating, because it is a corner of the spec implementations could reasonably read
        /// differently and one backend's answer would not have settled it (ADR-0043).
        ///
        /// This is why the fix hoists the insert into its own <c>INSERT DATA</c> operation rather
        /// than only rearranging the WHERE. A shape that merely stops the cross-product still
        /// duplicates here.
        ///
        /// Counted in the store: the mapped collection would report whatever came back, and the
        /// defect is that there is more of it than was written.
        /// </remarks>
        [Test]
        public void BulkUpdateInsertsABlankNodeValuedLinkOnlyOnce()
        {
            Model1.Clear();

            var subjectUri = BaseUri.GetUriRef("bulk-blank-link");
            var label = new Property(BaseUri.GetUriRef("label"));

            // Six triples on the subject first, so a per-solution template would instantiate six
            // times. The untyped overload is used because CreateResource<T> rejects blank ids.
            var seeded = Model1.CreateResource<Person>(subjectUri);
            seeded.FirstName = "a";
            seeded.LastName = "b";
            seeded.Age = 1;
            seeded.Status = true;
            seeded.AccountBalance = 1.5f;
            seeded.Commit();

            var child = (Resource)Model1.CreateResource(new UriRef("_:blankChild", true));
            child.AddProperty(label, "Blank child");
            child.Commit();

            // Constructed rather than loaded, so it has no baseline and takes the wholesale branch.
            var replaced = new Person(subjectUri);
            replaced.SetModel(Model1);
            replaced.FirstName = "a";
            replaced.Interests.Add(child);

            Model1.UpdateResources(new Resource[] { replaced });

            // The link count is the guard. Counting the child's own nodes is not: its triples are
            // not in the parent's template, so the broken shape also gave one (links=6, children=1).
            Assert.AreEqual(1, CountValues(subjectUri, foaf.interest),
                "the link must be inserted once, not once per triple the subject already had");
        }

        /// <summary>
        /// A single-resource wholesale write replaces the resource: dropped values go, and a
        /// blank-node-valued link lands once.
        /// </summary>
        /// <remarks>
        /// <b>Until this test, nothing reached this branch on any backend.</b> It is taken only when
        /// a resource is neither new nor synchronized, and <c>Resource.Initialize</c> sets
        /// <c>IsNew = true</c> on every constructed resource -- so a constructed replacement goes
        /// down the insert branch instead, and a loaded one carries a snapshot and goes down the
        /// delta. Making the branch throw left every suite green. Four backend-specific strings were
        /// rewritten in that branch on the strength of suites that could not see any of them, and
        /// one of the rewrites was a syntax error on Virtuoso that the store swallowed: Commit()
        /// returned normally and wrote nothing.
        ///
        /// <c>IsNew = false</c> is set by hand, which is the only way in. Both assertions matter.
        /// The link count catches a per-solution INSERT template minting a fresh blank node per
        /// existing triple. The dropped property catches a write that never happened, which is what
        /// the Virtuoso failure looked like: no exception, the old values still there.
        /// </remarks>
        [Test]
        public void CommitOfAnUnsynchronizedResourceReplacesItAndLinksABlankNodeOnce()
        {
            Model1.Clear();

            var subjectUri = BaseUri.GetUriRef("singular-wholesale");
            var label = new Property(BaseUri.GetUriRef("label"));

            var seeded = Model1.CreateResource<Person>(subjectUri);
            seeded.FirstName = "Before";
            seeded.LastName = "Dropped";
            seeded.Age = 1;
            seeded.Status = true;
            seeded.AccountBalance = 1.5f;
            seeded.Commit();

            // The untyped overload, because CreateResource<T> rejects blank ids.
            var child = (Resource)Model1.CreateResource(new UriRef("_:singularChild", true));
            child.AddProperty(label, "Blank child");
            child.Commit();

            var replacement = new Person(subjectUri);
            replacement.SetModel(Model1);
            replacement.FirstName = "After";
            replacement.Interests.Add(child);

            // Neither new nor synchronized: the only route to the wholesale branch.
            replacement.IsNew = false;
            replacement.Commit();

            Assert.AreEqual(0, CountValues(subjectUri, foaf.lastName),
                "a replace must drop what the replacement does not carry; a surviving value means "
                + "the write did not happen at all");
            Assert.AreEqual(1, CountValues(subjectUri, foaf.firstName),
                "and must not merge -- one value, not Before and After");
            Assert.AreEqual(1, CountValues(subjectUri, foaf.interest),
                "the link must land once, not once per triple the subject already had");
        }

        /// <summary>
        /// How many values the store holds for a property, asked of the store rather than of a mapped
        /// resource -- a single-valued mapping surfaces one value and so cannot see a merge.
        /// </summary>
        private int CountValues(Uri subject, Property property)
        {
            return Store.ExecuteQuery(new SparqlQuery(
                    $"SELECT ?o FROM <{Model1.Uri}> WHERE {{ <{subject}> <{property.Uri}> ?o }}",
                    declarePrefixes: false))
                .GetBindings()
                .Count();
        }

        /// <summary>
        /// The bulk API has the same obligation as a single commit: write the caller's changes without
        /// disturbing anything else on the resources involved.
        /// </summary>
        [Test]
        public void BulkUpdateDoesNotEraseUnrelatedPredicatesWrittenAfterLoad()
        {
            var firstUri = BaseUri.GetUriRef("bulk1");
            var secondUri = BaseUri.GetUriRef("bulk2");

            var first = Model1.CreateResource<Person>(firstUri);
            first.FirstName = "First";
            first.Commit();

            var second = Model1.CreateResource<Person>(secondUri);
            second.FirstName = "Second";
            second.Commit();

            var staleFirst = Model1.GetResource<Person>(firstUri);
            var staleSecond = Model1.GetResource<Person>(secondUri);

            var other = new Property(BaseUri.GetUriRef("addedByAnotherWriter"));

            Model1.ExecuteUpdate(new SparqlUpdate(
                $"INSERT DATA {{ GRAPH <{Model1.Uri.OriginalString}> {{ <{firstUri.OriginalString}> <{other.Uri.OriginalString}> 'kept' }} }}"));

            staleFirst.FirstName = "First changed";
            staleSecond.FirstName = "Second changed";

            Model1.UpdateResources(new Resource[] { staleFirst, staleSecond });

            var reloadedFirst = Model1.GetResource<Person>(firstUri);
            var reloadedSecond = Model1.GetResource<Person>(secondUri);

            Assert.AreEqual("First changed", reloadedFirst.FirstName);
            Assert.AreEqual("Second changed", reloadedSecond.FirstName);
            Assert.IsTrue(reloadedFirst.HasProperty(other, "kept"),
                "A bulk update must not delete predicates the loaded copies never saw.");
        }

        /// <summary>
        /// A resource loaded without its mapped types still holds every triple in the unmapped bag, so
        /// committing it must not drop the properties the typed view would have owned. Under the old
        /// whole-resource rewrite, anything the in-memory copy failed to account for was deleted.
        /// </summary>
        [Test]
        public void CommitOfUntypedCopyDoesNotDeleteMappedProperties()
        {
            var resourceUri = BaseUri.GetUriRef("subject");

            var person = Model1.CreateResource<Person>(resourceUri);
            person.FirstName = "Original";
            person.LastName = "Surname";
            person.Commit();

            // Loaded as a plain resource: no property mappings are involved at all.
            var untyped = Model1.GetResource(resourceUri);
            untyped.AddProperty(new Property(BaseUri.GetUriRef("note")), "added");
            untyped.Commit();

            var reloaded = Model1.GetResource<Person>(resourceUri);

            Assert.AreEqual("Original", reloaded.FirstName, "Committing an untyped copy must not drop mapped values.");
            Assert.AreEqual("Surname", reloaded.LastName, "Committing an untyped copy must not drop mapped values.");
        }

        /// <summary>
        /// A blank-node-valued link must round-trip through a mapped collection. This is the read
        /// half of what <see cref="CanRemoveBlankNodeValuedLink"/> covers, and it passes — it is
        /// split out so the half that works stays covered while the write half is quarantined.
        /// </summary>
        /// <remarks>
        /// The blank node cannot be resolved by label — no SPARQL query can address one, because a
        /// label in a query is an existential variable rather than a reference (ADR-0046). It is
        /// therefore skipped when the lazy load binds its subjects, and
        /// <c>ResourceCache.LoadCachedValues</c> materializes it as an unresolved resource: present
        /// in the collection, with its identity, without its properties. Before ADR-0046 this threw
        /// <c>RdfParseException: "Cannot resolve a Relative URI Reference since there is no in-scope
        /// Base URI"</c>, because the subject was interpolated into the lazy-load filter as the
        /// invalid relative IRI <c>&lt;_:0&gt;</c>.
        /// </remarks>
        [Test]
        public void CanReadBlankNodeValuedLink()
        {
            var parentUri = BaseUri.GetUriRef("parent");

            // The typed CreateResource<T> overload rejects blank ids, so the untyped one is used here.
            var child = (Resource)Model1.CreateResource(new UriRef("_:0", true));
            child.AddProperty(new Property(BaseUri.GetUriRef("label")), "Blank child");
            child.Commit();

            var parent = Model1.CreateResource<Person>(parentUri);
            parent.FirstName = "Parent";
            parent.Interests.Add(child);
            parent.Commit();

            var loaded = Model1.GetResource<Person>(parentUri);

            Assert.AreEqual(1, loaded.Interests.Count, "The blank-node link must round-trip.");
            Assert.IsTrue(((UriRef)loaded.Interests.First().Uri).IsBlankId,
                "and it must still be identified as a blank node.");
        }

        /// <summary>
        /// A link to a blank node leaves the store as a blank node (ADR-0055).
        /// </summary>
        /// <remarks>
        /// Virtuoso is the backend this is for. It hands a blank node back as <c>nodeID://b10000</c>, which
        /// is spelled like an IRI, so deciding by the spelling - as writing a query must - would put a
        /// global IRI that names nothing into the document.
        /// </remarks>
        [Test]
        public void ABlankNodeValuedLinkIsWrittenAsABlankNode()
        {
            var parentUri = BaseUri.GetUriRef("parent");

            var child = (Resource)Model1.CreateResource(new UriRef("_:0", true));
            child.AddProperty(new Property(BaseUri.GetUriRef("label")), "Blank child");
            child.Commit();

            var parent = Model1.CreateResource<Person>(parentUri);
            parent.FirstName = "Parent";
            parent.Interests.Add(child);
            parent.Commit();

            var stream = new MemoryStream();
            Model1.GetResource<Person>(parentUri).Write(stream, RdfSerializationFormat.NTriples);

            string document = Encoding.UTF8.GetString(stream.ToArray());

            var graph = new VDS.RDF.Graph();
            StoreBase.TryParse(new StringReader(document), graph, RdfSerializationFormat.NTriples);

            Assert.AreEqual(1, graph.Triples.Count(t => t.Object.NodeType == VDS.RDF.NodeType.Blank), document);
            StringAssert.DoesNotContain("nodeID:", document);
        }

        /// <summary>
        /// A blank node with a mapped type is read as that type and is still a blank node, as a resource and
        /// as the target of a link.
        /// </summary>
        /// <remarks>
        /// On Virtuoso the type decides which class is created, and on that path the identifier lost the
        /// mark that tells <c>nodeID://b10000</c> from an IRI. Written as a document it became one. The
        /// other stores ignored the type of a blank node, so one that the answer named as the target of a
        /// link first was missing from the result. The order of the rows differs from run to run, hence ten
        /// of them.
        /// </remarks>
        [Test]
        public void ABlankNodeWithAMappedTypeStaysABlankNode()
        {
            const int count = 10;

            var parentUri = BaseUri.GetUriRef("parent");

            var turtle = new StringBuilder("@prefix foaf: <http://xmlns.com/foaf/0.1/> . ");

            turtle.Append($"<{parentUri.OriginalString}> a foaf:Person ; foaf:firstName 'Parent' . ");

            for (int i = 0; i < count; i++)
            {
                // Linked through a mapped and an unmapped property.
                turtle.Append($"<{parentUri.OriginalString}> foaf:knows _:c{i} ; foaf:maker _:c{i} . ");
                turtle.Append($"_:c{i} a foaf:Person ; foaf:firstName 'Child' . ");
            }

            Store.Read(turtle.ToString(), Model1.Uri, RdfSerializationFormat.Turtle, true);

            // All at once, so that each link leads to a resource the same answer describes.
            var people = Model1.GetResources<Person>().ToList();

            Assert.AreEqual(count + 1, people.Count);

            var parent = people.Single(p => p.FirstName == "Parent");
            var children = people.Where(p => p.FirstName == "Child").ToList();

            Assert.AreEqual(count, children.Count);
            Assert.IsTrue(children.All(c => c.Uri.IsBlankId));
            Assert.IsFalse(parent.Uri.IsBlankId);
            Assert.AreEqual(2 * count, parent.ListValues().Select(v => v.Item2).OfType<IResource>().Count(r => r.Uri.IsBlankId));

            foreach (var person in people)
            {
                var stream = new MemoryStream();
                person.Write(stream, RdfSerializationFormat.NTriples);

                string document = Encoding.UTF8.GetString(stream.ToArray());

                StringAssert.Contains("_:", document);
                StringAssert.DoesNotContain("nodeID:", document);
            }

            Assert.Throws<ArgumentException>(() => Model1.GetResource<Person>(children[0].Uri),
                "No query can address a blank node (ADR-0046).");
        }

        /// <summary>
        /// Blank nodes are not legal in a SPARQL DELETE template, so a delta that removes a
        /// blank-node-valued triple cannot name it directly — a hazard the old whole-resource rewrite
        /// never hit because it deleted through variables.
        /// </summary>
        /// <remarks>
        /// Quarantined on the <b>write</b> half. The read half was fixed by ADR-0046 and is covered
        /// by <see cref="CanReadBlankNodeValuedLink"/>; this test now gets as far as the delta and
        /// fails there with
        /// <c>SparqlUpdateException: "Cannot create a DELETE command where any of the Triple Patterns
        /// are not constructable triple patterns (Blank Node Variables are not permitted)"</c> —
        /// which is exactly the hazard the test was written for. Removing a blank-node-valued link
        /// needs the delta to delete through a variable bound by a WHERE, not to name the node.
        /// Extends item 6 of <c>doc/trinity-write-semantics.md</c>.
        /// </remarks>
        [Test]
        [Ignore("Blank-node-valued links cannot be removed: a blank node is not legal in a SPARQL DELETE template. See doc/known-test-failures.md.")]
        public void CanRemoveBlankNodeValuedLink()
        {
            var parentUri = BaseUri.GetUriRef("parent");

            // The typed CreateResource<T> overload rejects blank ids, so the untyped one is used here.
            var child = (Resource)Model1.CreateResource(new UriRef("_:0", true));
            child.AddProperty(new Property(BaseUri.GetUriRef("label")), "Blank child");
            child.Commit();

            var parent = Model1.CreateResource<Person>(parentUri);
            parent.FirstName = "Parent";
            parent.Interests.Add(child);
            parent.Commit();

            var loaded = Model1.GetResource<Person>(parentUri);

            Assert.AreEqual(1, loaded.Interests.Count, "The blank-node link must round-trip.");

            loaded.Interests.Remove(loaded.Interests.First());
            loaded.Commit();

            var reloaded = Model1.GetResource<Person>(parentUri);

            Assert.AreEqual(0, reloaded.Interests.Count, "Removing a blank-node-valued link must delete the triple.");
        }

        /// <summary>
        /// Removing a mapped collection value through the unmapped interface, with a value of a
        /// *subclass* of the element type -- Person.Interests is List&lt;Resource&gt;, so a Person is
        /// the ordinary polymorphic case.
        ///
        /// This is the direction the inverted type guard in RemoveOrResetValue actually broke. The test
        /// it had (removing through List&lt;T&gt;.Remove on the collection itself) never enters
        /// RemoveOrResetValue at all, so the mapped-interface path was uncovered: the guard asked
        /// value.GetType().IsAssignableFrom(_genericType), and Person.IsAssignableFrom(Resource) is
        /// false, so every subclass instance was refused outright.
        /// </summary>
        [Test]
        public void RemovesACollectionValueOfASubclassThroughTheMappedInterface()
        {
            var personUri = BaseUri.GetUriRef("subtype-remove-person");
            var interestUri = BaseUri.GetUriRef("subtype-remove-interest");

            var interest = Model1.CreateResource<Person>(interestUri);
            interest.FirstName = "Interest";
            interest.Commit();

            var person = Model1.CreateResource<Person>(personUri);
            person.FirstName = "Person";
            person.AddProperty(foaf.interest, interest);
            person.Commit();

            // Removed from a freshly loaded copy rather than the one that wrote it, because that is
            // the sequence a consumer actually performs -- and it puts the read path in front of the
            // removal, so the value being removed is one the mapping resolved from the store (lazily,
            // via ResourceCache) rather than one it still holds from the AddProperty call.
            var loaded = Model1.GetResource<Person>(personUri);

            Assert.AreEqual(1, loaded.Interests.Count, "Precondition: the link was written.");

            var storedInterest = loaded.Interests.First();

            // A Person into a List<Resource> mapping: the everyday polymorphic case, which used to
            // throw "Provided argument value was not of type Semiodesk.Trinity.Resource".
            Assert.IsInstanceOf<Person>(storedInterest, "Precondition: the value is a subclass of the element type.");
            Assert.DoesNotThrow(() => loaded.RemoveProperty(foaf.interest, storedInterest));

            loaded.Commit();

            var reloaded = Model1.GetResource<Person>(personUri);

            Assert.AreEqual(0, reloaded.Interests.Count, "The removal must reach the store.");
        }

        /// <summary>
        /// The baseline the delta must not break: removing a value has to actually delete the triple,
        /// not merely stop writing it.
        /// </summary>
        [Test]
        public void CommitPersistsRemovedCollectionValues()
        {
            var parentUri = BaseUri.GetUriRef("parent");

            var child = Model1.CreateResource<Person>(BaseUri.GetUriRef("child1"));
            child.FirstName = "Child 1";
            child.Commit();

            var parent = Model1.CreateResource<Person>(parentUri);
            parent.FirstName = "Parent";
            parent.KnownPeople.Add(child);
            parent.Commit();

            var loaded = Model1.GetResource<Person>(parentUri);
            loaded.KnownPeople.Remove(loaded.KnownPeople.First());
            loaded.Commit();

            var reloaded = Model1.GetResource<Person>(parentUri);

            Assert.AreEqual(0, reloaded.KnownPeople.Count, "A removed link must be deleted from the store.");
        }

        #region Links that were not read before they are changed

        private static readonly Property Knows = new Property(new UriRef("http://xmlns.com/foaf/0.1/knows"));

        /// <summary>
        /// A person in the store who knows two others and belongs to a group, loaded again and with none of
        /// the links read.
        /// </summary>
        private Person LoadPersonWithUnreadLinks()
        {
            var person = Model1.CreateResource<Person>(BaseUri.GetUriRef("unread"));
            person.FirstName = "Unread";
            person.Group = CreateGroup("old-group");
            person.KnownPeople.Add(CreatePerson("known-1"));
            person.KnownPeople.Add(CreatePerson("known-2"));
            person.Commit();

            return Model1.GetResource<Person>(person.Uri);
        }

        private Person CreatePerson(string name)
        {
            var person = Model1.CreateResource<Person>(BaseUri.GetUriRef(name));
            person.FirstName = name;
            person.Commit();

            return person;
        }

        private Group CreateGroup(string name)
        {
            var group = Model1.CreateResource<Group>(BaseUri.GetUriRef(name));
            group.AddProperty(foaf.name, name);
            group.Commit();

            return group;
        }

        private static string[] Names(IEnumerable<IResource> resources)
        {
            return resources.Select(r => r.Uri.OriginalString.Split('/', '#').Last()).OrderBy(n => n, StringComparer.Ordinal).ToArray();
        }

        /// <summary>
        /// A link that was set is the link that is read, whether or not the old one was read first.
        /// </summary>
        /// <remarks>
        /// The old link was still waiting to be loaded, and reading the property loaded it over the new one
        /// (#30). Committing then wrote the old link back.
        /// </remarks>
        [Test]
        public void ALinkReplacedBeforeItWasReadStaysReplaced()
        {
            var group = CreateGroup("new-group");

            var person = LoadPersonWithUnreadLinks();
            person.Group = group;

            Assert.AreEqual(group, person.Group);

            person.Commit();

            Assert.AreEqual(group, person.Group);
            Assert.AreEqual(group, Model1.GetResource<Person>(person.Uri).Group);
        }

        [Test]
        public void ALinkClearedBeforeItWasReadStaysCleared()
        {
            var person = LoadPersonWithUnreadLinks();
            person.Group = null;

            Assert.IsNull(person.Group);
            Assert.IsTrue(person.HasUnsavedChanges());

            person.Commit();

            Assert.IsNull(Model1.GetResource<Person>(person.Uri).Group);
        }

        /// <summary>
        /// The unmapped interface reaches the same mapping another way.
        /// </summary>
        [Test]
        public void ALinkReplacedThroughAddPropertyBeforeItWasReadStaysReplaced()
        {
            var group = CreateGroup("new-group");

            var person = LoadPersonWithUnreadLinks();
            person.AddProperty(new Property(new UriRef("http://xmlns.com/foaf/0.1/member")), group);

            Assert.AreEqual(group, person.Group);

            person.Commit();

            Assert.AreEqual(group, Model1.GetResource<Person>(person.Uri).Group);
        }

        [Test]
        public void ACollectionReplacedBeforeItWasReadStaysReplaced()
        {
            var other = CreatePerson("known-3");

            var person = LoadPersonWithUnreadLinks();
            person.KnownPeople = new List<Person> { other };

            CollectionAssert.AreEqual(new[] { "known-3" }, Names(person.KnownPeople));

            person.Commit();

            CollectionAssert.AreEqual(new[] { "known-3" }, Names(Model1.GetResource<Person>(person.Uri).KnownPeople));
        }

        /// <summary>
        /// Adding a link to a collection nobody has read yet adds it, and deletes nothing.
        /// </summary>
        /// <remarks>
        /// The links still waiting to be loaded were no longer counted as soon as the collection held one
        /// value, so the commit took them for removed and deleted them from the store.
        /// </remarks>
        [Test]
        public void ALinkAddedToAnUnreadCollectionKeepsTheOthers()
        {
            var expected = new[] { "known-1", "known-2", "known-3" };

            var person = LoadPersonWithUnreadLinks();
            person.AddProperty(Knows, CreatePerson("known-3"));

            CollectionAssert.AreEqual(expected, Names(person.ListValues(Knows).Cast<IResource>()));
            CollectionAssert.AreEqual(expected,
                Names(person.ListValues().Where(v => v.Item1.Equals(Knows)).Select(v => (IResource)v.Item2)));

            person.Commit();

            CollectionAssert.AreEqual(expected, Names(Model1.GetResource<Person>(person.Uri).KnownPeople));
            CollectionAssert.AreEqual(expected, Names(person.KnownPeople));
        }

        [Test]
        public void ALinkAddedAgainToAnUnreadCollectionIsListedOnce()
        {
            var person = LoadPersonWithUnreadLinks();
            person.AddProperty(Knows, Model1.GetResource<Person>(BaseUri.GetUriRef("known-1")));

            CollectionAssert.AreEqual(new[] { "known-1", "known-2" }, Names(person.ListValues(Knows).Cast<IResource>()));
            Assert.IsFalse(person.HasUnsavedChanges());
        }

        [Test]
        public void ALinkRemovedFromAnUnreadCollectionIsRemoved()
        {
            var person = LoadPersonWithUnreadLinks();
            person.RemoveProperty(Knows, Model1.GetResource<Person>(BaseUri.GetUriRef("known-1")));
            person.Commit();

            CollectionAssert.AreEqual(new[] { "known-2" }, Names(person.KnownPeople));
            CollectionAssert.AreEqual(new[] { "known-2" }, Names(Model1.GetResource<Person>(person.Uri).KnownPeople));
        }

        #endregion

        /// <summary>
        /// Replacing one value with another, where both are hard to write, leaves exactly the new one -
        /// through the delta, the wholesale replace and the bulk API (ADR-0052).
        /// </summary>
        /// <remarks>
        /// Each path writes the old value into a <c>DELETE</c> template, so a value that does not come out
        /// of the serializer exactly as it went in would leave the old triple behind, or delete another.
        /// </remarks>
        [Test]
        public void ReplacingAnyStringValueLeavesOnlyTheNewOne()
        {
            string[] values = HostileLiterals.Values(Model2.Uri);

            var delta = BaseUri.GetUriRef("any-string-delta");
            var wholesale = BaseUri.GetUriRef("any-string-wholesale");
            var bulk = BaseUri.GetUriRef("any-string-bulk");

            foreach (var uri in new[] { delta, wholesale, bulk })
            {
                var contact = Model1.CreateResource<PersonContact>(uri);
                contact.NameGiven = values[0];
                contact.Commit();
            }

            for (int i = 1; i < values.Length; i++)
            {
                string value = values[i];
                string name = SparqlLiteralOracle.Display(value);

                var loaded = Model1.GetResource<PersonContact>(delta);
                loaded.NameGiven = value;
                loaded.Commit();

                // Neither new nor synchronized: the only route to the wholesale branch.
                var replacement = new PersonContact(wholesale);
                replacement.SetModel(Model1);
                replacement.NameGiven = value;
                replacement.IsNew = false;
                replacement.Commit();

                var batched = Model1.GetResource<PersonContact>(bulk);
                batched.NameGiven = value;
                Model1.UpdateResources(new Resource[] { batched });

                foreach (var uri in new[] { delta, wholesale, bulk })
                {
                    Assert.AreEqual(1, HostileLiterals.CountValues(Model1, uri, NCO.nameGiven), uri + " " + name);
                    Assert.AreEqual(value, Model1.GetResource<PersonContact>(uri).NameGiven, uri + " " + name);
                }
            }

            HostileLiterals.AssertNothingEscaped(Store, Model1, Model2);
        }

        /// <summary>
        /// A graph IRI that cannot be written verbatim is refused by every write path, naming it, and
        /// nothing is written (ADR-0052).
        /// </summary>
        /// <remarks>
        /// Each path wrote the graph's <c>OriginalString</c> between angle brackets, so a <c>&gt;</c> in it
        /// ended the IRI and the rest was read as part of the update. This one completes the insert
        /// template into three operations, the second writing the sentinel into <c>Model2</c>.
        /// </remarks>
        [Test]
        public virtual void AGraphIriThatCannotBeWrittenIsRefusedByEveryWritePath()
        {
            string s = SparqlSerializer.SerializeUri(HostileLiterals.Sentinel);
            string triple = s + " " + s + " " + s;

            var graph = new UriRef("http://example.org/g> { " + triple + " } } ; INSERT DATA { GRAPH "
                + SparqlSerializer.SerializeIriRef(Model2.Uri) + " { " + triple + " } } ; INSERT { GRAPH <http://example.org/x",
                UriKind.RelativeOrAbsolute);

            var created = new PersonContact(BaseUri.GetUriRef("graph-iri-new"));
            created.NameGiven = "created";

            var replacement = new PersonContact(BaseUri.GetUriRef("graph-iri-wholesale"));
            replacement.NameGiven = "replaced";
            replacement.IsNew = false;

            var committed = Model1.CreateResource<PersonContact>(BaseUri.GetUriRef("graph-iri-delta"));
            committed.NameGiven = "before";
            committed.Commit();

            var loaded = Model1.GetResource<PersonContact>(committed.Uri);
            loaded.NameGiven = "after";

            var refusals = new Dictionary<string, TestDelegate>
            {
                { "insert", () => Store.UpdateResource(created, graph) },
                { "wholesale", () => Store.UpdateResource(replacement, graph) },
                { "delta", () => Store.UpdateResource(loaded, graph) },
                { "bulk", () => Store.UpdateResources(new Resource[] { loaded }, graph) },
            };

            foreach (var refusal in refusals)
            {
                var e = Assert.Throws<NotSupportedException>(refusal.Value, refusal.Key);

                StringAssert.Contains("http://example.org/g>", e.Message, refusal.Key);
            }

            HostileLiterals.AssertNothingEscaped(Store, Model1, Model2);
        }

        #endregion
    }
}
