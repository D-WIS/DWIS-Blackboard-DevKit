---
name: dwis-query
description: Find signals on a DWIS Blackboard and write SPARQL over its live descriptions and vocabulary. Use it when asked which signals a Blackboard has, where a value such as standpipe pressure or hook load comes from, how to subscribe to it, what a vocabulary term means, or to write, fix or explain a SPARQL query against the Blackboard. Works with the dwis-blackboard MCP server (find_signals, query, vocabulary_search) and the lab-in-a-box.
---

# Querying the DWIS Blackboard

The Blackboard keeps every injected manifest as triples (what each provider asserted plus what the vocabulary
lets the service infer) next to the vocabulary itself. A query finds **data points** by what they are and
reaches the **signals** (the OPC UA variables with the live values) through `HasDynamicValue`.

Read [the query cookbook](references/query-cookbook.md) for the queries that cover most asks and
[results and graphs](references/results-and-graphs.md) for what comes back and how to read a signal.

## Which tool

| Ask | Tool |
|---|---|
| "the standpipe pressure", "every pressure signal", "what does provider X publish" | `find_signals` with the prototype class, the quantity class, the equipment class or the provider; no SPARQL to write, the SPARQL it built comes back so you can adapt it |
| anything else about the live descriptions | `query` with SPARQL `SELECT` (through OPC UA, what every application gets) |
| "tell me when a signal appears or goes", what a manifest injection changes | `register_query` with the same `SELECT`, then `watch_query` with its id: the diffs (rows added, rows removed) as the Blackboard pushes them; `unregister` when done |
| "what is the standpipe pressure now", is a value valid, how old is it | `read_values` with the node ids a query answered, or with the provider's name: the value, its type, its timestamps and its validity flag |
| try a value in the lab | `write_values` with the node id `inject_manifest` answered: the value, its flag, its source timestamp; the lab only |
| what a term means, which class or verb to use, the unit of a quantity | `vocabulary_search`; every answer carries the definition, the ancestors, the domain and range of a verb |
| the vocabulary alone, or the graphs by name, or more than a few thousand rows | the semantic service's `POST /sparql` (the cookbook says how); `query` answers through the OPC UA façade with the same limits as the applications |

## Rules

- Prefix: `PREFIX dwis: <http://d-wis.org/>`. The older `PREFIX ddhub: <http://ddhub.no/>` is read as the
  same on input; results through OPC UA come back with `http://ddhub.no/` namespaces, results through the
  HTTP API with `http://d-wis.org/`.
- Type by the prototype class: `?dp a dwis:SPP`. The inferred graph types every data point by all its
  ancestors too, so `?dp a dwis:PrototypeData` finds every prototype data point and `?dp a dwis:DrillingDataPoint`
  every data point. Name the class with `vocabulary_search` when unsure.
- The quantity and the unit are **individuals**, typed by their class: `?dp dwis:IsOfMeasurableQuantity ?q . ?q a dwis:PressureDrillingQuantity`,
  `?signal dwis:HasUnitOfMeasure ?u . ?u a dwis:Bar`. The individual's IRI is `http://d-wis.org/UnitAndQuantity/{Name}` (`uq:Bar`).
- Equipment is a node of the provider typed by its class: `?dp dwis:IsLocatedAtEquipment ?e . ?e a dwis:MudStandpipe`.
- A provider's nodes live under `http://d-wis.org/{provider}/`: `FILTER(STRSTARTS(STR(?dp), "http://d-wis.org/SmartConnect/"))`.
- Always `SELECT` named variables (`SELECT ?signal ?dp`), never `SELECT *`: the OPC UA façade answers the
  old server's header, the names upper-cased (`SIGNAL`), and the `query` tool returns them that way.
- One manifest, one query at a time: a query that answers nothing usually names a class no live data point
  has (check with `find_signals` on a broad class) or a verb spelled wrong (check with `vocabulary_search`).
