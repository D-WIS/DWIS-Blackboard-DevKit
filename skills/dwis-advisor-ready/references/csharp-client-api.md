# The C# client API

`DWIS.Client.ReferenceImplementation.OPCFoundation` 2.2.58 on nuget.org (2.2.57 of 8 December 2026 changed the subscription callback, below; 2.2.58 of 18 December 2026 applies a diff's `Ordered` rows, in the `RegisterQuery` row) ([DWIS-Blackboard-Clients](https://github.com/D-WIS/DWIS-Blackboard-Clients)),
class `DWISClientOPCF` (interface `IOPCUADWISClient`), the DTOs in `DWIS.API.DTO`. What each call does and
what it does not check; the lifecycle reference says when to call what.

| Call | Does | Answers | Mind |
|---|---|---|---|
| `new DWISClientOPCF(IDWISClientConfiguration, ILogger?)` | opens the session (endpoint `ServerAddress`, overridden by `BLACKBOARD_URL`) | | no exception when the server is down: check `Connected` |
| `Connected` | the session is open | bool | check before every call that matters |
| `Inject(ManifestFile)` | `DDHubServer.Inject` | `ManifestInjectionResult` (`Success`, `ProvidedVariablesNamespace`, `ProvidedVariables` mapping id to node) or null | throws `ServiceResultException` on a refusal (`BadInvalidArgument`, `BadUserAccessDenied`); remembers the mapping for `UpdateProvidedVariables` |
| `Update(ManifestFile)`, `Delete(ManifestFile)` | | | `NotImplementedException` in 2.2.56 and 2.2.57 (the credentials branch adds them); the Rig Edition's methods work, through another client or the MCP server |
| `GetQueryResult(sparql)` | `DDHubServer.ResolveQuery` | `QueryResult` (`VariablesHeader`, `Results` rows of `NodeIdentifier`) or null | the header is upper-cased by the server; `SELECT` named variables |
| `RegisterQuery(sparql, callback)` | `DDHubServer.RegisterQuery` plus a subscription to the diff variable | `(initialDiffJson, queryNodeId)` | the callback gets a `QueryResultsDiff` (`Added`, `Removed` rows; for a query with `ORDER BY`, `Ordered` holds every row in the new order when the order changed, and `ApplyTo(rows)` replaces the list with it, 2.2.58) per change; the same text registered again adds the callback; empty strings when not connected |
| `UnregisterQuery(sparql, callback?)` | removes the callback, releases the query on the last | bool | |
| `Subscribe(userData, callback, (ushort index, string id, object itemData)...)` and the `(string namespaceUri, ...)` overload | reads the current values, then monitors the nodes | | the callback is `(object userData, UADataChange[] changes)`, each with `Value`, `SourceDateTime`, `ServerDateTime`, `UserData`; in 2.2.56 the `UserData` of a change after the first read is the subscription's user data, not the item's (2.2.57 hands the item's): subscribe one call per signal with the signal as the subscription's user data, as the example does; a namespace the session lacks is silently skipped |
| `ConfigureDataSubscription(publishing, sampling)` | the intervals of the data subscription | | call before `Subscribe` |
| `ReadValue(NodeId)` | one read | `DataValue` (`Value`, `SourceTimestamp`, `StatusCode`) or null | throws `ServiceResultException` for an unknown node |
| `ReadAnyVariables(out object[] values, (ns, id)...)` | one read of several | bool | the values only, no timestamps or statuses |
| `UpdateProvidedVariables(IList<(string variableId, object value, DateTime sourceTimestamp)>)` | writes the variables of the injected manifest by their ids | bool | true means the write was sent, not that every value was accepted: read back or watch the server log when in doubt; an id the injection did not map is dropped |
| `UpdateAnyVariables((ushort index, string id, object value, DateTime)...)` and the `(string namespaceUri, ...)` overload | writes any variables | bool | same caveat |
| `GetNameSpaceIndex(uri, out ushort)`, `GetNameSpace(index, out string)` | the session's namespace table | bool | the table grows when a manifest is injected: the client refreshes it on `Inject`; for another application's new manifest, ask again |
| `TryReconnect()` | reopens the session | bool | subscriptions and registrations are not restored |
| `GetResources()` | `DDHubServer.GetResources` | `ResourceFile` | |
| `RegisterAcquisitionFile`, `Resolve(AcquisitionFile)` | the old server's acquisition files | | `BadNotSupported` on the Rig Edition (R-BC-2): use queries |
| `Dispose()` | closes the session | | |

Node ids: a provided variable of provider `P` with id `v` is `s=P.v` in the namespace `http://ddhub.no/P/Variables/`
(characters an IRI cannot carry become `_`); its flag is `s=P.v_validitySignal` in the same namespace. A
query answers nodes as (namespace URI, id); `GetNameSpaceIndex` turns the URI into the session's index.

Credentials (the client's credentials branch, built and parked until its release under a version after 2.2.57, decisions D-74 and D-75): `IDWISClientSecurity` on the
configuration, or the environment: `BLACKBOARD_SECURITY` (`None`, `Sign`, `SignAndEncrypt`),
`BLACKBOARD_USER` and `BLACKBOARD_PASSWORD` or `BLACKBOARD_PASSWORD_FILE`, `BLACKBOARD_CERTIFICATE` and
`BLACKBOARD_CERTIFICATE_KEY` (a PEM pair, the client's application URI in it), `BLACKBOARD_TRUST` (the
server's certificate). With nothing set the client behaves as the published 2.2.56 and 2.2.57: the unsecured endpoint, anonymous.

The DevKit's MCP server does the same calls from an assistant (`inject_manifest`, `query`, `register_query`,
`watch_query`, `read_values`, `write_values`): what works there works in the application.
