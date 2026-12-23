#!/usr/bin/env bash
# Wire probe 1: write RDF 1.2 data through SPARQL Update, read it back in every result format.
# Usage: wire1.sh <base-url> <dataset>
H=${1:-http://127.0.0.1:13030}; DS=${2:-mem}; E=$H/$DS
say() { printf '\n===== %s =====\n' "$*"; }
upd() { curl -s -o /dev/null -w '%{http_code}' -X POST "$E/update" -H 'Content-Type: application/sparql-update' --data-binary "$1"; echo; }
updv() { curl -s -w '\n[%{http_code}]\n' -X POST "$E/update" -H 'Content-Type: application/sparql-update' --data-binary "$1" | grep -v '^\s*$' | head -8; }
q() { curl -s -w '\n[%{http_code} %{content_type}]\n' "$E/query" -H "Accept: $1" --data-urlencode "query=$2"; }

say "clear + INSERT DATA with annotation, named reifier, bare triple term ($DS)"
upd 'DROP ALL'
updv 'PREFIX : <http://ex/>
INSERT DATA { GRAPH <http://ex/g> {
  :a :calls :b {| :evidence "line 42" |} .
  << :a :knows :c ~ :r1 >> :confidence 0.9 .
  :x :says <<( :a :likes :d )>> .
  :a :name "A" .
} }'

say "SELECT * JSON"
q 'application/sparql-results+json' 'SELECT * { GRAPH <http://ex/g> { ?s ?p ?o } } ORDER BY ?p'
say "SELECT * XML"
q 'application/sparql-results+xml' 'SELECT * { GRAPH <http://ex/g> { ?s ?p ?o } } ORDER BY ?p'
say "SELECT triple-term rows only: TSV"
q 'text/tab-separated-values' 'SELECT * { GRAPH <http://ex/g> { ?s ?p ?o FILTER(isTRIPLE(?o)) } }'
say "SELECT triple-term rows only: CSV"
q 'text/csv' 'SELECT * { GRAPH <http://ex/g> { ?s ?p ?o FILTER(isTRIPLE(?o)) } }'
say "SELECT no Accept header (default format)"
curl -s -w '\n[%{http_code} %{content_type}]\n' "$E/query" --data-urlencode 'query=SELECT * { GRAPH <http://ex/g> { ?s ?p ?o FILTER(isTRIPLE(?o)) } }' | head -30
say "SPARQL 1.2 functions + reified-triple pattern + annotation pattern"
q 'application/sparql-results+json' 'PREFIX : <http://ex/> SELECT ?r ?ev (SUBJECT(?t) AS ?ts) (PREDICATE(?t) AS ?tp) (OBJECT(?t) AS ?to) (isTRIPLE(?t) AS ?it) { GRAPH <http://ex/g> { ?r rdf:reifies ?t . OPTIONAL { ?r :evidence ?ev } } } ORDER BY ?tp'
say "pattern: << ?s :knows ?o >> :confidence ?c"
q 'text/tab-separated-values' 'PREFIX : <http://ex/> SELECT * { GRAPH <http://ex/g> { << ?s :knows ?o >> :confidence ?c } }'
say "pattern: ?s :calls ?o {| :evidence ?e |}"
q 'text/tab-separated-values' 'PREFIX : <http://ex/> SELECT * { GRAPH <http://ex/g> { ?s :calls ?o {| :evidence ?e |} } }'
say "pattern: triple term in VALUES / BIND(TRIPLE())"
q 'text/tab-separated-values' 'PREFIX : <http://ex/> SELECT * { BIND(TRIPLE(:a, :calls, :b) AS ?t) GRAPH <http://ex/g> { ?r rdf:reifies ?t } }'
say "is the reified triple asserted? ASK { :a :knows :c } / ASK { :a :calls :b } / ASK { :a :likes :d }"
q 'text/tab-separated-values' 'PREFIX : <http://ex/> SELECT (EXISTS { GRAPH <http://ex/g> { :a :knows :c } } AS ?knows) (EXISTS { GRAPH <http://ex/g> { :a :calls :b } } AS ?calls) (EXISTS { GRAPH <http://ex/g> { :a :likes :d } } AS ?likes) {}'

for A in 'text/turtle' 'application/n-triples' 'application/rdf+xml' 'application/ld+json' 'application/trig' 'application/n-quads' ''; do
  say "CONSTRUCT Accept: ${A:-<none>}"
  if [ -n "$A" ]; then q "$A" 'CONSTRUCT { ?s ?p ?o } WHERE { GRAPH <http://ex/g> { ?s ?p ?o } }'; else curl -s -w '\n[%{http_code} %{content_type}]\n' "$E/query" --data-urlencode 'query=CONSTRUCT { ?s ?p ?o } WHERE { GRAPH <http://ex/g> { ?s ?p ?o } }'; fi
done
say "DESCRIBE <http://ex/a> FROM <http://ex/g> (turtle)"
q 'text/turtle' 'DESCRIBE <http://ex/a> FROM <http://ex/g>'
say "DESCRIBE <http://ex/r1> FROM <http://ex/g> (turtle)"
q 'text/turtle' 'DESCRIBE <http://ex/r1> FROM <http://ex/g>'

for A in 'text/turtle' 'application/n-triples' 'application/rdf+xml' 'application/ld+json' 'text/turtle; version=1.2' 'text/turtle; version=1.1' ''; do
  say "GSP GET graph Accept: ${A:-<none>}"
  if [ -n "$A" ]; then curl -s -w '\n[%{http_code} %{content_type}]\n' -G "$E/data" --data-urlencode 'graph=http://ex/g' -H "Accept: $A"; else curl -s -w '\n[%{http_code} %{content_type}]\n' -G "$E/data" --data-urlencode 'graph=http://ex/g'; fi
done
say "GSP GET whole dataset as TriG / N-Quads"
curl -s -w '\n[%{http_code} %{content_type}]\n' "$E/data" -H 'Accept: application/trig'
curl -s -w '\n[%{http_code} %{content_type}]\n' "$E/data" -H 'Accept: application/n-quads'
