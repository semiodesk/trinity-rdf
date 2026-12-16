#!/usr/bin/env bash
# Runs Trinity's existing Fuseki store suite, unchanged, against the Fuseki 6 probe image.
# The pinned fixture is not touched: the test project is copied to a temporary directory and the one
# line naming the image is replaced there.
#   ./fuseki6-suite.sh [image]        # default trinity-probe/fuseki:6.3.0 (see fuseki6/build.sh)
set -euo pipefail
IMAGE=${1:-trinity-probe/fuseki:6.3.0}
REPO=$(cd "$(dirname "$0")/../../.." && pwd)
WORK=$(mktemp -d); trap 'rm -rf "$WORK"' EXIT
cp "$REPO"/tests/Trinity.Tests.Fuseki/*.cs "$WORK/"
sed "s#\.\.\\\\\.\.\\\\#$REPO/#g; s#\\\\#/#g" "$REPO/tests/Trinity.Tests.Fuseki/Trinity.Tests.Fuseki.csproj" > "$WORK/Fuseki6Suite.csproj"
sed -i "s#stain/jena-fuseki:5.1.0#$IMAGE#" "$WORK/FusekiContainer.cs"
grep -q "$IMAGE" "$WORK/FusekiContainer.cs" || { echo "the fixture no longer names stain/jena-fuseki:5.1.0; update this script" >&2; exit 1; }
echo "<Project><Import Project=\"$REPO/Directory.Build.props\" /></Project>" > "$WORK/Directory.Build.props"
echo "<Project><Import Project=\"$REPO/Directory.Packages.props\" /></Project>" > "$WORK/Directory.Packages.props"
dotnet test "$WORK/Fuseki6Suite.csproj" --nologo -v q 2>&1 | tail -3
