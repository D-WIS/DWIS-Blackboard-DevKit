# Query cookbook

Every query below runs through the `query` tool (OPC UA, `DDHubServer.ResolveQuery`) and through the
semantic service's `POST /sparql`. They assume the lab-in-a-box with the SmartConnect example injected
(`inject_manifest` on `examples/manifests/smartconnect.manifest.json`); the lab tests of the DevKit run them.

## A signal by its prototype class

```sparql
PREFIX dwis: <http://d-wis.org/>
SELECT ?signal ?dp WHERE { ?dp a dwis:SPP ; dwis:HasDynamicValue ?signal . }
```

`find_signals` with `prototype: SPP` builds this one.

## A signal by quantity and equipment

```sparql
PREFIX dwis: <http://d-wis.org/>
SELECT ?signal ?dp WHERE {
  ?dp dwis:HasDynamicValue ?signal ;
      dwis:IsOfMeasurableQuantity ?q ;
      dwis:IsLocatedAtEquipment ?e .
  ?q a dwis:PressureDrillingQuantity .
  ?e a dwis:MudStandpipe .
}
```

`find_signals` with `quantity: PressureDrillingQuantity, equipment: MudStandpipe`.

## Every signal of a provider, with its unit

```sparql
PREFIX dwis: <http://d-wis.org/>
SELECT ?dp ?signal ?unit WHERE {
  ?dp dwis:HasDynamicValue ?signal .
  OPTIONAL { ?signal dwis:HasUnitOfMeasure ?unit }
  FILTER(STRSTARTS(STR(?dp), "http://d-wis.org/SmartConnect/"))
}
```

## Every prototype class with live data points, and how many

```sparql
PREFIX dwis: <http://d-wis.org/>
PREFIX rdfs: <http://www.w3.org/2000/01/rdf-schema#>
SELECT ?class (COUNT(DISTINCT ?dp) AS ?n) WHERE {
  ?dp a ?class ; dwis:HasDynamicValue ?signal .
  ?class rdfs:subClassOf dwis:PrototypeData .
} GROUP BY ?class ORDER BY DESC(?n)
```

The vocabulary is closed (every ancestor is a `rdfs:subClassOf`), so this lists the leaf prototype classes.

## The validity flag of a signal

```sparql
PREFIX dwis: <http://d-wis.org/>
SELECT ?signal ?flag WHERE { ?dp a dwis:SPP ; dwis:HasDynamicValue ?signal . ?signal dwis:IsValidBy ?flag . }
```

Read the flag with the signal: a value is trustworthy only while its flag is true.

## Where a signal lives (its OPC UA address, from the store)

```sparql
PREFIX dwis: <http://d-wis.org/>
PREFIX bb: <http://d-wis.org/blackboard/>
SELECT ?signal ?endpoint ?namespace ?nodeId WHERE {
  ?dp a dwis:SPP ; dwis:HasDynamicValue ?signal .
  ?signal bb:endpointUrl ?endpoint ; bb:namespaceUri ?namespace ; bb:nodeId ?nodeId .
}
```

The `query` tool already puts the same thing in `opcUaNodeId` for every node; this is for the HTTP API.

## Which manifests are live

`GET /manifests` of the semantic service lists them with their graphs; in SPARQL through the HTTP API:

```sparql
PREFIX bb: <http://d-wis.org/blackboard/>
SELECT ?manifest ?provider ?accepted ?injectedAt WHERE {
  ?graph a bb:Injection ; bb:manifestId ?manifest ; bb:provider ?provider ; bb:accepted ?accepted ; bb:injectedAt ?injectedAt .
}
```

## Asserted versus inferred

```sparql
PREFIX dwis: <http://d-wis.org/>
SELECT ?dp ?type ?graph WHERE {
  GRAPH ?graph { ?dp a ?type }
  FILTER(STRSTARTS(STR(?dp), "http://d-wis.org/SmartConnect/mainwellCirculationCommon_pressureStandPipe"))
}
```

Through the HTTP API: the asserted graph is `http://d-wis.org/manifests/{provider}/{name}`, the inferred one
`.../inferred`. Through OPC UA the façade answers the union; `GRAPH` works but the graph names come back
split like any node. See [results and graphs](results-and-graphs.md).

## The vocabulary itself

`vocabulary_search` covers the usual asks. For more, through the HTTP API (the vocabulary graph is
`http://d-wis.org/vocabulary/{version}`, the units and quantities `http://d-wis.org/units/{version}`):

```sparql
PREFIX dwis: <http://d-wis.org/>
SELECT ?unit WHERE { ?unit a dwis:Unit ; dwis:IsUnitForQuantity ?q . ?q a dwis:PressureQuantity . }
```

A unit is declared for the plain quantity (`PressureQuantity`), a data point measures the drilling one
(`PressureDrillingQuantity`); the two share their base quantity, which is what the dimension check compares.

## Running a query against the HTTP API

```bash
curl -G http://localhost:8080/api/v1/sparql --data-urlencode 'query=PREFIX dwis: <http://d-wis.org/> SELECT ?signal WHERE { ?dp a dwis:SPP ; dwis:HasDynamicValue ?signal . }' -H 'Accept: application/sparql-results+json'
```

`Accept: text/csv` for a table to read; `POST` with `Content-Type: application/sparql-query` and the query as
the body for a long one. The service applies a time limit and a row limit (10,000 by default) and sets the
header `DWIS-Truncated: true` when it cut the answer.
