# Image digiwells/dwis.blackboard.mcp (specification 10.1, Appendix I): the DWIS Blackboard MCP server over stdio, with the
# conformance suite inside for run_conformance (M6.9).
# Build: docker build -t digiwells/dwis.blackboard.mcp:dev .
# The release workflow passes the tag's version (--build-arg VERSION=1.0.0-alpha.1), so the assembly carries it.
# Run against the lab-in-a-box on the same machine (the lab's network, the services by name):
#   docker run -i --rm --network dwis-lab_default -e BLACKBOARD_URL=opc.tcp://realtime:48030 \
#     -e DWIS_SEMANTIC_API=http://semantic:8080/api/v1 digiwells/dwis.blackboard.mcp:edge

# The conformance suite of the Tests repository (M6.7), copied in so that run_conformance works inside the container,
# where there is no docker; the release workflow pins the released version, the others take the edge image.
ARG CONFORMANCE_IMAGE=digiwells/dwis.blackboard.conformance:edge
FROM ${CONFORMANCE_IMAGE} AS conformance

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
ARG VERSION=1.0.0-dev
WORKDIR /source
COPY global.json Directory.Build.props Directory.Packages.props ./
COPY src/ src/
RUN dotnet publish src/DWIS.DevKit.Mcp/DWIS.DevKit.Mcp.csproj -c Release -o /app -p:Version=${VERSION}

# The plain runtime image: the server speaks MCP over its standard input and output and OPC UA to the Blackboard, no
# HTTP server. ICU stays: the OPC Foundation stack under the C# client needs it. The client keeps its certificate
# stores under the user's local data (/home/app/.local/share/dwis-blackboard-mcp).
FROM mcr.microsoft.com/dotnet/runtime:10.0 AS runtime
WORKDIR /app
COPY --from=build /app .
COPY --from=conformance /app /app/conformance
ENV BLACKBOARD_URL=opc.tcp://localhost:48030 \
    DWIS_SEMANTIC_API=http://localhost:8080/api/v1 \
    DWIS_CONFORMANCE_DLL=/app/conformance/DWIS.Blackboard.Conformance.dll
USER app
ENTRYPOINT ["dotnet", "DWIS.DevKit.Mcp.dll"]
