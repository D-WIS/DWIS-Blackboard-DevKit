# The manifest format

The JSON the C# client's `ManifestFile` reads and the semantic service's `POST /manifests/validate` accepts.
Field names are case sensitive. The complete, accepted example is
[standpipe-pressure.manifest.json](../../../examples/manifests/standpipe-pressure.manifest.json); a real one with
254 signals is [smartconnect.manifest.json](../../../examples/manifests/smartconnect.manifest.json).

```json
{
  "ManifestName": "Standpipe pressure example",
  "Provider": { "Name": "DevKitExample", "Company": "D-WIS" },
  "InjectionInformation": {
    "ServerName": null, "EndPointURL": null, "PublishingIntervalInMS": 0.0,
    "InjectedVariablesNamespaceAlias": "Variables",
    "InjectedNodesNamespaceAlias": "Nodes",
    "ProvidedVariablesNamespaceAlias": "ProvidedVariables",
    "InjectedVocabularyNamespaceAlias": "Vocabulary"
  },
  "InjectedVariables": [],
  "InjectedNodes": [ ... ],
  "InjectedReferences": [ ... ],
  "ProvidedVariables": [ ... ],
  "InjectedVocabulary": null
}
```

| Field | Meaning |
|---|---|
| `ManifestName` | A title. With the provider name it makes the manifest id: the name lower-cased, every run of characters other than letters and digits replaced by one hyphen (`Standpipe pressure example` gives `DevKitExample/standpipe-pressure-example`). |
| `Provider.Name` | The provider's name: one word (letters, digits, `_`, `.`, `-`). It prefixes every IRI the manifest creates (`http://d-wis.org/{provider}/...`) and the OPC UA namespace of the provided variables. `Company` is free text. |
| `InjectionInformation` | Keep the four aliases as above; they are the namespace names the references use. `ServerName`, `EndPointURL` and `PublishingIntervalInMS` are informative. |
| `InjectedVariables` | Ignored by this Blackboard (dropped with a warning). Leave `[]`. |
| `InjectedNodes` | The individuals the manifest describes: data points, equipment, locations, the provider's organisation. One object each, below. |
| `InjectedReferences` | The relations between nodes, variables and vocabulary individuals. One object each, below. |
| `ProvidedVariables` | The OPC UA variables the provider will write. One object each, below. |
| `InjectedVocabulary` | A provider's own terms; `null` unless you know you need it. |

## An injected node

```json
{ "TypeDictionaryURI": "SPP", "BrowseName": "standpipePressure#01", "UniqueName": "standpipePressure#01", "DisplayName": "standpipePressure#01", "Fields": null }
```

- `TypeDictionaryURI`: the vocabulary class, by bare name (`SPP`, `MudStandpipe`, `Measurement`) or full IRI. One class per node; this is the node's `rdf:type`. Find it with `vocabulary_search` (`kind: class`).
- `UniqueName`: the node's id within the manifest; the IRI becomes `http://d-wis.org/{provider}/{UniqueName}`. The habit is `{variableId}#01` for the data point of a variable. `BrowseName` and `DisplayName` usually repeat it.
- `Fields`: attribute values (`null` when none).

## A reference

```json
{ "Subject": { "NameSpace": "Nodes", "ID": "standpipePressure#01" },
  "VerbURI": "http://ddhub.no/HasDynamicValue",
  "Object": { "NameSpace": "ProvidedVariables", "ID": "standpipePressure" } }
```

`NameSpace` says where the `ID` lives:

| `NameSpace` | `ID` is | Example |
|---|---|---|
| `Nodes` | the `UniqueName` of an injected node of this manifest | `standpipe` |
| `ProvidedVariables` | the `VariableID` of a provided variable of this manifest | `standpipePressure` |
| `http://ddhub.no/UnitAndQuantity/` | the name of a unit or quantity individual | `Bar`, `PressureDrillingQuantity` |
| `http://ddhub.no/` | a vocabulary term by its full IRI (older manifests, with `BelongsToClass`) | `http://ddhub.no/SPP` |

`VerbURI` is the full IRI of a vocabulary verb (`vocabulary_search` with `kind: verb` gives the IRI, the
domain and the range). `http://d-wis.org/` and `http://ddhub.no/` are read as the same.

## A provided variable

```json
{ "VariableID": "standpipePressure", "Rank": 0, "Dimensions": null, "DataType": "double", "InitialValue": "" }
```

- `VariableID`: letters, digits, `_`, `.`, `-`. The OPC UA node becomes `ns={index};s={provider}.{VariableID}` in the namespace `http://ddhub.no/{provider}/Variables/`; the IRI in the store is `http://d-wis.org/{provider}/Variables/{provider}.{VariableID}`.
- `Rank` 0 and `Dimensions` null for a scalar; `Rank` 1 with `Dimensions` `[n]` for an array.
- `DataType`: `double`, `float`, `int`, `bool`, `string`, `datetime` (the usual is `double`; a validity flag is `bool`).
- `InitialValue`: a string, `""` for none.

A validity flag is a provided variable named `{VariableID}_validitySignal` of type `bool`. Declare it only
to write it from the application under your own name; otherwise the service adds it (info
`validity-flag-added`) and links it to the variable with `IsValidBy`.

## What the Blackboard makes of it

| In the manifest | IRI in the store | On the OPC UA side |
|---|---|---|
| provider `P` | `http://d-wis.org/P/P` (typed by the provider's node when one is given with `IsProvidedBy`) | namespace `http://ddhub.no/P/` |
| node `N` | `http://d-wis.org/P/N` | namespace `http://ddhub.no/P/`, id `N` |
| provided variable `V` | `http://d-wis.org/P/Variables/P.V` | namespace `http://ddhub.no/P/Variables/`, node id `s=P.V` |
| validity flag of `V` | `http://d-wis.org/P/Variables/P.V_validitySignal` | node id `s=P.V_validitySignal` |

Everything a manifest asserts goes into the graph `http://d-wis.org/manifests/{manifestId}`; what the
vocabulary lets the service infer (every superclass of a type, the inverse of a verb, the parent verbs) goes
into `.../inferred`. Queries see both.
