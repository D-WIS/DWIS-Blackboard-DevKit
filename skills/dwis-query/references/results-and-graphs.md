# Results, and how to read a signal

## What the `query` and `find_signals` tools answer

```json
{
  "sparql": "PREFIX dwis: <http://d-wis.org/> ...",
  "variables": ["SIGNAL", "DATAPOINT"],
  "count": 1,
  "rows": [
    [
      { "namespace": "http://ddhub.no/SmartConnect/Variables/", "id": "SmartConnect.mainwellCirculationCommon_pressureStandPipe",
        "opcUaNodeId": "nsu=http://ddhub.no/SmartConnect/Variables/;s=SmartConnect.mainwellCirculationCommon_pressureStandPipe" },
      { "namespace": "http://ddhub.no/SmartConnect/", "id": "mainwellCirculationCommon_pressureStandPipe#01",
        "opcUaNodeId": "nsu=http://ddhub.no/SmartConnect/;s=mainwellCirculationCommon_pressureStandPipe#01" }
    ]
  ]
}
```

- `sparql` is the query that ran (`find_signals` builds it; `query` echoes nothing).
- `variables` are the `SELECT` names in order, as the OPC UA façade answers them: upper-cased, the old
  server's habit. The columns of every row follow that order.
- Every value is a node split at its last `/`: `namespace` (an OPC UA namespace URI, `http://ddhub.no/...`)
  and `id`. The IRI in the store is the two joined, with `http://d-wis.org/` in place of `http://ddhub.no/`.
- `opcUaNodeId` is the node id in its expanded form (`nsu=...;s=...`), what an OPC UA client subscribes
  to. It is meaningful for a **signal** (a provided variable, under `.../Variables/`) and for a validity flag;
  for a data point or an equipment node it names a node that holds no value.

Literals (a count, a string) come back as nodes too: the text as `id` with an empty namespace, unless the
text holds a slash, in which case it is split like an IRI.

## Reading a signal

A signal is an OPC UA variable of the real-time process (`opc.tcp://localhost:48030` in the lab, no
certificate, no user). Read or subscribe with any OPC UA client, with the DWIS C# client, or with the MCP
server's `read_values`: give it the `opcUaNodeId` values of the rows, or the provider's name, or the query
itself (it reads the signals of the rows). Each value comes with its type, its source and server timestamps,
its OPC UA status and its validity flag (the boolean `{id}_validitySignal` next to it, `IsValidBy` in the
cookbook): the value is trustworthy only while the flag is true. The provider writes both; in the lab,
`write_values` does too (a value, the flag, a source timestamp), then reads them back.

## Watching a query

`register_query` with a `SELECT` keeps it on the Blackboard for the session and answers the query's id
(`q1`), its diff variable and the initial diff: `added` holds the rows that match now, each value a node as
above. From then on every manifest injected, updated or deleted that changes the answer makes the
Blackboard push a diff; `watch_query` with the id returns the diffs since the last call (`added` and
`removed` rows), waiting up to `waitSeconds` for the first when none is there, and says how many are still
pending. An empty list means nothing changed. `watch_query` with `unregister: true` releases the query.
An application does the same with `RegisterQuery` and a subscription to the diff variable, as the
`dwis-advisor-ready` skill will show (milestone 6.10).

## The graphs

| Graph | Holds |
|---|---|
| `http://d-wis.org/manifests/{provider}/{name}` | what the manifest asserted: the provider, the nodes with their one type, the references, the provided variables and the validity flags (`IsValidBy`), and for each signal its address (`bb:endpointUrl`, `bb:namespaceUri`, `bb:nodeId`, `bb:manifestId` with `bb:` = `http://d-wis.org/blackboard/`) |
| `.../inferred` | what the vocabulary adds: every ancestor class as a type, the parent verbs (`HasValue` for `HasDynamicValue`), the inverse verbs |
| `.../provenance` | one `bb:Injection` per manifest: when, accepted, the counts, the report and the manifest as JSON |
| `http://d-wis.org/vocabulary/{version}` | the vocabulary and its SHACL shapes, closed (every ancestor written out) |
| `http://d-wis.org/units/{version}` | the unit and quantity individuals (`http://d-wis.org/UnitAndQuantity/{Name}`) with their classes, conversion factors and `IsUnitForQuantity` |

A query without `GRAPH` sees the union of all of them (quarantined manifests excepted, they sit in another
dataset). `GET /manifests` of the semantic service lists the live manifests with these graph names.

## Through the HTTP API instead

`POST /sparql` of the semantic service answers SPARQL results JSON (`head.vars`, `results.bindings` with
`type`, `value` and `datatype` or `xml:lang` per cell), CSV or XML by `Accept`; IRIs are `http://d-wis.org/`,
variable names as written. Use it for the vocabulary, for `GRAPH` by name, for aggregates over many rows,
and when the OPC UA façade's answer is cut. The row limit (10,000 by default) and the time limit apply; the
header `DWIS-Truncated: true` says when they did.
