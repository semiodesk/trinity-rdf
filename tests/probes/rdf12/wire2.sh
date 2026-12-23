#!/usr/bin/env bash
# Wire probe 2: SPARQL 1.2 functions, Graph Store uploads in old and new syntax, updates/deletes,
# base direction. Run after wire1.sh (uses its data). Usage: wire2.sh <base-url> <dataset>
H=${1:-http://127.0.0.1:13030}; DS=${2:-mem}; E=$H/$DS
say() { printf '\n===== %s =====\n' "$*"; }
updv() { curl -s -w '[%{http_code}]\n' -X POST "$E/update" -H 'Content-Type: application/sparql-update' --data-binary "$1" | grep -v '^\s*$' | head -6; }
q() { curl -s -w '[%{http_code} %{content_type}]\n' "$E/query" -H "Accept: ${3:-text/tab-separated-values}" --data-urlencode "query=$1" | head -${2:-20}; }
put() { # put <graph> <content-type> <body>
  curl -s -w '[%{http_code}]\n' -X PUT "$E/data?graph=$1" -H "Content-Type: $2" --data-binary "$3" | grep -v '^\s*$' | head -6; }
dump() { curl -s -G "$E/data" --data-urlencode "graph=$1" -H 'Accept: application/n-triples' | sort; }
P='PREFIX : <http://ex/> PREFIX rdf: <http://www.w3.org/1999/02/22-rdf-syntax-ns#>'

say "SPARQL 1.2 functions"
q "$P SELECT ?r ?ev (SUBJECT(?t) AS ?ts) (PREDICATE(?t) AS ?tp) (OBJECT(?t) AS ?to) (isTRIPLE(?t) AS ?it) (isIRI(?t) AS ?iri) (isLITERAL(?t) AS ?lit) (isBLANK(?t) AS ?bl) (STR(?t) AS ?str) (DATATYPE(?t) AS ?dt) { GRAPH <http://ex/g> { ?r rdf:reifies ?t . OPTIONAL { ?r :evidence ?ev } } } ORDER BY ?tp"
say "BIND(TRIPLE()) joins a stored triple term"
q "$P SELECT * { BIND(TRIPLE(:a, :calls, :b) AS ?t) GRAPH <http://ex/g> { ?r rdf:reifies ?t } }"
say "triple term literal in a pattern: ?r rdf:reifies <<( :a :calls :b )>>"
q "$P SELECT * { GRAPH <http://ex/g> { ?r rdf:reifies <<( :a :calls :b )>> } }"
say "VALUES with a triple term"
q "$P SELECT * { VALUES ?t { <<( :a :calls :b )>> } GRAPH <http://ex/g> { ?r rdf:reifies ?t } }"
say "triple term in SUBJECT position of a pattern (must be refused in RDF 1.2)"
q "$P SELECT * { GRAPH <http://ex/g> { <<( :a :calls :b )>> ?p ?o } }"
say "does Trinity's lazy-load shape see reifiers? SELECT ?s ?p ?o VALUES ?s { :a }"
q "$P SELECT ?s ?p ?o WHERE { VALUES ?s { :a } GRAPH <http://ex/g> { ?s ?p ?o . } }"
say "Trinity delete shape (subject AND object, ADR-0030): what references :a as object? -- triple terms are not matched"
q "$P SELECT ?s ?p ?o WHERE { GRAPH <http://ex/g> { ?s ?p ?o . FILTER(?o = :a) } }"

say "GSP PUT: Turtle 1.2 annotation + reifier syntax, plain text/turtle"
put http://ex/up1 text/turtle 'PREFIX : <http://ex/>
:a :calls :b {| :evidence "E" |} .
:a :calls :c ~ :r2 {| :evidence "F" |} .'
dump http://ex/up1
say "GSP PUT: same with VERSION \"1.2\" directive and Content-Type text/turtle; version=1.2"
put http://ex/up2 'text/turtle; version=1.2' 'VERSION "1.2"
PREFIX : <http://ex/>
:a :calls :b {| :evidence "E" |} .'
dump http://ex/up2
say "GSP PUT: VERSION \"1.1\" with 1.2 syntax (does it refuse?)"
put http://ex/up2b 'text/turtle' 'VERSION "1.1"
PREFIX : <http://ex/>
:a :calls :b {| :evidence "E" |} .'
dump http://ex/up2b
say "GSP PUT: community-group RDF-star, quoted triple as SUBJECT (<< s p o >> :p :o) -- reinterpreted?"
put http://ex/up3 text/turtle 'PREFIX : <http://ex/>
<< :a :calls :b >> :evidence "CG-style" .'
dump http://ex/up3
say "GSP PUT: community-group RDF-star, quoted triple as OBJECT (:x :says << s p o >>) -- reinterpreted?"
put http://ex/up4 text/turtle 'PREFIX : <http://ex/>
:x :says << :a :calls :b >> .'
dump http://ex/up4
say "GSP PUT: N-Triples with CG quoted triple as subject"
put http://ex/up5 application/n-triples '<< <http://ex/a> <http://ex/calls> <http://ex/b> >> <http://ex/evidence> "CG" .'
dump http://ex/up5
say "GSP PUT: N-Triples 1.2 triple term in SUBJECT position"
put http://ex/up6 application/n-triples '<<( <http://ex/a> <http://ex/calls> <http://ex/b> )>> <http://ex/evidence> "bad" .'
say "GSP PUT: N-Triples 1.2 triple term in object position"
put http://ex/up7 application/n-triples '<http://ex/x> <http://ex/says> <<( <http://ex/a> <http://ex/calls> <http://ex/b> )>> .'
dump http://ex/up7
say "GSP PUT: RDF/XML with rdf:parseType=Triple"
put http://ex/up8 application/rdf+xml '<rdf:RDF xmlns:rdf="http://www.w3.org/1999/02/22-rdf-syntax-ns#" xmlns:e="http://ex/"><rdf:Description rdf:about="http://ex/x"><e:says rdf:parseType="Triple"><rdf:Description rdf:about="http://ex/a"><e:likes rdf:resource="http://ex/d"/></rdf:Description></e:says></rdf:Description></rdf:RDF>'
dump http://ex/up8
say "GSP PUT: nested triple term + literal object + blank node inside a triple term"
put http://ex/up9 text/turtle 'PREFIX : <http://ex/>
:x :says <<( :a :says <<( :b :age 42 )>> )>> .
:y :says <<( _:b1 :name "N"@en )>> .'
dump http://ex/up9

say "UPDATE: DELETE DATA of a triple-term-valued triple"
updv "$P INSERT DATA { GRAPH <http://ex/u> { :x :says <<( :a :likes :d )>> . :a :calls :b {| :evidence 'e1' |} . :a :calls :b ~ :rr {| :evidence 'e2' |} } }"
dump http://ex/u
updv "$P DELETE DATA { GRAPH <http://ex/u> { :x :says <<( :a :likes :d )>> } }"
say "UPDATE: delete the base triple only -- do its reifiers stay (dangling annotation)?"
updv "$P DELETE DATA { GRAPH <http://ex/u> { :a :calls :b } }"
dump http://ex/u
say "UPDATE: DELETE DATA with annotation syntax naming the reifier"
updv "$P DELETE DATA { GRAPH <http://ex/u> { :a :calls :b ~ :rr {| :evidence 'e2' |} } }"
dump http://ex/u
say "UPDATE: DELETE/INSERT WHERE moving an annotation (template with triple term + variable)"
updv "$P DELETE { GRAPH <http://ex/u> { ?r ?p ?o } } INSERT { GRAPH <http://ex/u2> { ?r ?p ?o } } WHERE { GRAPH <http://ex/u> { ?r rdf:reifies <<( :a :calls :b )>> . ?r ?p ?o } }"
echo "-- u:"; dump http://ex/u; echo "-- u2:"; dump http://ex/u2
say "UPDATE: COPY / ADD / MOVE carry triple terms?"
updv "COPY <http://ex/g> TO <http://ex/copy>"
dump http://ex/copy | grep -c 'reifies'
say "UPDATE: Trinity's DeleteResource shape -- DELETE WHERE subject, DELETE WHERE object"
updv "$P INSERT DATA { GRAPH <http://ex/d> { :a :calls :b {| :evidence 'e' |} . :z :says <<( :a :calls :b )>> . :q :p :a } }"
updv "$P DELETE WHERE { GRAPH <http://ex/d> { :a ?p ?o } } ; DELETE WHERE { GRAPH <http://ex/d> { ?s ?p :a } }"
dump http://ex/d

say "base direction literal: write + JSON/XML/TSV result"
updv "$P INSERT DATA { GRAPH <http://ex/dir> { :a :label 'abc'@en--ltr , 'def'@ar--rtl , 'x'@en } }"
q "$P SELECT ?o (LANG(?o) AS ?l) (LANGDIR(?o) AS ?d) (DATATYPE(?o) AS ?dt) (hasLANGDIR(?o) AS ?h) { GRAPH <http://ex/dir> { ?s ?p ?o } } ORDER BY ?o" 60 application/sparql-results+json
q "$P SELECT ?o { GRAPH <http://ex/dir> { ?s ?p ?o } } ORDER BY ?o" 40 application/sparql-results+xml
q "$P SELECT ?o { GRAPH <http://ex/dir> { ?s ?p ?o } } ORDER BY ?o" 10
dump http://ex/dir
say "does LANG(?o)='en' / langMatches see the directional literal?"
q "$P SELECT ?o { GRAPH <http://ex/dir> { ?s ?p ?o FILTER(LCASE(LANG(?o)) = 'en') } }"
