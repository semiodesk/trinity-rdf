# RDF 1.2 probes

Throwaway probes behind [`doc/rdf-1.2-support.md`](../../../doc/rdf-1.2-support.md) and
[ADR-0055](../../../doc/adr/0055-rdf-1.2-triple-terms.md). They turn assumptions into measurements and
are **not** part of the solution, any test suite or CI. Deleting this folder affects nothing.

They live under `tests/` because `.jscpd.json` ignores `tests/**`: a `.cs` file anywhere else counts as
product code for the duplication and coverage gates.

Captured output is in `results/`, from 2026-11-23 (`develop` at `57a6101`, dotNetRDF 3.5.2, Fuseki 6.3.0),
except `trinity-probe.out` and `oxigraph-wire.out`, which are from 2026-12-22 (`develop` at `110827b`, Fuseki
6.4.0, Oxigraph 0.5.14). `trinity-probe.out` shows Trinity before ADR-0055 changed anything. `w3c-syntax.out` is
from 2026-12-28, with the preprocessor of ADR-0055's work item 3.

## Running them

Needs Docker, the .NET SDK, `curl` and network access for the first image build.

```bash
cd tests/probes/rdf12

# 1. Build the Fuseki 6.3.0 image from the official tarball and start it with two datasets.
#    secoresearch/fuseki:6.4.0 with -e ADMIN_PASSWORD=test does as well, except for the SHACL probe.
./fuseki6/build.sh
docker run -d --name fuseki6probe -p 127.0.0.1:13030:3030 trinity-probe/fuseki:6.3.0
curl -u admin:test -X POST 'http://127.0.0.1:13030/$/datasets' --data 'dbType=mem&dbName=mem'
curl -u admin:test -X POST 'http://127.0.0.1:13030/$/datasets' --data 'dbType=tdb2&dbName=tdb'

# 2. What Fuseki 6 sends and accepts. wire2 uses the data wire1 writes.
./wire1.sh http://127.0.0.1:13030 mem  > results/wire1-mem.out
./wire2.sh http://127.0.0.1:13030 mem  > results/wire2-mem.out
./wire1.sh http://127.0.0.1:13030 tdb  > results/wire1-tdb.out
./wire2.sh http://127.0.0.1:13030 tdb  > results/wire2-tdb.out

# 3. What dotNetRDF does on its own, and what Trinity does against the container.
dotnet run --project DotNetRdfProbe > results/dotnetrdf-probe.out
dotnet run --project TrinityProbe -- http://127.0.0.1:13030 trin > results/trinity-probe.out

# 4. The SHACL endpoint. Restarts the container, which empties the in-memory datasets.
./shacl.sh > results/shacl.out

docker rm -f fuseki6probe

# 5. What Oxigraph sends and accepts, with the ox-probe container below.
./oxigraph-wire.sh http://127.0.0.1:17878 > results/oxigraph-wire.out
```

`W3cSyntaxProbe` needs the W3C's tests, Fuseki 6.4.0 with an in-memory dataset and the `ox-probe` container below:

```bash
git clone --depth 1 https://github.com/w3c/rdf-tests
dotnet run --project W3cSyntaxProbe -- rdf-tests/sparql/sparql12 http://127.0.0.1:13030/mem http://127.0.0.1:17878 > results/w3c-syntax.out
```

`backends.sh` compares the five backends and expects each on a fixed local port:

```bash
docker run -d --name f51-probe  -e ADMIN_PASSWORD=test -p 127.0.0.1:13031:3030 stain/jena-fuseki:5.1.0
docker run -d --name ox-probe   -p 127.0.0.1:17878:7878 ghcr.io/oxigraph/oxigraph:0.5.14 serve --location /data --bind 0.0.0.0:7878
docker run -d --name gdb-probe  -p 127.0.0.1:17200:7200 ontotext/graphdb:10.8.0
docker run -d --name virt-probe -e DBA_PASSWORD=dba -p 127.0.0.1:18890:8890 openlink/virtuoso-opensource-7:7.2.14
./backends.sh > results/backends.out
docker rm -f f51-probe ox-probe gdb-probe virt-probe
```

## What each one is

| File | Purpose |
|---|---|
| `fuseki6/` | `Dockerfile`, `shiro.ini` and `build.sh` for `trinity-probe/fuseki:<version>`. The tarball comes from Maven Central and is checked against its published SHA-1. |
| `wire1.sh` | Writes an annotation, a named reifier and a bare triple term through SPARQL Update, then reads them back in every result and graph format. |
| `wire2.sh` | SPARQL 1.2 functions, Graph Store uploads in the old and the new syntax, deletes, base direction. |
| `shacl.sh`, `shacl-dataset.ttl`, `shapes.ttl` | Configures a SHACL endpoint and validates a named graph that holds reifiers. |
| `backends.sh` | The same five updates against every backend Trinity supports. |
| `DotNetRdfProbe/` | Parsers, writers, results parsers, the SPARQL parsers and tokeniser, and Leviathan, on community-group and RDF 1.2 input. No Trinity. |
| `TrinityProbe/` | Mapped and unmapped reads, caller SPARQL, writes, import and export, base direction, the layered model in both modes, a blank-node reifier, and the in-memory store. Data is seeded and inspected over raw HTTP. |
| `W3cSyntaxProbe/` | Sends the W3C's SPARQL 1.2 triple-term tests to both servers as published and as Trinity's preprocessor writes them back, and compares the answers. |
| `oxigraph-wire.sh` | Triple terms, reifiers and base direction in every format Oxigraph writes, and what its Graph Store endpoint accepts. |
| `results/fuseki6-suite.out` | The Fuseki store suite against Fuseki 6, before `tests/Trinity.Tests.Fuseki` ran on it. The script is gone. |
| `results/token-spacing.out`, `results/tdb2-restart.out` | Two one-off checks made with `curl`: whether `<<(` is one token, and whether TDB2 keeps triple terms across a restart. |
