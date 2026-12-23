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

// Throwaway probe (RDF 1.2 research): what Trinity does today when a store holds reifiers and
// triple terms. Run against the Fuseki 6.3.0 probe container:
//   dotnet run -- http://127.0.0.1:13030 trin
// Data is seeded and inspected over raw HTTP so that Trinity is the only thing under test.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using Semiodesk.Trinity;
using Semiodesk.Trinity.Store.Fuseki;

[RdfClass("http://ex/Method")]
public partial class Method : Resource
{
    public Method(Uri uri) : base(uri) { }

    [RdfProperty("http://ex/name")]
    public partial string Name { get; set; }

    [RdfProperty("http://ex/calls")]
    public partial List<Method> Calls { get; set; }

    [RdfProperty("http://ex/label")]
    public partial LocalizedString Label { get; }
}

static class P
{
    static string Host, Dataset;
    static readonly HttpClient Http = new HttpClient();
    const string Pfx = "PREFIX : <http://ex/> PREFIX rdf: <http://www.w3.org/1999/02/22-rdf-syntax-ns#> ";
    static readonly Uri G = new Uri("http://ex/g");

    static void Head(string s) { Console.WriteLine(); Console.WriteLine("===== " + s + " ====="); }
    static string Short(Exception e)
    {
        var s = e.GetType().Name + ": " + e.Message.Replace("\r", "").Replace("\n", " ");
        if (e.InnerException != null) s += " <- " + e.InnerException.GetType().Name + ": " + e.InnerException.Message.Replace("\r", "").Replace("\n", " ");
        return s.Length > 420 ? s.Substring(0, 420) + "…" : s;
    }
    static void Try(string label, Func<string> f)
    {
        try { Console.WriteLine("  " + label + " -> " + f()); }
        catch (Exception e) { Console.WriteLine("  " + label + " -> THROWS " + Short(e)); }
    }

    // --- raw HTTP, bypassing Trinity -------------------------------------------------------
    static void RawUpdate(string update)
    {
        var r = Http.PostAsync($"{Host}/{Dataset}/update", new StringContent(update, Encoding.UTF8, "application/sparql-update")).Result;
        if (!r.IsSuccessStatusCode) throw new Exception("raw update failed: " + (int)r.StatusCode + " " + r.Content.ReadAsStringAsync().Result);
    }
    static string RawDump(string graph)
    {
        var req = new HttpRequestMessage(HttpMethod.Get, $"{Host}/{Dataset}/data?graph={Uri.EscapeDataString(graph)}");
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/n-triples"));
        var r = Http.SendAsync(req).Result;
        if ((int)r.StatusCode == 404) return "    (no such graph)";
        var lines = r.Content.ReadAsStringAsync().Result.Split('\n').Where(l => l.Trim().Length > 0)
            .Select(l => l.Replace("http://www.w3.org/1999/02/22-rdf-syntax-ns#", "rdf:").Replace("http://ex/", ":").Replace("http://www.w3.org/2001/XMLSchema#", "xsd:"))
            .Select(l => System.Text.RegularExpressions.Regex.Replace(l, "_:B[0-9a-fX]+", "_:b"))
            .OrderBy(l => l, StringComparer.Ordinal);
        return string.Join("\n", lines.Select(l => "    " + l));
    }
    static void Seed()
    {
        RawUpdate("DROP ALL");
        RawUpdate(Pfx + @"INSERT DATA { GRAPH <http://ex/g> {
            :a a :Method ; :name 'A' .
            :b a :Method ; :name 'B' .
            :a :calls :b {| :evidence 'line 42' |} .
            :a :calls :b ~ :r1 {| :evidence 'named' |} .
            :x :says <<( :a :calls :b )>> ; :name 'X' .
            :a :note <<( :a :name 'A' )>> .
        } }");
    }

    static string Val(object v)
    {
        if (v == null) return "null";
        return v.GetType().Name + "(" + v.ToString().Replace("http://ex/", ":").Replace("http://www.w3.org/1999/02/22-rdf-syntax-ns#", "rdf:") + ")";
    }
    static string Values(IResource r) => string.Join(" ; ", r.ListValues().Select(t => t.Item1.Uri.OriginalString.Replace("http://ex/", ":").Replace("http://www.w3.org/1999/02/22-rdf-syntax-ns#", "rdf:") + " = " + Val(t.Item2)).OrderBy(x => x, StringComparer.Ordinal));
    static Uri U(string local) => new Uri("http://ex/" + local);

    static void Main(string[] args)
    {
        Host = args.Length > 0 ? args[0] : "http://127.0.0.1:13030";
        Dataset = args.Length > 1 ? args[1] : "trin";
        Http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.ASCII.GetBytes("admin:test")));
        var mk = Http.PostAsync($"{Host}/$/datasets", new FormUrlEncodedContent(new[] { new KeyValuePair<string, string>("dbType", "mem"), new KeyValuePair<string, string>("dbName", Dataset) })).Result;
        Console.WriteLine("dataset '" + Dataset + "': " + (int)mk.StatusCode + " (409 = already there)");

        StoreFactory.LoadProvider<FusekiStoreProvider>();
        MappingDiscovery.RegisterAssembly(typeof(Method).Assembly);
        var store = StoreFactory.CreateStore($"provider=fuseki;host={Host};uid=admin;pw=test;dataset={Dataset}");
        var sent = new List<string>();
        store.Log = s => sent.Add(s);
        string LastSent() => sent.Count == 0 ? "(nothing sent)" : sent[sent.Count - 1].Replace("\r", "").Replace("\n", " ").Replace("http://ex/", ":").Trim();
        var model = store.GetModel(G);

        // =====================================================================================
        Head("0. seed (raw HTTP)");
        Seed();
        Console.WriteLine(RawDump("http://ex/g"));

        Head("1. mapped and unmapped reads of resources that have reifiers / triple-term values");
        Try("GetResource<Method>(:a)", () => { var a = model.GetResource<Method>(U("a")); return "Name=" + a.Name + ", Calls=" + a.Calls.Count + " || ListValues: " + Values(a); });
        Try("GetResource(:x)  [has :says <<( )>>]", () => Values(model.GetResource(U("x"))));
        Try("GetResource(:r1) [a reifier]", () => Values(model.GetResource(U("r1"))));
        Try("ContainsResource(:r1)", () => model.ContainsResource(U("r1")).ToString());
        Try("GetResources<Method>()", () => string.Join(", ", model.GetResources<Method>().Select(m => m.Uri.OriginalString.Replace("http://ex/", ":") + "[" + m.GetType().Name + "]").OrderBy(x => x)));
        Try("AsQueryable<Method>().Where(Name == \"A\")", () => string.Join(", ", model.AsQueryable<Method>().Where(m => m.Name == "A").ToList().Select(m => m.Uri.OriginalString + " Calls=" + m.Calls.Count)));
        Try("GetResources(SELECT ?s ?p ?o) -> every resource and its values", () => "\n" + string.Join("\n", model.GetResources(new SparqlQuery("SELECT ?s ?p ?o WHERE { ?s ?p ?o . }")).Select(r => "      " + r.Uri.OriginalString.Replace("http://ex/", ":") + " : " + Values(r)).OrderBy(x => x)));
        Try("GetBindings(SELECT ?s ?p ?o) -> CLR type of each ?o", () => "\n" + string.Join("\n", model.GetBindings(new SparqlQuery("SELECT ?s ?p ?o WHERE { ?s ?p ?o . }")).Select(b => "      " + Val(b["s"]) + " " + Val(b["p"]) + " " + (b.ContainsKey("o") ? Val(b["o"]) : "<absent>")).OrderBy(x => x)));
        Try("GetResources(DESCRIBE :x)", () => string.Join(" || ", model.GetResources(new SparqlQuery("DESCRIBE <http://ex/x>")).Select(r => r.Uri.OriginalString + " : " + Values(r))));
        Try("GetResources(CONSTRUCT whole graph)", () => "\n" + string.Join("\n", model.GetResources(new SparqlQuery("CONSTRUCT { ?s ?p ?o } WHERE { ?s ?p ?o }")).Select(r => "      " + r.Uri.OriginalString.Replace("http://ex/", ":") + " : " + Values(r)).OrderBy(x => x)));
        Try("ExecuteQuery(ASK { ?r rdf:reifies ?t }) [plain 1.1 syntax]", () => model.ExecuteQuery(new SparqlQuery("ASK { ?r <http://www.w3.org/1999/02/22-rdf-syntax-ns#reifies> ?t }")).GetAnwser().ToString());


        Head("1c. read and write paths added since the first run (ADR-0056 to ADR-0059)");
        Try("GetBindings(exactTerms: true)", () => "\n" + string.Join("\n", model.ExecuteQuery(new SparqlQuery("SELECT ?s ?p ?o WHERE { ?s ?p ?o . }")).GetBindings(true).Select(b => "      " + Val(b["s"]) + " " + Val(b["p"]) + " " + (b.ContainsKey("o") ? Val(b["o"]) : "<absent>")).OrderBy(x => x)));
        Try("GetStatements() over SELECT ?s ?p ?o", () => model.ExecuteQuery(new SparqlQuery("SELECT ?s ?p ?o WHERE { ?s ?p ?o . }")).GetStatements().Count() + " statement(s)");
        Try("GetStatements() over CONSTRUCT", () => model.ExecuteQuery(new SparqlQuery("CONSTRUCT { ?s ?p ?o } WHERE { ?s ?p ?o }")).GetStatements().Count() + " statement(s)");
        Try("GetResource(:r1).Write(Turtle)   [a reifier as a document]", () => { using var ms = new MemoryStream(); model.GetResource(U("r1")).Write(ms, RdfSerializationFormat.Turtle); return Encoding.UTF8.GetString(ms.ToArray()).Replace("\n", " ⏎ "); });
        Try("result of SELECT ?s ?p ?o .Write(NTriples)", () => { using var ms = new MemoryStream(); model.ExecuteQuery(new SparqlQuery("SELECT ?s ?p ?o WHERE { ?s ?p ?o . }")).Write(ms, RdfSerializationFormat.NTriples); return Encoding.UTF8.GetString(ms.ToArray()).Replace("\n", " ⏎ "); });

        Head("1b. the pilot's shape: annotated edges, but no mapped resource has a triple term as a direct value");
        RawUpdate("DROP ALL");
        RawUpdate(Pfx + "INSERT DATA { GRAPH <http://ex/g> { :a a :Method ; :name 'A' . :b a :Method ; :name 'B' . :a :calls :b {| :evidence 'line 42' |} . :a :calls :b ~ :r1 {| :evidence 'named' |} . } }");
        Try("GetResource<Method>(:a)", () => { var a = model.GetResource<Method>(U("a")); return "Name=" + a.Name + ", Calls=" + a.Calls.Count + " || " + Values(a); });
        Try("GetResources<Method>()", () => string.Join(", ", model.GetResources<Method>().Select(m => m.Uri.OriginalString.Replace("http://ex/", ":") + " Calls=" + m.Calls.Count).OrderBy(x => x)));
        Try("AsQueryable<Method>().Where(m => m.Calls.Any(c => c.Name == \"B\"))", () => string.Join(", ", model.AsQueryable<Method>().Where(m => m.Calls.Any(c => c.Name == "B")).ToList().Select(m => m.Uri.OriginalString)));
        Try("a.Name = \"A2\"; a.Commit()", () => { var a = model.GetResource<Method>(U("a")); a.Name = "A2"; sent.Clear(); a.Commit(); return "ok\n        sent: " + LastSent(); });
        Try("GetResource<Resource>(:r1) [reifier, DESCRIBE path]", () => Values(model.GetResource<Resource>(U("r1"))));
        Try("GetResource(:r1) [reifier, SELECT path] + HasUnsavedChanges", () => { var r = model.GetResource(U("r1")) as Resource; return Values(r) + " ; HasUnsavedChanges=" + r.HasUnsavedChanges(); });
        Try("a.Calls.Remove(b); a.Commit()", () => { var a = model.GetResource<Method>(U("a")); a.Calls.Remove(a.Calls.First()); sent.Clear(); a.Commit(); return "ok\n        sent: " + LastSent(); });
        Try("GetResources(SELECT ?s ?p ?o) after the edge is gone", () => "\n" + string.Join("\n", model.GetResources(new SparqlQuery("SELECT ?s ?p ?o WHERE { ?s ?p ?o . }")).Select(r => "      " + r.Uri.OriginalString.Replace("http://ex/", ":") + " : " + Values(r)).OrderBy(x => x)));
        Console.WriteLine(RawDump("http://ex/g"));
        Try("a resource with no snapshot written whole: new Resource(:r1){IsNew=false}; UpdateResource", () => { var r = new Resource(U("r1")); r.IsNew = false; r.AddProperty(new Property(U("evidence")), "replaced"); sent.Clear(); model.UpdateResource(r); return "ok\n        sent: " + LastSent(); });
        Console.WriteLine(RawDump("http://ex/g"));

        Head("2. caller-written SPARQL 1.2 syntax through Trinity's query and update classes");
        foreach (var (n, q) in new[]
        {
            ("triple term   ?r rdf:reifies <<( :a :calls :b )>>", "SELECT ?r WHERE { ?r <http://www.w3.org/1999/02/22-rdf-syntax-ns#reifies> <<( <http://ex/a> <http://ex/calls> <http://ex/b> )>> }"),
            ("reified triple << :a :calls :b >> :evidence ?e", "SELECT ?e WHERE { << <http://ex/a> <http://ex/calls> <http://ex/b> >> <http://ex/evidence> ?e }"),
            ("annotation    :a :calls ?o {| :evidence ?e |}", "SELECT ?o ?e WHERE { <http://ex/a> <http://ex/calls> ?o {| <http://ex/evidence> ?e |} }"),
            ("reifier name  :a :calls ?o ~ ?r", "SELECT ?o ?r WHERE { <http://ex/a> <http://ex/calls> ?o ~ ?r }"),
            ("functions     isTRIPLE(?o), SUBJECT(?o)", "SELECT ?s (SUBJECT(?o) AS ?ts) WHERE { ?s ?p ?o FILTER(isTRIPLE(?o)) }"),
            ("explicit      ?r rdf:reifies ?t ; :evidence ?e   [1.1 syntax]", "SELECT ?r ?e ?t WHERE { ?r <http://www.w3.org/1999/02/22-rdf-syntax-ns#reifies> ?t ; <http://ex/evidence> ?e }"),
        })
            Try(n, () => { sent.Clear(); var rows = model.GetBindings(new SparqlQuery(q)).ToList(); return rows.Count + " row(s): " + string.Join(" | ", rows.Select(b => string.Join(",", b.Select(kv => kv.Key + "=" + Val(kv.Value))))) + "\n        sent: " + LastSent(); });
        foreach (var (n, u) in new[]
        {
            ("INSERT DATA annotation", "INSERT DATA { GRAPH <http://ex/g2> { <http://ex/c> <http://ex/calls> <http://ex/d> {| <http://ex/evidence> 'u' |} } }"),
            ("INSERT DATA triple term", "INSERT DATA { GRAPH <http://ex/g3> { <http://ex/r> <http://www.w3.org/1999/02/22-rdf-syntax-ns#reifies> <<( <http://ex/c> <http://ex/calls> <http://ex/d> )>> } }"),
            ("INSERT DATA reified triple << >>", "INSERT DATA { GRAPH <http://ex/g4> { << <http://ex/c> <http://ex/calls> <http://ex/d> >> <http://ex/evidence> 'u' } }"),
        })
        {
            Try(n, () => { sent.Clear(); model.ExecuteUpdate(new SparqlUpdate(u)); return "ok\n        sent: " + LastSent(); });
        }
        foreach (var g in new[] { "g2", "g3", "g4" }) Console.WriteLine("   graph :" + g + "\n" + RawDump("http://ex/" + g));
        Try("Bind a triple term? new SparqlQuery(\"… ?r rdf:reifies @t\").Bind(\"@t\", <string>)", () => { var q = new SparqlQuery("SELECT ?r WHERE { ?r <http://www.w3.org/1999/02/22-rdf-syntax-ns#reifies> @t }"); q.Bind("@t", "<<( <http://ex/a> <http://ex/calls> <http://ex/b> )>>"); return "binds as: " + q.ToString().Replace("\n", " "); });

        Head("3. writes to resources that have reifiers / triple-term values");
        Seed();
        Try("a.Name = \"A2\"; a.Commit()", () => { var a = model.GetResource<Method>(U("a")); a.Name = "A2"; sent.Clear(); a.Commit(); return "ok\n        sent: " + LastSent(); });
        Console.WriteLine(RawDump("http://ex/g"));
        Seed();
        Try("x = GetResource(:x); x.AddProperty(:tag, \"t\"); x.Commit()   [:x has a triple-term value]", () => { var x = model.GetResource(U("x")); x.AddProperty(new Property(U("tag")), "t"); sent.Clear(); x.Commit(); return "ok\n        sent: " + LastSent(); });
        Try("r1 = GetResource(:r1); r1.AddProperty(:reviewed, true); r1.Commit()   [reifier]", () => { var r = model.GetResource(U("r1")); r.AddProperty(new Property(U("reviewed")), true); sent.Clear(); r.Commit(); return "ok\n        sent: " + LastSent(); });
        Console.WriteLine(RawDump("http://ex/g"));
        Seed();
        Try("a.Calls.Remove(b); a.Commit()   [remove the annotated edge]", () => { var a = model.GetResource<Method>(U("a")); var b = a.Calls.First(); a.Calls.Remove(b); sent.Clear(); a.Commit(); return "ok\n        sent: " + LastSent(); });
        Console.WriteLine(RawDump("http://ex/g"));
        Seed();
        Try("model.DeleteResource(:b)   [object of the annotated edge]", () => { sent.Clear(); model.DeleteResource(U("b")); return "ok\n        sent: " + string.Join(" ;; ", sent.Select(s => s.Replace("\n", " ").Replace("http://ex/", ":").Trim())); });
        Console.WriteLine(RawDump("http://ex/g"));
        Seed();
        Try("model.DeleteResource(:r1)   [the reifier itself]", () => { model.DeleteResource(U("r1")); return "ok"; });
        Console.WriteLine(RawDump("http://ex/g"));
        Seed();
        Try("detached copy of :x written with UpdateResource (whole-resource path)", () =>
        {
            var x = model.GetResource(U("x")) as Resource; x.IsSynchronized = false;
            sent.Clear(); model.UpdateResource(x); return "ok\n        sent: " + LastSent();
        });
        Console.WriteLine(RawDump("http://ex/g"));

        Head("4. import (store.Read) and export (model.Write)");
        Seed();
        foreach (var (n, body, fmt) in new[]
        {
            ("Turtle 1.2 annotation  :c :calls :d {| :evidence \"i\" |}", "@prefix : <http://ex/> . :c :calls :d {| :evidence \"i\" |} .", RdfSerializationFormat.Turtle),
            ("Turtle 1.2 triple term :r rdf:reifies <<( :c :calls :d )>>", "@prefix : <http://ex/> . @prefix rdf: <http://www.w3.org/1999/02/22-rdf-syntax-ns#> . :r rdf:reifies <<( :c :calls :d )>> .", RdfSerializationFormat.Turtle),
            ("Turtle 1.2 reified     << :c :calls :d >> :evidence \"i\"", "@prefix : <http://ex/> . << :c :calls :d >> :evidence \"i\" .", RdfSerializationFormat.Turtle),
            ("Turtle 1.2 reified obj :y :says << :c :calls :d >>", "@prefix : <http://ex/> . :y :says << :c :calls :d >> .", RdfSerializationFormat.Turtle),
            ("Turtle 1.2 VERSION     VERSION \"1.2\" …plain triples", "VERSION \"1.2\"\n@prefix : <http://ex/> . :c :calls :d .", RdfSerializationFormat.Turtle),
            ("N-Triples 1.2 triple term", "<http://ex/r> <http://www.w3.org/1999/02/22-rdf-syntax-ns#reifies> <<( <http://ex/c> <http://ex/calls> <http://ex/d> )>> .", RdfSerializationFormat.NTriples),
            ("TriG 1.2 annotation", "@prefix : <http://ex/> . <http://ex/imp> { :c :calls :d {| :evidence \"i\" |} . }", RdfSerializationFormat.Trig),
            ("Turtle 1.2 base direction :c :label \"x\"@en--ltr", "@prefix : <http://ex/> . :c :label \"x\"@en--ltr .", RdfSerializationFormat.Turtle),
        })
        {
            RawUpdate("DROP SILENT GRAPH <http://ex/imp>");
            Try("Read: " + n, () => { store.Read(body, new Uri("http://ex/imp"), fmt, false); return "ok, store now holds:\n" + RawDump("http://ex/imp"); });
        }

        foreach (var (n, body) in new[]
        {
            ("annotation   :c :calls :d {| :evidence \"i\" |}", "@prefix : <http://ex/> . :c :calls :d {| :evidence \"i\" |} ."),
            ("reified obj  :y :says << :c :calls :d >>", "@prefix : <http://ex/> . :y :says << :c :calls :d >> ."),
            ("ONE annotation block, TWO facts  :c :calls :d {| :evidence \"i\" ; :confidence 0.9 |}", "@prefix : <http://ex/> . :c :calls :d {| :evidence \"i\" ; :confidence 0.9 |} ."),
        })
        {
            RawUpdate("DROP SILENT GRAPH <http://ex/imp>");
            Try("Read(update: true): " + n, () => { sent.Clear(); store.Read(body, new Uri("http://ex/imp"), RdfSerializationFormat.Turtle, true); return "ok, store now holds:\n" + RawDump("http://ex/imp"); });
        }
        foreach (RdfSerializationFormat fmt in new[] { RdfSerializationFormat.Turtle, RdfSerializationFormat.NTriples, RdfSerializationFormat.RdfXml, RdfSerializationFormat.Trig, RdfSerializationFormat.JsonLd, RdfSerializationFormat.N3, RdfSerializationFormat.NQuads })
            Try("Write graph :g as " + fmt, () => { using var ms = new MemoryStream(); model.Write(ms, fmt, null, null, true); var text = Encoding.UTF8.GetString(ms.ToArray()); var body = string.Join(" ⏎ ", text.Replace("\r", "").Split('\n').Where(l => l.Trim().Length > 0 && !l.StartsWith("@prefix") && !l.StartsWith("@base"))); return body.Length > 900 ? body.Substring(0, 900) + "…" : body; });

        Head("5. base-direction literals on a mapped resource");
        RawUpdate("DROP ALL");
        RawUpdate(Pfx + "INSERT DATA { GRAPH <http://ex/g> { :a a :Method ; :name 'A' ; :label 'plain'@de , 'directed'@en--ltr } }");
        Try("GetResource<Method>(:a)", () => { var a = model.GetResource<Method>(U("a")); return "Label languages: " + string.Join(",", a.Label.Languages) + " || " + Values(a); });
        Try("a.Name = \"A2\"; a.Commit()", () => { var a = model.GetResource<Method>(U("a")); a.Name = "A2"; a.Commit(); return "ok"; });
        Try("GetBindings(SELECT ?o { :a :label ?o })", () => string.Join(" | ", model.GetBindings(new SparqlQuery("SELECT ?o WHERE { <http://ex/a> <http://ex/label> ?o }")).Select(b => Val(b["o"]))));
        Try("AsQueryable<Method>().Where(Label[\"en\"] == \"directed\")", () => model.AsQueryable<Method>().Where(m => m.Label["en"] == "directed").ToList().Count + " row(s)");
        Console.WriteLine(RawDump("http://ex/g"));

        // =====================================================================================
        foreach (var materialized in new[] { false, true })
        {
            Head("6. layered model (" + (materialized ? "materialized" : "rewritten overlay") + "): staging a change that removes an annotated edge");
            RawUpdate("DROP ALL");
            RawUpdate(Pfx + @"INSERT DATA { GRAPH <http://ex/base> {
                :a a :Method ; :name 'A' . :b a :Method ; :name 'B' . :c a :Method ; :name 'C' .
                :a :calls :b {| :evidence 'line 42' |} .
                :a :calls :c ~ :r2 {| :evidence 'line 50' |} .
            } }");
            ILayeredModel view = null;
            Try("CreateLayeredModel", () => { view = store.CreateLayeredModel(new Uri("http://ex/base"), new Uri("http://ex/add"), new Uri("http://ex/rem"), materialized ? new Uri("http://ex/mat") : null); if (materialized) view.Refresh(); return "ok"; });
            if (view == null) continue;
            if (materialized) Console.WriteLine("   materialized graph after Refresh():\n" + RawDump("http://ex/mat"));
            Try("view.GetResource<Method>(:a)", () => { var a = view.GetResource<Method>(U("a")); return "Calls=" + a.Calls.Count + " || " + Values(a); });
            Try("view.GetResource(:r2) [reifier]", () => Values(view.GetResource(U("r2"))));
            Try("view.GetBindings(?r rdf:reifies ?t ; :evidence ?e)  [1.1 syntax]", () => { var rows = view.GetBindings(new SparqlQuery("SELECT ?r ?t ?e WHERE { ?r <http://www.w3.org/1999/02/22-rdf-syntax-ns#reifies> ?t . ?r <http://ex/evidence> ?e . }")).ToList(); return rows.Count + " row(s): " + string.Join(" | ", rows.Select(b => string.Join(",", b.Select(kv => kv.Key + "=" + Val(kv.Value))))); });
            Try("view.GetBindings(<< :a :calls ?o >> :evidence ?e)  [1.2 syntax]", () => view.GetBindings(new SparqlQuery("SELECT ?o ?e WHERE { << <http://ex/a> <http://ex/calls> ?o >> <http://ex/evidence> ?e }")).Count() + " row(s)");
            Try("view.GetBindings(… FILTER(isTRIPLE(?o)))  [function only, no 1.2 punctuation]", () => view.GetBindings(new SparqlQuery("SELECT ?s WHERE { ?s ?p ?o . FILTER(isTRIPLE(?o)) }")).Count() + " row(s)");
            Try("view.GetBindings(SELECT ?s ?p ?o) -> rows whose ?o is a triple term", () => { var rows = view.GetBindings(new SparqlQuery("SELECT ?s ?p ?o WHERE { ?s ?p ?o . }")).ToList(); return rows.Count + " row(s), " + rows.Count(b => b.ContainsKey("o") && b["o"] == null) + " with o = null, " + rows.Count(b => !b.ContainsKey("o")) + " with o absent"; });
            Try("view.AsQueryable<Method>().Where(m => m.Calls.Any())", () => string.Join(",", view.AsQueryable<Method>().Where(m => m.Calls.Any()).ToList().Select(m => m.Uri.OriginalString.Replace("http://ex/", ":"))));
            Try("stage: a.Calls.Remove(:b); a.Commit() through the view", () => { var a = view.GetResource<Method>(U("a")); var b = a.Calls.First(m => m.Uri.OriginalString.EndsWith("/b")); a.Calls.Remove(b); a.Commit(); return "ok"; });
            Try("stage: r2.AddProperty(:reviewed, true); r2.Commit() through the view", () => { var r = view.GetResource(U("r2")); r.AddProperty(new Property(U("reviewed")), true); r.Commit(); return "ok"; });
            Try("stage: view.DeleteResource(:c)", () => { view.DeleteResource(U("c")); return "ok"; });
            Console.WriteLine("   additions:\n" + RawDump("http://ex/add"));
            Console.WriteLine("   removals:\n" + RawDump("http://ex/rem"));
            if (materialized) Console.WriteLine("   materialized (kept in step by staging):\n" + RawDump("http://ex/mat"));
            Try("effective view: reifiers still visible?", () => { var rows = view.GetBindings(new SparqlQuery("SELECT ?r ?t ?e WHERE { ?r <http://www.w3.org/1999/02/22-rdf-syntax-ns#reifies> ?t . ?r <http://ex/evidence> ?e . }")).ToList(); return rows.Count + " row(s): " + string.Join(" | ", rows.Select(b => string.Join(",", b.Select(kv => kv.Key + "=" + Val(kv.Value))))); });
            Try("effective view: a.Calls", () => string.Join(",", view.GetResource<Method>(U("a")).Calls.Select(m => m.Uri.OriginalString.Replace("http://ex/", ":"))));
            Try("view.Accept()", () => { view.Accept(); return "ok"; });
            Console.WriteLine("   baseline after Accept():\n" + RawDump("http://ex/base"));
            Console.WriteLine("   additions after Accept():\n" + RawDump("http://ex/add"));
            Console.WriteLine("   removals after Accept():\n" + RawDump("http://ex/rem"));
            if (materialized) Console.WriteLine("   materialized after Accept():\n" + RawDump("http://ex/mat"));
        }

        Head("7. layered model: Discard() after staging on reifier data");
        RawUpdate("DROP ALL");
        RawUpdate(Pfx + "INSERT DATA { GRAPH <http://ex/base> { :a a :Method ; :name 'A' . :b a :Method ; :name 'B' . :a :calls :b ~ :r1 {| :evidence 'line 42' |} . } }");
        var before = RawDump("http://ex/base");
        Try("stage + Discard()", () =>
        {
            var view = store.CreateLayeredModel(new Uri("http://ex/base"), new Uri("http://ex/add"), new Uri("http://ex/rem"), new Uri("http://ex/mat")); view.Refresh();
            var r = view.GetResource(U("r1")); r.AddProperty(new Property(U("reviewed")), true); r.Commit(); view.DeleteResource(U("b"));
            view.Discard();
            return "baseline unchanged: " + (before == RawDump("http://ex/base")) + "; materialized == baseline: " + (RawDump("http://ex/mat") == before) + "; additions/removals empty: " + (RawDump("http://ex/add").Contains("no such") || RawDump("http://ex/add").Trim().Length == 0) + "/" + (RawDump("http://ex/rem").Contains("no such") || RawDump("http://ex/rem").Trim().Length == 0);
        });

        Head("9. a blank-node reifier (what the annotation syntax creates when no name is given) edited through Trinity");
        RawUpdate("DROP ALL");
        RawUpdate(Pfx + "INSERT DATA { GRAPH <http://ex/g> { :a a :Method ; :name 'A' . :b a :Method ; :name 'B' . :a :calls :b {| :evidence 'line 42' |} . } }");
        Try("r = the blank reifier from GetResources(SELECT ?s ?p ?o); r.AddProperty(:reviewed, true); r.Commit()", () =>
        {
            var r = model.GetResources(new SparqlQuery("SELECT ?s ?p ?o WHERE { ?s ?p ?o . }")).First(x => x.Uri.OriginalString.StartsWith("_:"));
            r.AddProperty(new Property(U("reviewed")), true); sent.Clear(); r.Commit();
            return "ok, Uri=" + r.Uri.OriginalString + "\n        sent: " + LastSent();
        });
        Try("r.RemoveProperty(:evidence, \"line 42\"); r.Commit()", () =>
        {
            var r = model.GetResources(new SparqlQuery("SELECT ?s ?p ?o WHERE { ?s ?p ?o . }")).First(x => x.Uri.OriginalString.StartsWith("_:") && x.ListValues().Any(v => v.Item1.Uri.OriginalString.EndsWith("/evidence")));
            r.RemoveProperty(new Property(U("evidence")), "line 42"); sent.Clear(); r.Commit();
            return "ok\n        sent: " + LastSent();
        });
        Console.WriteLine(RawDump("http://ex/g"));

        Head("8. the in-memory store (dotNetRDF 3.5.2 holds the community-group model)");
        var mem = StoreFactory.CreateStore("provider=dotnetrdf");
        var mg = new Uri("http://ex/g");
        var mm = mem.GetModel(mg);
        Try("Read Turtle  :a :calls :b {| :evidence \"line 42\" |}  (+ types, names)", () => { mem.Read("@prefix : <http://ex/> . :a a :Method ; :name \"A\" . :b a :Method ; :name \"B\" . :a :calls :b {| :evidence \"line 42\" |} . :x :says << :a :calls :b >> ; :name \"X\" .", mg, RdfSerializationFormat.Turtle, false); return "ok"; });
        Try("Read Turtle 1.2  :r rdf:reifies <<( :a :calls :b )>>", () => { mem.Read("@prefix : <http://ex/> . :r <http://www.w3.org/1999/02/22-rdf-syntax-ns#reifies> <<( :a :calls :b )>> .", new Uri("http://ex/g12"), RdfSerializationFormat.Turtle, false); return "ok"; });
        Try("GetBindings(SELECT ?s ?p ?o)", () => "\n" + string.Join("\n", mm.GetBindings(new SparqlQuery("SELECT ?s ?p ?o WHERE { ?s ?p ?o . }")).Select(b => "      " + (b.ContainsKey("s") ? Val(b["s"]) : "<absent>") + " " + Val(b["p"]) + " " + (b.ContainsKey("o") ? Val(b["o"]) : "<absent>")).OrderBy(x => x)));
        Try("GetResources(SELECT ?s ?p ?o)", () => "\n" + string.Join("\n", mm.GetResources(new SparqlQuery("SELECT ?s ?p ?o WHERE { ?s ?p ?o . }")).Select(r => "      " + r.Uri.OriginalString.Replace("http://ex/", ":") + " : " + Values(r)).OrderBy(x => x)));
        Try("GetResource<Method>(:a)", () => { var a = mm.GetResource<Method>(U("a")); return "Calls=" + a.Calls.Count + " || " + Values(a); });
        Try("GetResource(:x)", () => Values(mm.GetResource(U("x"))));
        Try("a.Name = \"A2\"; a.Commit(); then raw triple count of the graph", () => { var a = mm.GetResource<Method>(U("a")); a.Name = "A2"; a.Commit(); return "ok; SELECT COUNT = " + mm.GetBindings(new SparqlQuery("SELECT (COUNT(*) AS ?n) WHERE { ?s ?p ?o . }")).First()["n"]; });
        Try("DeleteResource(:b); then what is left", () => { mm.DeleteResource(U("b")); return "\n" + string.Join("\n", mm.GetBindings(new SparqlQuery("SELECT ?s ?p ?o WHERE { ?s ?p ?o . }")).Select(b => "      " + (b.ContainsKey("s") ? Val(b["s"]) : "<absent>") + " " + Val(b["p"]) + " " + (b.ContainsKey("o") ? Val(b["o"]) : "<absent>")).OrderBy(x => x)); });
        foreach (RdfSerializationFormat fmt in new[] { RdfSerializationFormat.Turtle, RdfSerializationFormat.NTriples, RdfSerializationFormat.RdfXml, RdfSerializationFormat.Trig, RdfSerializationFormat.JsonLd })
            Try("Write as " + fmt, () => { using var ms = new MemoryStream(); mm.Write(ms, fmt, null, null, true); var text = Encoding.UTF8.GetString(ms.ToArray()); var body = string.Join(" ⏎ ", text.Replace("\r", "").Split('\n').Where(l => l.Trim().Length > 0 && !l.StartsWith("@prefix") && !l.StartsWith("@base"))); return body.Length > 700 ? body.Substring(0, 700) + "…" : body; });
        Try("query  << ?s :calls ?o >> :evidence ?e", () => mm.GetBindings(new SparqlQuery("SELECT ?e WHERE { << ?s <http://ex/calls> ?o >> <http://ex/evidence> ?e }")).Count() + " row(s)");
        Try("query  FILTER(isTRIPLE(?s))", () => mm.GetBindings(new SparqlQuery("SELECT ?s WHERE { ?s ?p ?o FILTER(isTRIPLE(?s)) }")).Count() + " row(s)");
    }
}
