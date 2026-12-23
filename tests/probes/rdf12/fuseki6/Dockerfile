# Probe image for the RDF 1.2 research (doc/rdf-1.2-support.md): Apache Jena Fuseki 6.3.0 from the
# official binary distribution, on Java 21. Built by build.sh, which fetches and verifies the tarball.
#
# shiro.ini mirrors what stain/jena-fuseki does, so the existing fixture's credentials work: the admin
# API sits behind basic auth (admin/test) and the data endpoints are open. Jena's own default restricts
# /$/** to localhost, which a test on the host cannot use.
FROM eclipse-temurin:21-jre
ARG FUSEKI_VERSION=6.3.0
COPY apache-jena-fuseki-${FUSEKI_VERSION} /fuseki
COPY shiro.ini /fuseki/run/shiro.ini
ENV FUSEKI_HOME=/fuseki FUSEKI_BASE=/fuseki/run JVM_ARGS=-Xmx1G
WORKDIR /fuseki
EXPOSE 3030
ENTRYPOINT ["/fuseki/fuseki-server"]
