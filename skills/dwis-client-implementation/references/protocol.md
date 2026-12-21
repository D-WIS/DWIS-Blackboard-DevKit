# The protocol: what a client talks to

Specification 3.1 and Appendices A.2, E.3 and H.4 of [DWIS-Blackboard-Design](https://github.com/D-WIS/DWIS-Blackboard-Design),
as the Rig Edition implements them and the conformance suite checks them (C-01 to C-15). The JSON of every
method with a real example is [the API page](../../../docs/api.md).

## The object and its methods

Under the `Objects` folder (`i=85`) one object has the browse name `DDHubServer`; its methods are its
children, found by browse name (decision D-57; no namespace index is a convention, the old server used 2):

| Method | Input (one string) | Output | On the Rig Edition |
|---|---|---|---|
| `Inject` | `ManifestFile` JSON | `ManifestInjectionResult` JSON | the manifest goes live or `BadInvalidArgument` |
| `Update` | `ManifestFile` JSON | `ManifestInjectionResult` JSON | a new version under the same provider and name |
| `Delete` | `ManifestFile` JSON | boolean | true when it was live |
| `Register`, `Resolve` | `AcquisitionFile` JSON | | `BadNotSupported` (R-BC-2): use queries |
| `RegisterQuery` | SPARQL `SELECT` | `QueryResultsDiff` JSON (the initial diff), the query object's node id | the diff variable is `QueryResultID` of the diff |
| `UnregisterQuery` | the same SPARQL | boolean | true when the session's query was released |
| `ResolveQuery` | SPARQL `SELECT` | `QueryResult` JSON | |
| `GetResources` | none | `ResourceFile` JSON | |

The input argument is declared `String[]` (one element); the output arguments are scalars. The declared
argument names are on the API page (`ManifestFile`, `Query`, `InjectionResult`, `Initial query diff` ...);
a client calls by node, not by name.

## The JSON shapes

`DWIS.API.DTO` of the old server, unchanged (H.4: the exact shapes, unknown extra fields allowed, missing
fields not). Property names are PascalCase.

- `ManifestFile`: `ManifestName`, `Provider` (`Name`, `Company`), `InjectionInformation` (`ServerName`,
  `EndPointURL`, `PublishingIntervalInMS`, the four `...NamespaceAlias`), `InjectedVariables` (ignored),
  `InjectedNodes` (`TypeDictionaryURI`, `BrowseName`, `UniqueName`, `DisplayName`, `Fields`),
  `InjectedReferences` (`Subject` and `Object` as `{NameSpace, ID}`, `VerbURI`), `ProvidedVariables`
  (`VariableID`, `Rank`, `Dimensions`, `DataType`, `InitialValue`), `InjectedVocabulary`. The `dwis-manifest`
  skill says what goes in each.
- `ManifestInjectionResult`: `Success`, `InjectedVariablesNamespace`, `InjectedNodesNamespace`,
  `ProvidedVariablesNamespace`, and `InjectedVariables`, `InjectedNodes`, `ProvidedVariables`: lists of
  `{ "ManifestItemID": "...", "InjectedID": { "NameSpaceIndex": n, "ID": "..." } }`.
- `QueryResult`: `VariablesHeader` (the `SELECT` names, upper-cased as the old server did), `Results`: rows of
  `{ "Items": [ { "NameSpace": "<URI>", "ID": "<id>" } ... ], "Count": n, "IsReadOnly": false }`, the items in
  `SELECT` order. A literal is an item with an empty `NameSpace`.
- `QueryResultsDiff`: `QueryID`, `QueryResultID` (the diff variable's node id), `Added` and `Removed`: rows as above; `Ordered`, present only for a query with `ORDER BY` when the order of its rows changed in a way that taking out `Removed` and appending `Added` would not give: every row in the new order, to replace the list (client 2.2.58 does; 2.2.56 ignores the field).
- `ResourceFile`: the individuals the live manifests describe and the sentences between them (the API page shows one).

## Node ids and namespaces

- A provider `P` injecting variable `v` gets the OPC UA variable `s=P.v` in the namespace
  `http://ddhub.no/P/Variables/`, and the boolean flag `s=P.v_validitySignal` next to it (R-RT-4: every
  provided variable has one). Its nodes (data points, equipment) are `s=<UniqueName>` in `http://ddhub.no/P/`.
  A character an IRI cannot carry in a name (a blank, `<`, `{` ...) becomes `_` (D-62, `Names.IriSafe`).
- The namespaces are created by the injection: read the session's `NamespaceArray` again after `Inject`
  (and after another application's inject, when a query names a namespace the session does not know) to
  map a URI to its index. The index is the server's, not a constant.
- The store speaks `http://d-wis.org/`; the OPC UA side answers `http://ddhub.no/` and accepts both in
  manifests and queries (D-19). A query written with `PREFIX dwis: <http://d-wis.org/>` works.
- The diff variable `QueryDiff{n}_{hash}` and the query object `QueryClient{n}_{hash}` are per session;
  they go when the session ends.

## Reads, writes, subscriptions

Plain OPC UA: `Read` of the `Value` attribute answers the value with `SourceTimestamp`, `ServerTimestamp`
and a status; `Write` of `Value` with a `SourceTimestamp` is how a provider publishes (the type must be the
variable's: `double` for `"DataType": "double"`, `Boolean` for the flag); a `Subscription` with
`MonitoredItems` on the `Value` attribute delivers changes. The lab accepts writes from anyone; the
production profile accepts a write, an inject, an update or a delete only from an identity bound to the
provider (Appendix E.3), and answers `BadUserAccessDenied` otherwise (C-13).

## Security

- **Lab profile**: an endpoint with security `None`, anonymous accepted, the server's certificate self-signed
  (auto-accept it or trust it). What the lab-in-a-box runs.
- **Production profile**: `SignAndEncrypt` only, policies `Basic256Sha256`, `Aes128_Sha256_RsaOaep` or
  `Aes256_Sha256_RsaPss`; a user name and password or a client certificate as the identity, never anonymous;
  the client presents its own application certificate (its application URI in it as a subject alternative
  name) and trusts the deployment certificate the operator gives it. The C# client's credentials branch (not yet released; the published 2.2.56 to 2.2.58 are anonymous) takes these from
  `BLACKBOARD_SECURITY`, `BLACKBOARD_USER`, `BLACKBOARD_PASSWORD` or `BLACKBOARD_PASSWORD_FILE`,
  `BLACKBOARD_CERTIFICATE`, `BLACKBOARD_CERTIFICATE_KEY`, `BLACKBOARD_TRUST`; a client in another language
  should read the same names.

## The proof

The conformance suite of [DWIS-Blackboard-Tests](https://github.com/D-WIS/DWIS-Blackboard-Tests) (image
`digiwells/dwis.blackboard.conformance`, the MCP server's `run_conformance`) runs the fifteen checks against
an endpoint; "Blackboard API 2 compatible" means every check passes. A client that reproduces the suite's
calls (inject the library's manifests, update, delete, register and resolve the query, read the variables
and their flags) and gets the same answers is a client of the API. The expected reports of the manifest
library ([the test vectors](../../../vectors/README.md)) say which manifests the service accepts and why.
