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

// Throwaway probe (RDF 1.2 research): what dotNetRDF 3.5.2 parses, holds, writes and queries.
using System;
using System.IO;
using System.Linq;
using System.Text;
using VDS.RDF;
using VDS.RDF.Parsing;
using VDS.RDF.Parsing.Tokens;
using VDS.RDF.Query;
using VDS.RDF.Update;
using VDS.RDF.Writing;
using VDS.RDF.Writing.Formatting;

static class P
{
    const string Pfx = "@prefix : <http://ex/> .\n@prefix rdf: <http://www.w3.org/1999/02/22-rdf-syntax-ns#> .\n";

    static string Short(Exception e) => e.GetType().Name + ": " + e.Message.Replace("\n", " ").Replace("\r", "");
    static string Cut(string s, int n = 1600) => s.Length > n ? s.Substring(0, n) + "…" : s;

    static string Describe(INode n)
    {
        switch (n)
        {
            case ITripleNode t: return "TRIPLE<<" + Describe(t.Triple.Subject) + " " + Describe(t.Triple.Predicate) + " " + Describe(t.Triple.Object) + ">>";
            case IUriNode u: return "<" + u.Uri.OriginalString.Replace("http://ex/", ":").Replace("http://www.w3.org/1999/02/22-rdf-syntax-ns#", "rdf:") + ">";
            case IBlankNode b: return "_:" ;
            case ILiteralNode l: return "\"" + l.Value + "\"" + (string.IsNullOrEmpty(l.Language) ? "" : "@" + l.Language) + (l.DataType != null && string.IsNullOrEmpty(l.Language) ? "^^" + l.DataType.Fragment : "");
            default: return n == null ? "null" : n.GetType().Name;
        }
    }

    static string Dump(IGraph g) => g.Triples.Count + " triple(s): " + string.Join(" | ", g.Triples.Select(t => Describe(t.Subject) + " " + Describe(t.Predicate) + " " + Describe(t.Object)).OrderBy(x => x));

    static void Head(string s) { Console.WriteLine(); Console.WriteLine("===== " + s + " ====="); }

    static void Try(string label, Func<string> f)
    {
        try { Console.WriteLine("  " + label + " -> " + Cut(f())); }
        catch (Exception e) { Console.WriteLine("  " + label + " -> THROWS " + Cut(Short(e))); }
    }

    static readonly (string name, string body)[] TurtleCases =
    {
        ("CG quoted triple as subject   << :a :b :c >> :p :o", "<< :a :b :c >> :p :o ."),
        ("CG quoted triple as object    :x :says << :a :b :c >>", ":x :says << :a :b :c >> ."),
        ("annotation                    :a :b :c {| :e \"x\" |}", ":a :b :c {| :e \"x\" |} ."),
        ("1.2 triple term object        :x :says <<( :a :b :c )>>", ":x :says <<( :a :b :c )>> ."),
        ("1.2 explicit reifies          :r rdf:reifies <<( :a :b :c )>>", ":r rdf:reifies <<( :a :b :c )>> ."),
        ("1.2 named reifier             << :a :b :c ~ :r >> :p :o", "<< :a :b :c ~ :r >> :p :o ."),
        ("1.2 named reifier annotation  :a :b :c ~ :r {| :e \"x\" |}", ":a :b :c ~ :r {| :e \"x\" |} ."),
        ("1.2 VERSION directive         VERSION \"1.2\"", "VERSION \"1.2\"\n:a :b :c ."),
        ("1.2 @version directive        @version \"1.2\" .", "@version \"1.2\" .\n:a :b :c ."),
        ("1.2 base direction            :a :b \"x\"@en--ltr", ":a :b \"x\"@en--ltr ."),
    };

    static void Main()
    {
        Console.WriteLine("dotNetRDF " + typeof(Graph).Assembly.GetName().Version + " / " + System.Diagnostics.FileVersionInfo.GetVersionInfo(typeof(Graph).Assembly.Location).ProductVersion);

        Head("Turtle parser, by syntax");
        Console.WriteLine("  TurtleSyntax values: " + string.Join(", ", Enum.GetNames(typeof(TurtleSyntax))));
        foreach (var c in TurtleCases)
        {
            Console.WriteLine(" " + c.name);
            Try("default ctor", () => { var g = new Graph(); new TurtleParser().Load(g, new StringReader(Pfx + c.body)); return Dump(g); });
            foreach (TurtleSyntax s in Enum.GetValues(typeof(TurtleSyntax)))
                Try(s.ToString(), () => { var g = new Graph(); new TurtleParser(s, false).Load(g, new StringReader(Pfx + c.body)); return Dump(g); });
        }

        Head("N-Triples parser");
        Console.WriteLine("  NTriplesSyntax values: " + string.Join(", ", Enum.GetNames(typeof(NTriplesSyntax))));
        var ntCases = new[]
        {
            ("CG subject", "<< <http://ex/a> <http://ex/b> <http://ex/c> >> <http://ex/p> <http://ex/o> ."),
            ("CG object", "<http://ex/x> <http://ex/says> << <http://ex/a> <http://ex/b> <http://ex/c> >> ."),
            ("1.2 object (what Fuseki 6 sends)", "<http://ex/x> <http://ex/says> <<( <http://ex/a> <http://ex/b> <http://ex/c> )>> ."),
            ("1.2 direction", "<http://ex/a> <http://ex/b> \"x\"@en--ltr ."),
        };
        foreach (var c in ntCases)
        {
            Console.WriteLine(" " + c.Item1);
            Try("default ctor", () => { var g = new Graph(); new NTriplesParser().Load(g, new StringReader(c.Item2)); return Dump(g); });
            foreach (NTriplesSyntax s in Enum.GetValues(typeof(NTriplesSyntax)))
                Try(s.ToString(), () => { var g = new Graph(); new NTriplesParser(s).Load(g, new StringReader(c.Item2)); return Dump(g); });
        }

        Head("TriG / N-Quads parser (default ctor)");
        Try("TriG CG subject", () => { var ts = new TripleStore(); new TriGParser().Load(ts, new StringReader("@prefix : <http://ex/> . :g { << :a :b :c >> :p :o . }")); return string.Join(" || ", ts.Graphs.Select(Dump)); });
        Try("TriG 1.2 object", () => { var ts = new TripleStore(); new TriGParser().Load(ts, new StringReader("@prefix : <http://ex/> . :g { :x :says <<( :a :b :c )>> . }")); return string.Join(" || ", ts.Graphs.Select(Dump)); });
        Try("TriG annotation", () => { var ts = new TripleStore(); new TriGParser().Load(ts, new StringReader("@prefix : <http://ex/> . :g { :a :b :c {| :e \"x\" |} . }")); return string.Join(" || ", ts.Graphs.Select(Dump)); });
        Console.WriteLine("  TriGSyntax values: " + string.Join(", ", Enum.GetNames(typeof(TriGSyntax))));
        foreach (TriGSyntax s in Enum.GetValues(typeof(TriGSyntax)))
            Try("TriG 1.2 object, " + s, () => { var ts = new TripleStore(); new TriGParser(s).Load(ts, new StringReader("@prefix : <http://ex/> . :g { :x :says <<( :a :b :c )>> . }")); return string.Join(" || ", ts.Graphs.Select(Dump)); });
        Try("N-Quads 1.2 object", () => { var ts = new TripleStore(); new NQuadsParser().Load(ts, new StringReader("<http://ex/x> <http://ex/says> <<( <http://ex/a> <http://ex/b> <http://ex/c> )>> <http://ex/g> .")); return string.Join(" || ", ts.Graphs.Select(Dump)); });
        Try("N-Quads CG object", () => { var ts = new TripleStore(); new NQuadsParser().Load(ts, new StringReader("<http://ex/x> <http://ex/says> << <http://ex/a> <http://ex/b> <http://ex/c> >> <http://ex/g> .")); return string.Join(" || ", ts.Graphs.Select(Dump)); });

        Head("RDF/XML parser: rdf:parseType=\"Triple\" (what Fuseki 6 sends)");
        const string rdfxml = "<rdf:RDF xmlns:rdf=\"http://www.w3.org/1999/02/22-rdf-syntax-ns#\" xmlns:e=\"http://ex/\"><rdf:Description rdf:about=\"http://ex/x\"><e:name>X</e:name><e:says rdf:parseType=\"Triple\"><rdf:Description rdf:about=\"http://ex/a\"><e:likes rdf:resource=\"http://ex/d\"/></rdf:Description></e:says></rdf:Description></rdf:RDF>";
        Try("RdfXmlParser", () => { var g = new Graph(); new RdfXmlParser().Load(g, new StringReader(rdfxml)); return Dump(g); });

        Head("SPARQL results parsers on Fuseki 6.3.0's actual payloads");
        const string json = "{ \"head\": { \"vars\": [ \"s\" , \"p\" , \"o\" ] } , \"results\": { \"bindings\": [ { \"s\": { \"type\": \"uri\" , \"value\": \"http://ex/x\" } , \"p\": { \"type\": \"uri\" , \"value\": \"http://ex/says\" } , \"o\": { \"type\": \"triple\" , \"value\": { \"subject\":  { \"type\": \"uri\" , \"value\": \"http://ex/a\" } , \"predicate\": { \"type\": \"uri\" , \"value\": \"http://ex/likes\" } , \"object\":   { \"type\": \"uri\" , \"value\": \"http://ex/d\" } } } } ] } }";
        const string xml = "<?xml version=\"1.0\"?><sparql xmlns=\"http://www.w3.org/2005/sparql-results#\"><head><variable name=\"s\"/><variable name=\"p\"/><variable name=\"o\"/></head><results><result><binding name=\"s\"><uri>http://ex/x</uri></binding><binding name=\"p\"><uri>http://ex/says</uri></binding><binding name=\"o\"><triple><subject><uri>http://ex/a</uri></subject><predicate><uri>http://ex/likes</uri></predicate><object><uri>http://ex/d</uri></object></triple></binding></result></results></sparql>";
        const string tsv = "?s\t?p\t?o\n<http://ex/x>\t<http://ex/says>\t<<( <http://ex/a> <http://ex/likes> <http://ex/d> )>>\n";
        const string csv = "s,p,o\nhttp://ex/x,http://ex/says,<<( <http://ex/a> <http://ex/likes> <http://ex/d> )>>\n";
        const string jsonDir = "{ \"head\": { \"vars\": [ \"o\" ] } , \"results\": { \"bindings\": [ { \"o\": { \"type\": \"literal\" , \"xml:lang\": \"en\" , \"its:dir\": \"ltr\" , \"value\": \"abc\" } } ] } }";
        const string xmlDir = "<?xml version=\"1.0\"?><sparql xmlns=\"http://www.w3.org/2005/sparql-results#\"><head><variable name=\"o\"/></head><results><result><binding name=\"o\"><literal xmlns:its=\"http://www.w3.org/2005/11/its\" its:version=\"2.0\" xml:lang=\"en\" its:dir=\"ltr\">abc</literal></binding></result></results></sparql>";
        string Rs(SparqlResultSet rs) => rs.Count + " row(s): " + string.Join(" ; ", rs.Select(r => string.Join(", ", r.Variables.Select(v => v + "=" + (r.HasBoundValue(v) ? Describe(r[v]) + " [" + r[v].NodeType + "]" : "<unbound>")))));
        Try("SparqlJsonParser (triple)", () => { var rs = new SparqlResultSet(); new SparqlJsonParser().Load(rs, new StringReader(json)); return Rs(rs); });
        Try("SparqlXmlParser  (triple)", () => { var rs = new SparqlResultSet(); new SparqlXmlParser().Load(rs, new StringReader(xml)); return Rs(rs); });
        Try("SparqlTsvParser  (triple)", () => { var rs = new SparqlResultSet(); new SparqlTsvParser().Load(rs, new StringReader(tsv)); return Rs(rs); });
        Try("SparqlCsvParser  (triple)", () => { var rs = new SparqlResultSet(); new SparqlCsvParser().Load(rs, new StringReader(csv)); return Rs(rs); });
        Try("SparqlJsonParser (its:dir)", () => { var rs = new SparqlResultSet(); new SparqlJsonParser().Load(rs, new StringReader(jsonDir)); return Rs(rs); });
        Try("SparqlXmlParser  (its:dir)", () => { var rs = new SparqlResultSet(); new SparqlXmlParser().Load(rs, new StringReader(xmlDir)); return Rs(rs); });

        Head("Term model + writers: a graph holding  :x :says <<( :a :likes :d )>>  and a reifier");
        var graph = new Graph(new UriNode(new Uri("http://ex/g")));
        graph.NamespaceMap.AddNamespace("", new Uri("http://ex/"));
        INode N(string l) => graph.CreateUriNode(new Uri("http://ex/" + l));
        var inner = new Triple(N("a"), N("likes"), N("d"));
        var tn = new TripleNode(inner);
        Try("assert triple with triple-node OBJECT", () => { graph.Assert(new Triple(N("x"), N("says"), tn)); return "ok"; });
        Try("assert rdf:reifies", () => { graph.Assert(new Triple(N("r"), graph.CreateUriNode(new Uri("http://www.w3.org/1999/02/22-rdf-syntax-ns#reifies")), tn)); return "ok"; });
        Console.WriteLine("  graph: " + Dump(graph) + "; QuotedTriples=" + graph.QuotedTriples.Count() + "; ContainsTriple(inner)=" + graph.ContainsTriple(inner) + "; ContainsQuotedTriple(inner)=" + graph.ContainsQuotedTriple(inner));
        string W(IRdfWriter w) { var sw = new System.IO.StringWriter(); w.Save(graph, sw); return sw.ToString().Replace("\r", "").Replace("\n", " ⏎ "); }
        Try("CompressingTurtleWriter()", () => W(new CompressingTurtleWriter()));
        Try("CompressingTurtleWriter(Rdf11Star)", () => W(new CompressingTurtleWriter(TurtleSyntax.Rdf11Star)));
        Try("CompressingTurtleWriter(W3C)", () => W(new CompressingTurtleWriter(TurtleSyntax.W3C)));
        Try("NTriplesWriter()", () => W(new NTriplesWriter()));
        Try("NTriplesWriter(Rdf11Star)", () => W(new NTriplesWriter(NTriplesSyntax.Rdf11Star)));
        Try("RdfXmlWriter()", () => W(new RdfXmlWriter()));
        Try("PrettyRdfXmlWriter()", () => W(new PrettyRdfXmlWriter()));
        Try("JsonLdWriter", () => { var ts = new TripleStore(); ts.Add(graph); var sw = new System.IO.StringWriter(); new JsonLdWriter().Save(ts, sw); return sw.ToString().Replace("\n", " "); });
        Try("TriGWriter()", () => { var ts = new TripleStore(); ts.Add(graph); var sw = new System.IO.StringWriter(); new TriGWriter().Save(ts, sw); return sw.ToString().Replace("\r", "").Replace("\n", " ⏎ "); });
        Try("NQuadsWriter()", () => { var ts = new TripleStore(); ts.Add(graph); var sw = new System.IO.StringWriter(); new NQuadsWriter().Save(ts, sw); return sw.ToString().Replace("\r", "").Replace("\n", " ⏎ "); });
        Try("SparqlFormatter.Format(tripleNode)", () => new SparqlFormatter().Format(tn));
        Try("TurtleFormatter.Format(tripleNode)", () => new TurtleFormatter().Format(tn));
        Try("TurtleStarFormatter? NTriplesFormatter(Rdf11Star)", () => new NTriplesFormatter(NTriplesSyntax.Rdf11Star).Format(tn));
        Try("tripleNode.ToString()", () => tn.ToString());

        Head("SPARQL query parser");
        Console.WriteLine("  SparqlQuerySyntax values: " + string.Join(", ", Enum.GetNames(typeof(SparqlQuerySyntax))) + "; default of SparqlQueryParser(): " + new SparqlQueryParser().SyntaxMode);
        const string qp = "PREFIX : <http://ex/> PREFIX rdf: <http://www.w3.org/1999/02/22-rdf-syntax-ns#> ";
        var queries = new[]
        {
            ("CG quoted pattern as subject   << ?s :b ?o >> :p ?c", "SELECT * { << ?s :b ?o >> :p ?c }"),
            ("annotation pattern             ?s :b ?o {| :e ?e |}", "SELECT * { ?s :b ?o {| :e ?e |} }"),
            ("1.2 triple term as object      ?r rdf:reifies <<( :a :b :c )>>", "SELECT * { ?r rdf:reifies <<( :a :b :c )>> }"),
            ("1.2 named reifier pattern      << ?s :b ?o ~ ?r >> :p ?c", "SELECT * { << ?s :b ?o ~ ?r >> :p ?c }"),
            ("functions TRIPLE/SUBJECT/isTRIPLE", "SELECT (SUBJECT(?t) AS ?x) (isTRIPLE(?t) AS ?y) { BIND(TRIPLE(:a,:b,:c) AS ?t) }"),
            ("1.2 functions LANGDIR/hasLANG", "SELECT (LANGDIR(?o) AS ?d) (hasLANG(?o) AS ?h) { ?s ?p ?o }"),
            ("1.2 VERSION directive", "VERSION \"1.2\" SELECT * { ?s ?p ?o }"),
        };
        foreach (var c in queries)
        {
            Console.WriteLine(" " + c.Item1);
            foreach (SparqlQuerySyntax s in Enum.GetValues(typeof(SparqlQuerySyntax)))
                Try(s.ToString(), () => { var q = new SparqlQueryParser(s).ParseFromString(qp + c.Item2); return "parses; ToString = " + q.ToString().Replace("\r", "").Replace("\n", " "); });
        }

        Head("SPARQL update parser (default)");
        var updates = new[]
        {
            ("INSERT DATA CG subject", "INSERT DATA { << :a :b :c >> :p :o }"),
            ("INSERT DATA annotation", "INSERT DATA { :a :b :c {| :e 'x' |} }"),
            ("INSERT DATA 1.2 triple term", "INSERT DATA { :r rdf:reifies <<( :a :b :c )>> }"),
            ("DELETE WHERE 1.2 triple term", "DELETE WHERE { ?r rdf:reifies <<( :a :b :c )>> }"),
        };
        foreach (var c in updates)
            Try(c.Item1, () => { var u = new SparqlUpdateParser().ParseFromString(qp + c.Item2); return "parses; ToString = " + u.ToString().Replace("\r", "").Replace("\n", " "); });

        Head("SPARQL tokeniser (what Trinity's preprocessor is built on)");
        string Tokens(string text, SparqlQuerySyntax syn)
        {
            var tok = new SparqlTokeniser(new StringReader(text), syn);
            var sb = new StringBuilder();
            IToken t;
            int guard = 0;
            while ((t = tok.GetNextToken()).TokenType != Token.EOF && guard++ < 200)
                sb.Append('[').Append(TokenName(t.TokenType)).Append(' ').Append(t.Value).Append("] ");
            return sb.ToString();
        }
        foreach (var text in new[] { "SELECT * { ?r <http://p> <<( <http://a> <http://b> 'c' )>> }", "SELECT * { << ?s <http://b> ?o >> <http://p> ?c }", "SELECT * { ?s <http://b> ?o {| <http://e> ?e |} }", "SELECT * { ?s <http://b> ?o ~ <http://r> }", "INSERT DATA { <http://a> <http://b> 'x'@en--ltr }" })
            foreach (var syn in new[] { SparqlQuerySyntax.Sparql_1_1, SparqlQuerySyntax.Extended })
                Try(syn + ": " + text, () => Tokens(text, syn));

        Head("Leviathan (in-memory engine) over CG-style data parsed by dotNetRDF itself");
        Try("load + query", () =>
        {
            var g = new Graph(new UriNode(new Uri("http://ex/g")));
            new TurtleParser(TurtleSyntax.Rdf11Star, false).Load(g, new StringReader(Pfx + ":a :calls :b {| :evidence \"line 42\" |} . :a :name \"A\" ."));
            var ts = new TripleStore(); ts.Add(g);
            var sbq = new StringBuilder("data: " + Dump(g));
            var proc = new LeviathanQueryProcessor(new VDS.RDF.Query.Datasets.InMemoryDataset(ts, true));
            foreach (var (n, q, syn) in new[]
            {
                ("spo", "SELECT * { ?s ?p ?o }", SparqlQuerySyntax.Sparql_1_1),
                ("quoted-subject pattern", "SELECT * { << ?s :calls ?o >> :evidence ?e }", SparqlQuerySyntax.Sparql_Star_1_1),
                ("annotation pattern", "SELECT * { ?s :calls ?o {| :evidence ?e |} }", SparqlQuerySyntax.Sparql_Star_1_1),
                ("isTRIPLE/SUBJECT", "SELECT ?s (isTRIPLE(?s) AS ?it) (SUBJECT(?s) AS ?ss) { ?s :evidence ?e }", SparqlQuerySyntax.Sparql_Star_1_1),
            })
            {
                try { var rs = (SparqlResultSet)proc.ProcessQuery(new SparqlQueryParser(syn).ParseFromString(qp + q)); sbq.Append(" ## " + n + ": " + Rs(rs)); }
                catch (Exception e) { sbq.Append(" ## " + n + ": THROWS " + Short(e)); }
            }
            return sbq.ToString();
        });
    }

    static string TokenName(int type)
    {
        foreach (var f in typeof(Token).GetFields())
            if (f.IsLiteral && f.FieldType == typeof(int) && (int)f.GetRawConstantValue() == type) return f.Name;
        return type.ToString();
    }

    static string Cut2(string s) => s;
}
