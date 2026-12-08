# DWIS Blackboard Rig Edition: developer kit

Part of DWIS Blackboard Rig Edition (GitHub topic `dwis-blackboard-rig-edition`); design and decisions in [DWIS-Blackboard-Design](https://github.com/D-WIS/DWIS-Blackboard-Design) (Appendix I, developer tooling; decisions D-37, D-38, D-76 to D-79).

**Holds:** the lab-in-a-box (a whole Blackboard on one machine from the published images), the MCP server an AI assistant uses to validate and inject manifests, to query the Blackboard and to look up its vocabulary, four skills for Claude Code and similar agents (writing a manifest, querying, making an application Blackboard-ready, implementing a client in another language), the plugin that installs them into Claude Code, two example manifests, an advisor example in C# and a client example in Python, the test vectors with the API page generated from them, the tests of all of it.

**Produces:** the image `digiwells/dwis.blackboard.mcp` and the .NET tool package `DWIS.DevKit.Mcp` (`sha-<commit>` and `edge`, `1.0.0-edge.<run>`, from every merge to `main`; versioned from tags, with a GitHub release page), and the Claude Code plugin `dwis-blackboard` (this repository is its marketplace).

## Install the plugin

One install gives Claude Code the four skills and the MCP server (decision D-84 of the design):

```bash
claude plugin marketplace add D-WIS/DWIS-Blackboard-DevKit
claude plugin install dwis-blackboard@dwis-blackboard-devkit
```

The server then runs from its image against the lab-in-a-box of this machine (`docker run` on the lab's network, so Docker and `lab/lab.sh up` are needed). Four environment variables, read when Claude Code starts, point it elsewhere: `DWIS_MCP_IMAGE` (the image, `digiwells/dwis.blackboard.mcp:1.0.0-alpha.1`, the version of the plugin; `edge` for the last merge), `DWIS_LAB_NETWORK` (`dwis-lab_default`), `BLACKBOARD_URL` (`opc.tcp://realtime:48030`, the Blackboard as seen from that network) and `DWIS_SEMANTIC_API` (`http://semantic:8080/api/v1`). Without Docker, the tool package does the same from this machine: `dotnet tool install -g DWIS.DevKit.Mcp --prerelease`, then `claude mcp add dwis-blackboard -- dwis-blackboard-mcp`, and disable the plugin's own server. Other agents read the skills file by file: copy or link the `skills/` folders (below).

## Layout

- `lab/`: the lab-in-a-box. `compose.yaml` starts the store (Fuseki), the vocabulary loader, the semantic service and the real-time process from their `edge` images in the lab security profile (no certificates, no users); `lab.sh up` starts it and waits until the Blackboard answers, `lab.sh down` removes it. The same stack as `compose/compose.yaml` of [DWIS-Blackboard-Tests](https://github.com/D-WIS/DWIS-Blackboard-Tests), which documents every setting; the vocabulary comes from the image `digiwells/dwis.blackboard.vocabulary` that repository builds from its fixtures.
- `src/DWIS.DevKit.Mcp/`: the MCP server (.NET 10, the official [MCP C# SDK](https://github.com/modelcontextprotocol/csharp-sdk), the stdio transport). It reaches the Blackboard over OPC UA through the unchanged C# client `DWIS.Client.ReferenceImplementation.OPCFoundation` from nuget.org, as every application does, and the semantic service's HTTP API for the one thing OPC UA cannot do.
- `skills/`: the skills, one folder each with a `SKILL.md` (what it is for, when it triggers, how to work) and `references/` (the facts to read when needed). `dwis-manifest` writes, checks and fixes a manifest with the vocabulary; `dwis-query` finds signals and writes SPARQL over the Blackboard; `dwis-advisor-ready` makes an application publish and consume signals with the C# client; `dwis-client-implementation` guides a client in another language or OPC UA stack. All lean on the MCP server's tools and the lab-in-a-box (Appendix I.4).
- `.claude-plugin/`: `plugin.json`, the Claude Code plugin (the skills by convention from `skills/`, the MCP server through `docker run` of the image), and `marketplace.json`, which makes this repository the marketplace it installs from (M6.11, D-84).
- `vectors/`: the test vectors (M6.11, Appendix I.5): the nine methods of `DDHubServer` with a real input and output each, recorded from the lab by `tools/DWIS.DevKit.Vectors`; the manifest library with its expected reports and the old server's recorded answers, copied from the Tests repository by `vectors/sync.sh`. `docs/api.md`, the API page by example, is generated from them by `vectors/make-api-page.py`; the pull request workflow records again against the lab, compares, regenerates the page and fails on a difference, so that the page cannot drift.
- `tests/DWIS.DevKit.Mcp.Tests/`: the query templates and the vocabulary search query (no Blackboard needed), T-DEV-3's static half (each skill loads, its links resolve) and, against the lab-in-a-box, T-DEV-1 to T-DEV-4 of the test plan: the server started over stdio lists its tools, validates, injects and queries the example manifests, the cookbook queries answer, the vocabulary search finds what the skills say it finds, the advisor example publishes a valid output from the inputs it finds, a registered query sees a diff, a value written is read back, the conformance suite reports.
- `examples/manifests/`: `standpipe-pressure.manifest.json`, the smallest complete manifest (one signal, fully described, accepted with no error), the worked example of `dwis-manifest`; `smartconnect.manifest.json`, the rig signals of the SmartConnect bridge (254 signals), the fixture the Tests repository uses too.
- `examples/advisor/`: the worked example of `dwis-advisor-ready` (M6.10): a console advisor in C# on the unchanged client that finds its input signals by query, injects the manifest of its output, registers the query, subscribes, writes the mean of its inputs with the validity flag and a source timestamp, reconnects and leaves. `dotnet run --project examples/advisor -- --seconds 30` against the lab; the lab tests run it.
- `examples/python-client/`: the worked example of `dwis-client-implementation` (M6.10): `blackboard_client.py` on asyncua finds `DDHubServer` by browse name, injects a manifest, refreshes the namespace table, resolves a query, reads the signals with their flags and watches a registered query. `python -m pip install -r examples/python-client/requirements.txt`, then `python examples/python-client/blackboard_client.py --manifest examples/manifests/standpipe-pressure.manifest.json`; the pull request workflow runs it.

## The lab-in-a-box

```bash
docker compose -f lab/compose.yaml pull   # the edge images, once or to refresh
lab/lab.sh up
```

Then `opc.tcp://localhost:48030` is the Blackboard's OPC UA endpoint (what the clients, the samples and the MCP server connect to) and `http://localhost:8080/api/v1` the semantic service's API (`/health`, `/manifests`, `/sparql`, `/vocabulary`); Fuseki answers on `http://localhost:3030` for inspection. `lab/lab.sh down` stops it and drops its volumes. Needs Docker with compose, and curl for the wait.

## The MCP server

An MCP server is a program an assistant starts and talks to over its standard input and output; the assistant sees named tools with a description and calls them. This one offers ten (milestones 5.11, 5.12 and 6.9; Appendix I.3 of the design):

| Tool | Does | Through |
|---|---|---|
| `validate_manifest` | checks a manifest against the vocabulary and the validation policy, returns the report (`accepted`, the findings, what would be live), stores nothing | `POST /manifests/validate` of the semantic service |
| `inject_manifest` | injects a manifest; returns `success`, the namespace of the provided variables and the OPC UA node of each | OPC UA, `DDHubServer.Inject` |
| `query` | runs a SPARQL `SELECT` on the live descriptions and the vocabulary; every value a node with its OPC UA node id | OPC UA, `DDHubServer.ResolveQuery` |
| `find_signals` | finds signals by prototype class, quantity class, equipment class or provider, without writing SPARQL; returns the query it built with the rows | the templates in `SignalQuery.cs`, then `ResolveQuery` |
| `vocabulary_search` | looks up the vocabulary the Blackboard runs: classes, verbs, attributes, unit and quantity individuals, by words of the name or the definition; each term with its IRI, definition, every ancestor, and the domain and range of a verb; an exact name first, `kind` and `limit` optional | the query in `VocabularySearch.cs` over `POST /sparql` of the semantic service |
| `register_query` | registers a SPARQL `SELECT` on the Blackboard for the session; returns the query's id, its diff variable and the initial diff (the rows that match now) | OPC UA, `DDHubServer.RegisterQuery` and a subscription to the diff variable |
| `watch_query` | the diffs the Blackboard pushed since the last call (rows added, rows removed), or a bounded wait for the first; `unregister` releases the query | the subscription, `DDHubServer.UnregisterQuery` |
| `read_values` | the current values of signals by node ids, by provider or by a query, each with its type, timestamps, OPC UA status and validity flag | OPC UA reads of the variables and their `_validitySignal` flags |
| `write_values` | writes values with their validity flags and source timestamps to provided variables of the lab, then reads them back; refused when the server carries credentials (a Blackboard with users) | OPC UA writes, as a providing application does |
| `run_conformance` | runs the conformance suite of DWIS-Blackboard-Tests against an endpoint (this server's Blackboard by default) and returns the report: C-01 to C-15 passed, failed or skipped with the reason; `compatible` when none failed | the suite as a process: `DWIS_CONFORMANCE_COMMAND`, else the suite inside the image, else `docker run` of `digiwells/dwis.blackboard.conformance` on the lab's network |

A manifest argument is the JSON text or the path of a file holding it. A failure the assistant can act on (no lab running, not a manifest, a malformed query) comes back as `{"error": "…"}` with the reason.

A registered query lives as long as the server's OPC UA session: the diffs it misses while nobody watches wait in the server, up to the next `watch_query`. `write_values` is for the lab: it refuses when `BLACKBOARD_USER` or `BLACKBOARD_CERTIFICATE` is set (the variables of the client's credentials branch, D-74, not yet released), since a Blackboard with users lets each provider's own application write its variables.

Environment variables say where the Blackboard is and how the conformance suite runs; the defaults are the lab-in-a-box on this machine:

| Variable | Default | Meaning |
|---|---|---|
| `BLACKBOARD_URL` | `opc.tcp://localhost:48030` | the OPC UA endpoint of the real-time process (the variable the C# client reads) |
| `DWIS_SEMANTIC_API` | `http://localhost:8080/api/v1` | the semantic service's HTTP API, for `validate_manifest` and `vocabulary_search` |
| `DWIS_CONFORMANCE_COMMAND` | unset | a command that runs the suite, for `run_conformance`: `dotnet /path/to/DWIS-Blackboard-Tests/tools/conformance/bin/Release/net10.0/DWIS.Blackboard.Conformance.dll` |
| `DWIS_CONFORMANCE_DLL` | unset; the image sets it | the suite's assembly next to the server (the image carries the suite under `/app/conformance`) |
| `DWIS_CONFORMANCE_IMAGE` | `digiwells/dwis.blackboard.conformance:edge` | the suite's image, run through `docker` when neither of the two above is there |
| `DWIS_LAB_NETWORK` | `dwis-lab_default` | the Docker network the suite's container joins |
| `DWIS_CONFORMANCE_ENDPOINT` | unset | the endpoint `run_conformance` checks when the call names none; else `BLACKBOARD_URL`, which through `docker` becomes `opc.tcp://realtime:48030` when it is this machine's localhost |

The C# client loads its OPC UA application configuration from `config/Quickstarts.ReferenceClient.Config.xml` next to the server; the one shipped keeps the certificate stores under the user's local application data. With the lab profile no certificate or user is needed; a Blackboard in the production profile needs the client release the credentials branch of the client (decision D-75 of the design), not released yet; the published 2.2.56 and 2.2.57 connect anonymously.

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

## The skills

A skill is a folder an assistant loads when the task matches its description: `SKILL.md` says what to do and
`references/` holds the facts. Claude Code reads them from the plugin (above) or from a project's `.claude/skills/`;
for another agent, or without the plugin, copy or link the folders:

```bash
mkdir -p .claude/skills && cp -r /path/to/DWIS-Blackboard-DevKit/skills/* .claude/skills/
```

| Skill | For | Carries |
|---|---|---|
| `dwis-manifest` | writing, checking or fixing a manifest from signal descriptions | the manifest format field by field, the vocabulary patterns (data point, quantity, unit, equipment), every validation finding with its fix, the worked example `examples/manifests/standpipe-pressure.manifest.json` |
| `dwis-query` | finding signals and writing SPARQL over the Blackboard | which tool for which ask, the prefixes and the typing rules, a query cookbook (every query run by the lab tests), what the results look like and how to read a signal, the graphs |
| `dwis-advisor-ready` | making an advisor or any application publish and consume Blackboard signals with the C# client | the eight steps of the lifecycle (connect, find the inputs, inject, register, subscribe, write with the flag, reconnect, leave), the C# client API call by call with what it does not check, the rules that save a round trip, the worked example `examples/advisor/` |
| `dwis-client-implementation` | implementing or fixing a client in another language or OPC UA stack | the protocol (the `DDHubServer` object and its nine methods, the JSON shapes, node ids and namespaces, reads, writes and subscriptions, the two security profiles, the conformance suite as the proof), the pitfalls of the clients written so far, the worked example `examples/python-client/`, the API page and the test vectors |

Other agents read the same files: they are Markdown with a front matter (`name`, `description`). The DDBot
toolkit's `model-dwis-config` skill, which produces CONFIG files, is referred to, not copied.

## Tests

```bash
dotnet test DWIS.Blackboard.DevKit.slnx
```

runs the query template and vocabulary search tests and the static half of T-DEV-3 (each skill's front matter, every link of it and of its references, every reference linked), and skips the lab tests. With the lab up:

```bash
DWIS_REALTIME_ENDPOINT=opc.tcp://127.0.0.1:48030 DWIS_SEMANTIC_API=http://127.0.0.1:8080/api/v1 dotnet test DWIS.Blackboard.DevKit.slnx
```

runs T-DEV-1 (the server lists its ten tools), T-DEV-2 (the SmartConnect manifest validated, injected, found by `query` and by `find_signals`; a wrong argument answered as an error), the lab half of T-DEV-3 (the worked example of `dwis-manifest` accepted, `vocabulary_search` answering as the skills say, every cookbook query of `dwis-query` answering through the façade, the advisor example of `dwis-advisor-ready` run as a process: it finds the SmartConnect standpipe pressure, publishes the mean of two values written from the assistant's side with the flag true, flags it invalid when the input stops) and T-DEV-4 (a query registered before a manifest is injected sees the diff, a value written with its flag is read back by node, by provider and by query, the query released, the conformance suite's report returned with no check failed; `run_conformance` needs `docker` on this machine or `DWIS_CONFORMANCE_COMMAND`). The pull request workflow does the same: build, unit tests, the plugin validated by Claude Code's own validator, the vectors checked against the Tests repository and the API page against the vectors, the tool package packed and installed from the folder, the image built and scanned, the lab started from the edge images, the nine methods recorded against the fresh lab and compared with the vectors, the lab tests, the Python client example run against the lab, the tool package and the image asked for their tools over stdio. The merge workflow pushes the image (`sha-`, `edge`) and the tool package (`1.0.0-edge.<run>`).

## Releases

A release is a tag `vX.Y.Z[-alpha.N]` on `main`, pushed by the owner after the Contracts, Semantic, RealTime and Tests tags of the same version (specification 10.2 and 10.3, decision D-81):

```bash
git tag v1.0.0-alpha.1 main
git push origin v1.0.0-alpha.1
```

`release.yml` then builds and tests at the tag, pushes the image `digiwells/dwis.blackboard.mcp:X.Y.Z` (and `latest` for a version without a prerelease part) with OCI labels, scans it and writes its CycloneDX SBOM, pushes the tool package `DWIS.DevKit.Mcp` at that version to nuget.org, and creates the GitHub release page with the notes generated from the merged pull requests, the package and the SBOM attached. The plugin is the repository at the tag. A dry run ("Run workflow" with a version, or a pull request that changes the file) builds everything and pushes nothing.

## How to work here

- Branches and pull requests on `main`, one approval and green CI, squash merge; tags `vX.Y.Z[-alpha.N]` for releases (specification 10.2).
- The design repository holds the requirements (R-DEV), the test plan (T-DEV) and the decisions; a change of behaviour starts there.

## Licence

MIT, see [LICENSE](LICENSE).
