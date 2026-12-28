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
using System.Linq;
using NUnit.Framework;

namespace Semiodesk.Trinity.Tests.Query
{
    /// <summary>
    /// The punctuation RDF 1.2 adds to SPARQL passes the preprocessor as it is, and what stands inside is
    /// treated like the rest of the query (ADR-0055).
    /// </summary>
    [TestFixture]
    public class SparqlTripleTermSyntaxTest
    {
        private const string A = "<http://ex/a>";

        private const string B = "<http://ex/b>";

        private const string C = "<http://ex/c>";

        private static string Query(string pattern) => new SparqlQuery("SELECT ?x WHERE { " + pattern + " }").ToString();

        private static string Update(string pattern) => new SparqlUpdate("INSERT DATA { " + pattern + " }").ToString();

        /// <summary>
        /// Each piece of punctuation is one token, written back without a space inside: a store refuses
        /// <c>&lt;&lt; (</c>. It is found without spaces around it as well.
        /// </summary>
        [TestCase("?r ?q <<( " + A + " " + B + " ?x )>> .", "?r ?q <<(" + A + B + "?x)>>.")]
        [TestCase("<< " + A + " " + B + " ?x >> ?q ?v .", "<<" + A + B + "?x>>?q ?v.")]
        [TestCase("<< " + A + " " + B + " " + C + " >> ?q ?v .", "<<" + A + B + C + ">>?q ?v.")]
        [TestCase("<< " + A + " " + B + " ?x ~ ?r >> ?q ?v .", "<<" + A + B + "?x~?r>>?q ?v.")]
        [TestCase(A + " " + B + " ?x ~ ?r {| ?q ?v |} .", A + B + "?x~?r{|?q ?v|}.")]
        [TestCase(A + " " + B + " ?x ~ {| ?q ?v ; ?w 5 |} {| ?q \"x\" |} .", A + B + "?x~{|?q ?v;?w 5|}{|?q'x'|}.")]
        [TestCase("?r ?q <<( ?s ?p <<( " + A + " " + B + " ?x )>> )>> .", "?r ?q<<(?s ?p<<(" + A + B + "?x)>>)>>.")]
        [TestCase("<< << ?s ?p ?x >> ?q " + C + " >> ?v ?w .", "<<<<?s ?p ?x>>?q " + C + ">>?v ?w.")]
        [TestCase("?s ?p \"x\"@en ~ ?r .", "?s ?p 'x'@en~?r.")]
        [TestCase("?s ?p _:b . << ?s ?p 5 >> ?q 6 . << ?s ?p ?x >> ?q ?v .", "?s ?p _:b.<<?s ?p 5>>?q 6.<<?s ?p ?x>>?q ?v.")]
        [TestCase("BIND ( <<( " + A + " " + B + " true )>> AS ?x )", "BIND(<<(" + A + B + "true)>> AS ?x)")]
        public void ThePunctuationIsWrittenBackAsItIs(string spaced, string tight)
        {
            string expected = "SELECT ?x WHERE { " + spaced + " }";

            Assert.AreEqual(expected, Query(spaced));
            Assert.AreEqual(expected, Query(tight));
            Assert.AreEqual("INSERT DATA { " + spaced + " }", Update(tight));
        }

        /// <summary>
        /// The base class reads through a buffer of 1024 characters unless the reader is one it takes as it is.
        /// Behind such a buffer, the text ahead of the tokeniser is not the text looked at.
        /// </summary>
        [Test]
        public void ThePunctuationIsFoundAnywhereInALongQuery()
        {
            foreach (int length in Enumerable.Range(1000, 60))
            {
                string pattern = "?s ?p \"" + new string('x', length) + "\" . ?r ?q <<( ?s ?p ?x )>> .";

                Assert.AreEqual("SELECT ?x WHERE { " + pattern + " }", Query(pattern));
            }
        }

        /// <summary>
        /// The same characters elsewhere are no punctuation: in an IRI, a literal, a comparison or a path.
        /// </summary>
        [TestCase("?s <http://ex/~a> ?x .")]
        [TestCase("?s ?p \"<<( ?s ?p ?o )>> {| ~ |}\" .")]
        [TestCase("?s ?p ?x . FILTER ( ?x < 5 && ?x > 1 || ?x >= 3 && ?x != <http://ex/a> )")]
        [TestCase("?s <http://ex/a> | <http://ex/b> ?x .")]
        public void OtherUsesOfTheCharactersAreNotAffected(string pattern)
        {
            var query = new SparqlQuery("SELECT ?x WHERE { " + pattern + " }");

            Assert.AreEqual("SELECT ?x WHERE { " + pattern + " }", query.ToString());
            Assert.IsFalse(query.Preprocessor.UsesTripleTerms);
        }

        /// <summary>
        /// An IRI inside is checked like any other: its escape is decoded, and the <c>&gt;</c> would end it early
        /// (ADR-0052).
        /// </summary>
        [TestCase("?r ?q <<( <http://ex/a\\u003Eb> ?p ?x )>> .")]
        [TestCase("<< ?s ?p <http://ex/a\\u003Eb> >> ?q ?x .")]
        [TestCase("?s ?p ?x {| <http://ex/a\\u003Eb> ?v |} .")]
        [TestCase("?s ?p ?x ~ <http://ex/a\\u003Eb> .")]
        public void AnIriInsideIsChecked(string pattern)
        {
            var query = new SparqlQuery("SELECT ?x WHERE { " + pattern + " }");

            Assert.Throws<NotSupportedException>(() => query.ToString());
        }

        [TestCaseSource(typeof(HostileLiterals), nameof(HostileLiterals.Cases))]
        public void AParameterInsideIsBound(string value)
        {
            string text = new SparqlQuery("ASK { ?r ?q <<(@s @p @o)>>. @s @p @o~@r{|@p @o|}. }")
                .Bind("@s", new Uri("http://ex/a"))
                .Bind("@p", new Uri("http://ex/b"))
                .Bind("@r", new Uri("http://ex/c"))
                .Bind("@o", value)
                .ToString();

            string o = SparqlSerializer.SerializeString(value);

            Assert.AreEqual($"ASK {{ ?r ?q <<( {A} {B} {o} )>> . {A} {B} {o} ~ {C} {{| {B} {o} |}} . }}", text);
        }

        /// <summary>
        /// The tokeniser removes the backslash from <c>ex:a\~</c>. Written back without it, the name ends before
        /// the <c>~</c>, and the store adds a reifier.
        /// </summary>
        [TestCase("?s ?p ex:a\\~ .")]
        [TestCase("?s ?p ex:a\\~b ~ ?r .")]
        [TestCase("?s ?p \"1\" ^^ex:a\\~ .")]
        public void AnEscapedTildeInAPrefixedNameStaysEscaped(string pattern)
        {
            StringAssert.EndsWith("SELECT ?s WHERE { " + pattern + " }",
                new SparqlQuery("PREFIX ex: <http://ex/> SELECT ?s WHERE { " + pattern + " }").ToString());
        }

        /// <summary>
        /// A triple inside a triple term or a reified triple is named, not stated, so its three variables do not
        /// make the result one of statements: <c>GetResources</c> would return resources for them. A triple that
        /// is annotated is stated, whatever its annotation holds. What the annotation says has the reifier as its
        /// subject and not the variable in front of it.
        /// </summary>
        [TestCase("SELECT ?s ?p ?o WHERE { ?r ?q <<( ?s ?p ?o )>> . }", false)]
        [TestCase("SELECT ?s ?p ?o WHERE { <urn:r> <urn:q> <<( ?s ?p ?o )>> . }", false)]
        [TestCase("SELECT ?s ?p ?o WHERE { << ?s ?p ?o >> <urn:q> <urn:v> . }", false)]
        [TestCase("SELECT * WHERE { <urn:r> <urn:q> <<( ?s ?p ?o )>> . }", false)]
        [TestCase("SELECT * WHERE { << ?s ?p ?o >> <urn:q> <urn:v> }", false)]
        [TestCase("SELECT ?s ?p ?o WHERE { ?s ?p ?o . <urn:r> <urn:q> <<( ?s ?p ?o )>> . }", true)]
        [TestCase("SELECT ?s ?p ?o WHERE { <urn:r> <urn:q> <<( ?s ?p ?o )>> . ?s ?p ?o . }", true)]
        [TestCase("SELECT * WHERE { ?s ?p ?o . <urn:r> <urn:q> <<( ?s ?p ?o )>> . }", true)]
        [TestCase("SELECT ?s ?p ?o WHERE { ?s ?p ?o {| <urn:q> <urn:v> |} . }", true)]
        [TestCase("SELECT ?s ?p ?o WHERE { ?s ?p ?o ~ <urn:r> . }", true)]
        // The annotation or the reifier has variables or a triple term of its own.
        [TestCase("SELECT ?s ?p ?o WHERE { ?s ?p ?o {| <urn:q> ?c |} . FILTER(?c > 0.5) }", true)]
        [TestCase("SELECT ?s ?p ?o WHERE { ?s ?p ?o ~ ?r . }", true)]
        [TestCase("SELECT ?s ?p ?o WHERE { ?s ?p ?o ~ ?r {| ?q ?v ; ?w <<( ?a ?b ?c )>> |} ~ ?t . }", true)]
        [TestCase("SELECT ?s ?p ?o WHERE { ?s ?p ?o {| <urn:q> <<( ?s ?p ?o )>> |} . }", true)]
        [TestCase("SELECT ?s ?p ?o WHERE { ?s ?p ?o ; <urn:q> <<( ?a ?b ?c )>> . }", true)]
        [TestCase("SELECT ?s ?p ?o WHERE { ?s <urn:q> <urn:v> ~ ?r ; ?p ?o . }", true)]
        [TestCase("SELECT * WHERE { ?s ?p ?o {| <urn:q> <<( <urn:a> <urn:b> <urn:c> )>> |} }", true)]
        [TestCase("SELECT * WHERE { ?s ?p ?o {| <urn:q> ?s |} }", true)]
        [TestCase("SELECT * WHERE { ?s ?p ?o ~ ?s }", true)]
        // Some of the three variables are inside.
        [TestCase("SELECT ?s ?p ?o WHERE { ?s <urn:q> <urn:v> {| ?p ?o |} . }", false)]
        [TestCase("SELECT ?s ?p ?o WHERE { ?s <urn:q> <urn:v> ~ <urn:r> {| ?p ?o |} . }", false)]
        [TestCase("SELECT ?s ?p ?o WHERE { ?s ?p <urn:v> ~ ?o . }", false)]
        [TestCase("SELECT ?s ?p ?o WHERE { ?s ?p <<( ?o <urn:q> <urn:v> )>> . }", false)]
        [TestCase("SELECT * WHERE { ?s <urn:q> <urn:v> {| ?p ?o |} . }", false)]
        [TestCase("SELECT * WHERE { ?s <urn:q> <urn:v> {| ?p ?o |} }", false)]
        [TestCase("SELECT * WHERE { ?s ?p <urn:v> ~ ?o }", false)]
        // The subject is the reifier of the triple named first.
        [TestCase("SELECT ?s ?p ?o WHERE { << <urn:a> <urn:b> <urn:c> >> <urn:q> ?s ; ?p ?o . }", false)]
        // As without an annotation, SELECT * returns statements only if it returns three variables.
        [TestCase("SELECT * WHERE { ?s ?p ?o ~ ?r . }", false)]
        public void OnlyAStatedTripleProvidesStatements(string query, bool expected)
        {
            Assert.AreEqual(expected, new SparqlQuery(query).ProvidesStatements());
        }

        /// <summary>
        /// Outside a query's body the punctuation means nothing, and is refused before a store sees it.
        /// </summary>
        [TestCase("~ SELECT ?s WHERE { ?s ?p ?o }")]
        [TestCase("PREFIX ex: <<http://ex/> SELECT ?s WHERE { ?s ?p ?o }")]
        public void ThePrologueHoldsNone(string query)
        {
            Assert.Throws<VDS.RDF.Parsing.RdfParseException>(() => new SparqlQuery(query));
        }
    }
}
