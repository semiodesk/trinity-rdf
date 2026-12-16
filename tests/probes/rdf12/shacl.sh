#!/usr/bin/env bash
# SHACL endpoint probe. A dataset created through the admin API has no shacl endpoint, and Fuseki 6
# refuses an assembler file posted to /$/datasets, so the service is defined in a configuration file
# copied into the running probe container, which is then restarted.
# Usage: shacl.sh [container] [base-url]
set -euo pipefail
C=${1:-fuseki6probe}; H=${2:-http://127.0.0.1:13030}; HERE=$(cd "$(dirname "$0")" && pwd)
echo "== a dataset created through the admin API has no shacl endpoint (expected: 405)"
curl -s -o /dev/null -u admin:test -X POST "$H/\$/datasets" --data 'dbType=mem&dbName=plain'
curl -s -o /dev/null -w '[%{http_code}]\n' -X POST "$H/plain/shacl?graph=default" -H 'Content-Type: text/turtle' --data-binary @"$HERE/shapes.ttl"
echo "== POST an assembler file to the admin API (expected: refused)"
curl -s -w ' [%{http_code}]\n' -u admin:test -X POST "$H/\$/datasets" -H 'Content-Type: text/turtle' --data-binary @"$HERE/shacl-dataset.ttl"
docker cp "$HERE/shacl-dataset.ttl" "$C:/fuseki/run/configuration/sh.ttl"
docker restart "$C" >/dev/null; until curl -sf "$H/\$/ping" >/dev/null; do sleep 1; done
curl -s -o /dev/null -w 'seed [%{http_code}]\n' -X POST "$H/sh/update" -H 'Content-Type: application/sparql-update' --data-binary \
  'PREFIX : <http://ex/> INSERT DATA { GRAPH <http://ex/mat> { :a a :Method ; :name "A" . :b a :Method . :a :calls :b {| :evidence "line 42" |} . :a :calls :b ~ :r1 {| :confidence 0.9 |} . } }'
echo "== validate the named graph http://ex/mat"
curl -s -w '\n[%{http_code} %{content_type}]\n' -X POST "$H/sh/shacl?graph=http://ex/mat" -H 'Content-Type: text/turtle' -H 'Accept: text/turtle' --data-binary @"$HERE/shapes.ttl" | grep -v '^PREFIX\|^$'
