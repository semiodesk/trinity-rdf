#!/usr/bin/env bash
# Builds trinity-probe/fuseki:<version> from the official Apache Jena Fuseki binary distribution.
# No image for Fuseki 6.3.0 is published: stain/jena-fuseki stops at 5.1.0 and secoresearch/fuseki at
# 6.2.0 (Docker Hub, 2026-11-23).
#
#   ./build.sh            # 6.3.0
#   ./build.sh 6.2.0
set -euo pipefail
VERSION=${1:-6.3.0}
HERE=$(cd "$(dirname "$0")" && pwd)
CONTEXT=$(mktemp -d); trap 'rm -rf "$CONTEXT"' EXIT
BASE=https://repo1.maven.org/maven2/org/apache/jena/apache-jena-fuseki/$VERSION
TARBALL=apache-jena-fuseki-$VERSION.tar.gz

curl -fsS -o "$CONTEXT/$TARBALL" "$BASE/$TARBALL"
# Maven Central publishes a SHA-1 beside the artifact; the SHA-512 is on downloads.apache.org.
echo "$(curl -fsS "$BASE/$TARBALL.sha1")  $CONTEXT/$TARBALL" | sha1sum -c -
tar -xzf "$CONTEXT/$TARBALL" -C "$CONTEXT"
cp "$HERE/Dockerfile" "$HERE/shiro.ini" "$CONTEXT/"
docker build -q --build-arg FUSEKI_VERSION="$VERSION" -t "trinity-probe/fuseki:$VERSION" "$CONTEXT"
