// Sends every W3C SPARQL 1.2 triple-term test to two servers twice: as published, and as Trinity's
// preprocessor writes it back. The two must be accepted or rejected alike and give the same answer.
//
//   dotnet run -- <rdf-tests>/sparql/sparql12 <Fuseki dataset URL> <Oxigraph URL>
//
// Each file is sent as it is and with the spaces around the punctuation removed. Comments are removed first:
// the preprocessor writes a query back on one line, where a comment hides the rest (issue #99).

using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using Semiodesk.Trinity;

var http = new HttpClient();

(string Name, string Query, string Update, string Data)[] servers =
{
    ("Fuseki", args[1] + "/query", args[1] + "/update", args[1] + "/data?default"),
    ("Oxigraph", args[2] + "/query", args[2] + "/update", args[2] + "/store?default"),
};

(int Status, string Body) Post(string url, string body, string type)
{
    var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = new StringContent(body, new UTF8Encoding(false), type) };
    request.Headers.TryAddWithoutValidation("Accept", "application/sparql-results+json, application/n-triples;q=0.9, */*;q=0.1");

    using var response = http.Send(request);

    return ((int)response.StatusCode, new StreamReader(response.Content.ReadAsStream()).ReadToEnd());
}

// Rows come in any order and blank nodes under any label, so an answer is compared as the bag of its characters.
string Normalize(string answer)
{
    answer = Regex.Replace(answer, "\"type\"\\s*:\\s*\"bnode\"\\s*,\\s*\"value\"\\s*:\\s*\"[^\"]*\"", "BLANK");
    answer = Regex.Replace(answer, "_:[A-Za-z0-9]+", "BLANK");

    return new string(answer.Where(c => !char.IsWhiteSpace(c)).OrderBy(c => c).ToArray());
}

string RemoveComments(string text) => Regex.Replace(text, @"(^|\s)#.*$", "$1", RegexOptions.Multiline);

string RemoveSpaces(string text) => Regex.Replace(text, @"\s*(<<\(|\)>>|<<|>>|\{\||\|\}|~)\s*", "$1");

string Rewrite(string text, bool update) => update ? new SparqlUpdate(text).ToString() : new SparqlQuery(text).ToString();

foreach (var server in servers)
{
    foreach (string file in Directory.GetFiles(Path.Combine(args[0], "eval-triple-terms"), "data*.ttl"))
    {
        Post(server.Data, File.ReadAllText(file), "text/turtle");
    }
}

foreach (string folder in new[] { "syntax-triple-terms-positive", "syntax-triple-terms-negative", "eval-triple-terms" })
{
    foreach (bool tight in new[] { false, true })
    {
        var counts = new SortedDictionary<string, int>();

        void Count(string what) => counts[what] = counts.GetValueOrDefault(what) + 1;

        foreach (string file in Directory.GetFiles(Path.Combine(args[0], folder)).Where(f => f.EndsWith(".rq") || f.EndsWith(".ru")).Order())
        {
            bool update = file.EndsWith(".ru");
            string original = RemoveComments(File.ReadAllText(file));
            string rewritten;

            if (tight) original = RemoveSpaces(original);

            try
            {
                rewritten = Rewrite(original, update);

                if (Rewrite(rewritten, update) != rewritten) Count("NOT A FIXED POINT " + Path.GetFileName(file));
            }
            catch (Exception ex)
            {
                Count("refused by Trinity: " + Path.GetFileName(file) + ", " + ex.Message.Split('\n')[0]);

                continue;
            }

            foreach (var server in servers)
            {
                string url = update ? server.Update : server.Query;
                string type = update ? "application/sparql-update" : "application/sparql-query";

                var expected = Post(url, original, type);
                var actual = Post(url, rewritten, type);

                bool accepted = expected.Status / 100 == 2;
                bool same = expected.Status == actual.Status && (!accepted || Normalize(expected.Body) == Normalize(actual.Body));

                Count(server.Name + (same ? accepted ? ": both accepted, same answer" : ": both rejected" : ": DIFFERENT " + Path.GetFileName(file)));
            }
        }

        Console.WriteLine($"== {folder}{(tight ? ", without spaces" : "")}");

        foreach (var count in counts) Console.WriteLine($"  {count.Value,4}  {count.Key}");
    }
}
