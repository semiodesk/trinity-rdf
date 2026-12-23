#!/usr/bin/env bash
# What Oxigraph writes for triple terms, reifiers and base direction, per format, and what its Graph
# Store endpoint accepts. Closes "Oxigraph's graph serializations" in doc/rdf-1.2-support.md §8.
#   ./oxigraph-wire.sh http://127.0.0.1:17878
B=${1:-http://127.0.0.1:17878}; G=http://ex/ow
say() { printf '\n===== %s =====\n' "$*"; }
code() { curl -s -o /dev/null -w '%{http_code}\n' "$@"; }
body() { curl -s -w '\n[%{http_code} %{content_type}]\n' "$@"; }
P='PREFIX : <http://ex/> PREFIX rdf: <http://www.w3.org/1999/02/22-rdf-syntax-ns#>'
say "seed"; code -X POST "$B/update" -H 'Content-Type: application/sparql-update' --data-binary "$P
 DROP SILENT GRAPH <$G> ; INSERT DATA { GRAPH <$G> { :a :calls :b ~ :r1 {| :evidence 'x' ; :confidence 0.9 |} . :s :says <<( :a :name 'A\"q'@en )>> . :s :nested <<( :a :p <<( :b :q 1 )>> )>> . :a :label 'd'@en--ltr } }"
for a in text/turtle application/n-triples application/trig application/n-quads application/rdf+xml application/ld+json; do
  say "CONSTRUCT, Accept: $a"; body "$B/query" -H "Accept: $a" --data-urlencode "query=CONSTRUCT { ?s ?p ?o } WHERE { GRAPH <$G> { ?s ?p ?o } }"
  say "Graph Store GET, Accept: $a"; body -G "$B/store" -H "Accept: $a" --data-urlencode "graph=$G"; done
say "DESCRIBE <:a> (are reifiers included?)"; body "$B/query" -H 'Accept: application/n-triples' --data-urlencode "query=DESCRIBE <http://ex/a> FROM <$G>"
say "DESCRIBE <:r1>"; body "$B/query" -H 'Accept: application/n-triples' --data-urlencode "query=DESCRIBE <http://ex/r1> FROM <$G>"
say "SELECT, JSON"; body "$B/query" -H 'Accept: application/sparql-results+json' --data-urlencode "query=SELECT ?s ?o { GRAPH <$G> { ?s ?p ?o FILTER(isTRIPLE(?o)) } }"
say "uploads (POST /store)"
up() { printf '  %-60s ' "$1"; curl -s -o "${TMPDIR:-/tmp}/ow.$$" -w '%{http_code} ' -X POST "$B/store?graph=http://ex/up" -H "Content-Type: $2" --data-raw "$3"; head -c 200 "${TMPDIR:-/tmp}/ow.$$"; echo; }
up "N-Triples <<( )>> as object" application/n-triples '<http://ex/r> <http://ex/p> <<( <http://ex/a> <http://ex/b> <http://ex/c> )>> .'
up "N-Triples <<( )>> without inner spaces" application/n-triples '<http://ex/r> <http://ex/p> <<(<http://ex/a><http://ex/b><http://ex/c>)>>.'
up "N-Triples triple term as subject" application/n-triples '<<( <http://ex/a> <http://ex/b> <http://ex/c> )>> <http://ex/p> <http://ex/r> .'
up "Turtle annotation, one block two facts" text/turtle '@prefix : <http://ex/> . :c :calls :d {| :e "i" ; :f 1 |} .'
up "Turtle <<( )>>" text/turtle '@prefix : <http://ex/> . :r :p <<( :a :b :c )>> .'
up "Turtle << s p o >> (reified)" text/turtle '@prefix : <http://ex/> . << :a :b :c >> :p :r .'
up "TriG <<( )>> in a graph block" application/trig '@prefix : <http://ex/> . :g { :r :p <<( :a :b :c )>> . }'
say "what the uploads stored"; body -G "$B/store" -H 'Accept: application/n-triples' --data-urlencode "graph=http://ex/up"
say "token spacing"
for q in '<<( ?a ?b ?c )>>' '<< ( ?a ?b ?c ) >>' '<<( ?a ?b ?c ) >>'; do printf '  %-26s ' "$q"; code "$B/query" --data-urlencode "query=SELECT * { ?s ?p $q }"; done
for q in '{| ?a ?b |}' '{ | ?a ?b | }' '~ ?r' '~?r'; do printf '  %-26s ' "$q"; code "$B/query" --data-urlencode "query=SELECT * { ?s ?p ?o $q }"; done
rm -f "${TMPDIR:-/tmp}/ow.$$"; code -X POST "$B/update" -H 'Content-Type: application/sparql-update' --data-binary "DROP SILENT GRAPH <$G> ; DROP SILENT GRAPH <http://ex/up>" >/dev/null
