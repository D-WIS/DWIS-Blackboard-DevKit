# DWIS Blackboard Rig Edition: developer kit

Part of DWIS Blackboard Rig Edition (GitHub topic `dwis-blackboard-rig-edition`); design and decisions in [DWIS-Blackboard-Design](https://github.com/D-WIS/DWIS-Blackboard-Design) (Appendix I, developer tooling; decisions D-37, D-38, D-76 to D-78).

**Holds:** the lab-in-a-box (a whole Blackboard on one machine from the published images), the MCP server an AI assistant uses to validate and inject manifests and to query the Blackboard, an example manifest, the tests of both. Skills for Claude Code and similar agents follow (milestone 5.12).

**Produces:** the image `digiwells/dwis.blackboard.mcp` (`sha-<commit>` and `edge` from every merge to `main`, versioned from tags).

## Layout

- `lab/`: the lab-in-a-box. `compose.yaml` starts the store (Fuseki), the vocabulary loader, the semantic service and the real-time process from their `edge` images in the lab security profile (no certificates, no users); `lab.sh up` starts it and waits until the Blackboard answers, `lab.sh down` removes it. The same stack as `compose/compose.yaml` of [DWIS-Blackboard-Tests](https://github.com/D-WIS/DWIS-Blackboard-Tests), which documents every setting; the vocabulary comes from the image `digiwells/dwis.blackboard.vocabulary` that repository builds from its fixtures.
- `src/DWIS.DevKit.Mcp/`: the MCP server (.NET 10, the official [MCP C# SDK](https://github.com/modelcontextprotocol/csharp-sdk), the stdio transport). It reaches the Blackboard over OPC UA through the unchanged C# client `DWIS.Client.ReferenceImplementation.OPCFoundation` from nuget.org, as every application does, and the semantic service's HTTP API for the one thing OPC UA cannot do.
- `tests/DWIS.DevKit.Mcp.Tests/`: the query templates (no Blackboard needed) and, against the lab-in-a-box, T-DEV-1 and T-DEV-2 of the test plan: the server started over stdio lists its tools, validates, injects and queries the example manifest.
- `examples/manifests/`: the SmartConnect manifest (the rig signals of the SmartConnect bridge), the fixture the Tests repository uses too.

## The lab-in-a-box

```bash
docker compose -f lab/compose.yaml pull   # the edge images, once or to refresh
lab/lab.sh up
```

Then `opc.tcp://localhost:48030` is the Blackboard's OPC UA endpoint (what the clients, the samples and the MCP server connect to) and `http://localhost:8080/api/v1` the semantic service's API (`/health`, `/manifests`, `/sparql`, `/vocabulary`); Fuseki answers on `http://localhost:3030` for inspection. `lab/lab.sh down` stops it and drops its volumes. Needs Docker with compose, and curl for the wait.

## The MCP server

An MCP server is a program an assistant starts and talks to over its standard input and output; the assistant sees named tools with a description and calls them. This one offers four (milestone 5.11; more come with milestone 6, see Appendix I.3 of the design):

| Tool | Does | Through |
|---|---|---|
| `validate_manifest` | checks a manifest against the vocabulary and the validation policy, returns the report (`accepted`, the findings, what would be live), stores nothing | `POST /manifests/validate` of the semantic service |
| `inject_manifest` | injects a manifest; returns `success`, the namespace of the provided variables and the OPC UA node of each | OPC UA, `DDHubServer.Inject` |
| `query` | runs a SPARQL `SELECT` on the live descriptions and the vocabulary; every value a node with its OPC UA node id | OPC UA, `DDHubServer.ResolveQuery` |
| `find_signals` | finds signals by prototype class, quantity class, equipment class or provider, without writing SPARQL; returns the query it built with the rows | the templates in `SignalQuery.cs`, then `ResolveQuery` |

A manifest argument is the JSON text or the path of a file holding it. A failure the assistant can act on (no lab running, not a manifest, a malformed query) comes back as `{"error": "…"}` with the reason.

Two environment variables say where the Blackboard is; the defaults are the lab-in-a-box on this machine:

| Variable | Default | Meaning |
|---|---|---|
| `BLACKBOARD_URL` | `opc.tcp://localhost:48030` | the OPC UA endpoint of the real-time process (the variable the C# client reads) |
| `DWIS_SEMANTIC_API` | `http://localhost:8080/api/v1` | the semantic service's HTTP API, for `validate_manifest` |

The C# client loads its OPC UA application configuration from `config/Quickstarts.ReferenceClient.Config.xml` next to the server; the one shipped keeps the certificate stores under the user's local application data. With the lab profile no certificate or user is needed; a Blackboard in the production profile needs the client release 2.2.57 (decision D-75 of the design), not published yet.

### Running it from an assistant

Build once (`dotnet build -c Release`), then register the server. Claude Code:

```bash
claude mcp add dwis-blackboard -- dotnet /path/to/DWIS-Blackboard-DevKit/src/DWIS.DevKit.Mcp/bin/Release/net10.0/DWIS.DevKit.Mcp.dll
```

Claude Desktop or any client that takes a JSON configuration:

```json
{
  "mcpServers": {
    "dwis-blackboard": {
      "command": "dotnet",
      "args": ["/path/to/DWIS-Blackboard-DevKit/src/DWIS.DevKit.Mcp/bin/Release/net10.0/DWIS.DevKit.Mcp.dll"],
      "env": { "BLACKBOARD_URL": "opc.tcp://localhost:48030", "DWIS_SEMANTIC_API": "http://localhost:8080/api/v1" }
    }
  }
}
```

Or the image, on the lab's network so that the services are reached by name:

```bash
docker run -i --rm --network dwis-lab_default -e BLACKBOARD_URL=opc.tcp://realtime:48030 -e DWIS_SEMANTIC_API=http://semantic:8080/api/v1 digiwells/dwis.blackboard.mcp:edge
```

Logs go to standard error; standard output carries the protocol.

## Tests

```bash
dotnet test DWIS.Blackboard.DevKit.slnx
```

runs the query template tests and skips the lab tests. With the lab up:

```bash
DWIS_REALTIME_ENDPOINT=opc.tcp://127.0.0.1:48030 DWIS_SEMANTIC_API=http://127.0.0.1:8080/api/v1 dotnet test DWIS.Blackboard.DevKit.slnx
```

runs T-DEV-1 (the server lists its four tools) and T-DEV-2 (the SmartConnect manifest validated, injected, found by `query` and by `find_signals`; a wrong argument answered as an error). The pull request workflow does the same: build, unit tests, the image built and scanned, the lab started from the edge images, the lab tests, the image asked for its tools over stdio. The merge workflow pushes the image.

## How to work here

- Branches and pull requests on `main`, one approval and green CI, squash merge; tags `vX.Y.Z[-alpha.N]` for releases (specification 10.2).
- The design repository holds the requirements (R-DEV), the test plan (T-DEV) and the decisions; a change of behaviour starts there.

## Licence

MIT, see [LICENSE](LICENSE).
