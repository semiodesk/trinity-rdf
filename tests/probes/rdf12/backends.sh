#!/usr/bin/env bash
# Capability probe: which model does each backend Trinity supports accept and return?
# Expects containers on fixed local ports (see README.md): Fuseki 6.3.0 :13030 (dataset mem),
# Fuseki 5.1.0 :13031, Oxigraph 0.5.5 :17878, GraphDB 10.8.0 :17200, Virtuoso 7.2.14 :18890.
BODY=$(mktemp -p "${TMPDIR:-.}" probe-body.XXXXXX); trap 'rm -f "$BODY"' EXIT
say() { printf '\n===== %s =====\n' "$*"; }
P='PREFIX : <http://ex/> PREFIX rdf: <http://www.w3.org/1999/02/22-rdf-syntax-ns#>'
upd() { # upd <label> <update>
  printf '  %-56s ' "$1"
  code=$(curl -s -o "$BODY" -w '%{http_code}' -X POST "$U" -H 'Content-Type: application/sparql-update' --data-binary "$2" "${AUTH[@]}")
  if [ "${code:0:1}" = 2 ]; then echo "$code"; else echo "$code  $(tr -d '\n' < "$BODY" | tr -s ' ' | sed 's/<[^>]*>//g' | head -c 170)"; fi; }
qry() { # qry <label> <query> [accept]
  printf '  %-56s ' "$1"
  code=$(curl -s -o "$BODY" -w '%{http_code}' "$Q" -H "Accept: ${3:-application/sparql-results+json}" --data-urlencode "query=$2" "${AUTH[@]}")
  echo "$code"; if [ "${code:0:1}" = 2 ]; then sed 's/^/      /' "$BODY" | head -${4:-14}; else echo "      $(tr -d '\n' < "$BODY" | tr -s ' ' | head -c 200)"; fi; }
probe() { # probe <name> <update-url> <query-url> [curl auth args...]
  say "$1"; U=$2; Q=$3; shift 3; AUTH=("$@")
  upd "clear" "DROP SILENT GRAPH <http://ex/p>"
  upd "INSERT 1.2 triple term   :x :says <<( :a :b :c )>>" "$P INSERT DATA { GRAPH <http://ex/p> { :x :says <<( :a :b :c )>> } }"
  upd "INSERT 1.2 annotation    :a :b :c {| :e 'x' |}" "$P INSERT DATA { GRAPH <http://ex/p> { :a :b :c {| :e 'x' |} } }"
  upd "INSERT 1.2 named reifier :a :b :d ~ :r {| :e 'y' |}" "$P INSERT DATA { GRAPH <http://ex/p> { :a :b :d ~ :r {| :e 'y' |} } }"
  upd "INSERT << :a :b :f >> :e 'z'  (CG subject | 1.2 reifier)" "$P INSERT DATA { GRAPH <http://ex/p> { << :a :b :f >> :e 'z' } }"
  upd "INSERT base direction    'x'@en--ltr" "$P INSERT DATA { GRAPH <http://ex/p> { :a :label 'x'@en--ltr } }"
  qry "what was stored (TSV)" "SELECT ?s ?p ?o { GRAPH <http://ex/p> { ?s ?p ?o } } ORDER BY ?p ?s" text/tab-separated-values 16
  qry "JSON encoding of one row holding a triple" "SELECT ?s ?o { GRAPH <http://ex/p> { ?s ?p ?o FILTER(!isLITERAL(?o) && !isIRI(?o) && !isBLANK(?o) || !isIRI(?s) && !isBLANK(?s)) } } LIMIT 1" application/sparql-results+json 12
  qry "COUNT of ?r rdf:reifies ?t FILTER(isTRIPLE(?t))" "$P SELECT (COUNT(*) AS ?n) { GRAPH <http://ex/p> { ?r rdf:reifies ?t FILTER(isTRIPLE(?t)) } }" text/tab-separated-values 3
  upd "cleanup" "DROP SILENT GRAPH <http://ex/p>"
}
probe "Fuseki 6.3.0 (Jena 6.3.0), in-memory dataset"   http://127.0.0.1:13030/mem/update http://127.0.0.1:13030/mem/query
curl -s -o /dev/null -u admin:test -X POST 'http://127.0.0.1:13031/$/datasets' --data 'dbType=mem&dbName=ds'
probe "Fuseki 5.1.0 (stain/jena-fuseki:5.1.0, the pinned image)" http://127.0.0.1:13031/ds/update http://127.0.0.1:13031/ds/query -u admin:test
probe "Oxigraph 0.5.5"                                 http://127.0.0.1:17878/update http://127.0.0.1:17878/query
curl -s -o /dev/null -X POST http://127.0.0.1:17200/rest/repositories -F 'config=@-;type=text/turtle;filename=c.ttl' <<'TTL'
@prefix rep: <http://www.openrdf.org/config/repository#> .
@prefix sr: <http://www.openrdf.org/config/repository/sail#> .
@prefix sail: <http://www.openrdf.org/config/sail#> .
@prefix graphdb: <http://www.ontotext.com/config/graphdb#> .
[] a rep:Repository ; rep:repositoryID "probe" ;
   rep:repositoryImpl [ rep:repositoryType "graphdb:SailRepository" ;
      sr:sailImpl [ sail:sailType "graphdb:Sail" ; graphdb:ruleset "empty" ] ] .
TTL
probe "GraphDB 10.8.0"                                 http://127.0.0.1:17200/repositories/probe/statements http://127.0.0.1:17200/repositories/probe
probe "Virtuoso 7.2.14 (/sparql-auth, digest dba)"     http://127.0.0.1:18890/sparql-auth http://127.0.0.1:18890/sparql-auth --digest -u dba:dba
