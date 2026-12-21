# The advisor lifecycle

Eight steps, in the order the worked example [examples/advisor/Program.cs](../../../examples/advisor/Program.cs)
takes them. The SmartConnect bridge ([DWIS-SmartConnect](https://github.com/D-WIS/DWIS-SmartConnect), 254
signals from MQTT to the Blackboard) is the production example of the provider side: connect, inject once,
write with `UpdateProvidedVariables`, reconnect; it has no consumer side.

## 1. Connect

`new DWISClientOPCF(configuration, logger)` opens the session: the endpoint of `ServerAddress` (the
`BLACKBOARD_URL` variable wins over it), the endpoint without security, an anonymous session, the server
certificate auto-accepted. That is the lab profile. `Connected` says whether the session is open; nothing
throws when it is not, the calls answer null or false. The client needs its OPC UA application configuration
`config/Quickstarts.ReferenceClient.Config.xml` next to the program (the package ships it; the DevKit's
`src/DWIS.DevKit.Mcp/config/` has the one the MCP server uses).

## 2. Find the inputs

A SPARQL `SELECT` through `GetQueryResult`: the data points of a prototype class and their signals
(`?dataPoint a dwis:SPP ; dwis:HasDynamicValue ?signal`), a provider's only with
`FILTER(STRSTARTS(STR(?dataPoint), "http://d-wis.org/{provider}/"))`. Every value of a row is a
`NodeIdentifier` (namespace URI, id); a signal is the one under a `.../Variables/` namespace. The
`dwis-query` skill has the cookbook; `find_signals` of the MCP server builds the same query.

## 3. Inject the output manifest

`Inject(manifest)` with the `ManifestFile` of the outputs (the `dwis-manifest` skill, or built in code as the
example does: one `InjectedNode` per data point typed by `TypeDictionaryURI`, the references `HasDynamicValue`,
`IsOfMeasurableQuantity`, `IsLocatedAtEquipment`, `HasUnitOfMeasure`, one `ProvidedVariable` per output).
`ManifestFile.AddValidityFlags(manifest)` adds the boolean provided variable `{id}_validitySignal` for each
output and the `IsValidBy` reference; the Rig Edition adds the flag itself when the manifest lacks it, but
the application must know the flag's id to write it, so add it. The `ManifestInjectionResult` says `Success`
and maps each provided variable to its OPC UA node; the client remembers the mapping for
`UpdateProvidedVariables`. A refusal is `Success` false or a `ServiceResultException` with
`BadInvalidArgument` (the manifest failed validation: `validate_manifest` tells why) or `BadUserAccessDenied`
(the session's identity is not bound to the provider name, production profile).

## 4. Register the inputs query

`RegisterQuery(sparql, callback)` registers the same query on the Blackboard for the session: the first
answer is the initial diff (everything in `Added`), then the Blackboard pushes a diff whenever a manifest
injected, updated or deleted changes the answer, and the client calls back with it. New signals in `Added`
get subscribed; signals in `Removed` are gone. For a query with `ORDER BY`, a diff whose `Ordered` is set
(2.2.58) holds every row in the new order: `diff.ApplyTo(rows)` keeps a list right in every case. The query is the session's: `UnregisterQuery(sparql, callback)`
releases it, and the end of the session does too.

## 5. Subscribe to the inputs

`Subscribe(userData, callback, (namespaceUri, id, itemUserData)...)` reads the current values first (one
callback with them), then monitors the nodes; each change comes as a `UADataChange` with `Value`,
`SourceDateTime`, `ServerDateTime` and a `UserData`: the item's in the first callback, but in the client 2.2.56
the subscription's for every change after it (2.2.57 hands the item's). So subscribe one call per signal with
the signal as the subscription's user data, as the example does, and the callback always knows which signal
changed. `ConfigureDataSubscription(publishing, sampling)` sets the intervals before subscribing. Read the input's validity flag `{id}_validitySignal` with
`ReadValue(new NodeId($"{id}_validitySignal", index))` (the index from `GetNameSpaceIndex(namespaceUri)`),
or subscribe to the flags too, and leave out an input flagged false.

## 6. Write the outputs

`UpdateProvidedVariables([(variableId, value, sourceTimestamp), (variableId + "_validitySignal", valid, sourceTimestamp)])`
writes the output and its flag in one call, by the ids of the manifest. The source timestamp is the time the
value is for (UTC). The value's type must be the variable's (`DataType` of the manifest: a `double` takes a
double, not an int). Write the flag false when the output cannot be trusted; keep writing.

## 7. Reconnect

When `Connected` turns false: `TryReconnect()` reopens the session (true when it did). Then inject again
(harmless when the manifest is still live), register the query again and subscribe again: the old session's
subscriptions and registrations are gone with it. Back off between attempts (the bridge waits a few
seconds); do not reconnect on every write.

## 8. Leave

Write the last value with the flag false if the output will not be maintained, `UnregisterQuery`, then
`Dispose()` the client. The manifest and its variables stay live on the Blackboard: a consumer sees the
flag, not an absence.

## What the Blackboard does with it

Every manifest's description is in the semantic store (what the provider asserted plus what the vocabulary
lets the service infer), so a consumer finds the advisor's output by its class, quantity or equipment like
any rig signal, and the advisor's provided variables are plain OPC UA variables any OPC UA client reads.
The validity flag is part of the API (R-RT-4 of the specification): every provided variable has one.
