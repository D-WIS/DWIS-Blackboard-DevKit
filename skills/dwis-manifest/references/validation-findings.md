# Reading a validation report

`validate_manifest` (and `inject_manifest` through the injection result) answers the report of the semantic
service:

```json
{
  "manifestId": "DevKitExample/standpipe-pressure-example",
  "accepted": true,
  "vocabularyVersion": "2026-10-14",
  "counts": { "errors": 0, "warnings": 1, "infos": 1 },
  "findings": [
    { "stage": "preprocessing", "severity": "warning", "code": "shacl",
      "message": "A DrillingSignal must have exactly one HasUnitOfMeasure.@en",
      "focus": "http://d-wis.org/DevKitExample/Variables/DevKitExample.standpipePressure_validitySignal",
      "path": "http://d-wis.org/HasUnitOfMeasure", "source": "http://d-wis.org/shapes/DrillingSignalShape" },
    { "stage": "preprocessing", "severity": "info", "code": "validity-flag-added",
      "message": "Validity flag 'standpipePressure_validitySignal' added for variable 'standpipePressure'.", "focus": "standpipePressure" }
  ],
  "live": { "core": true, "rest": true }
}
```

- `accepted`: true when the whole manifest would go live. With one error the manifest still goes live
  **core-only** (`live.core` true, `live.rest` false): the provider, the variables, the validity flags and
  the data points, nothing else; the rest waits in quarantine. Fix until `counts.errors` is 0.
- `focus` is the node the finding is about (its IRI in the store; the `UniqueName` or `VariableID` is the
  last segment), `path` the verb or attribute, `value` the object, `source` the SHACL shape when one.
- The levels come from the vocabulary rules and the policy file of the Blackboard; the lab's policy is
  `validation-policy.json` next to the vocabulary in the Tests repository. The same manifest can be an error
  on a Blackboard with a stricter policy: say so when the user targets another one.

## The codes and the fix

| Code | Means | Fix |
|---|---|---|
| `unknown-class` | a `TypeDictionaryURI` (or a `BelongsToClass` object) is not in the vocabulary | `vocabulary_search` the name; check the spelling and case (`SPP`, not `Spp`); use the class, not the individual |
| `unknown-verb` | a `VerbURI` is not a verb of the vocabulary | `vocabulary_search` with `kind: verb`; the IRI is `http://ddhub.no/{Name}` (or `http://d-wis.org/`) |
| `unknown-attribute` | a field name is not an attribute of the vocabulary | `vocabulary_search` with `kind: attribute` |
| `unknown-namespace-alias` | a reference uses a `NameSpace` the manifest does not declare | `Nodes`, `ProvidedVariables`, `http://ddhub.no/UnitAndQuantity/` or `http://ddhub.no/`; match the aliases of `InjectionInformation` |
| `dangling-reference` | a reference names a node, variable or individual that does not exist | the `ID` must be a `UniqueName`, a `VariableID`, a unit or quantity name, or a class; a typo is the usual cause |
| `incomplete-reference` | a reference has an empty subject, verb or object | fill it in or drop it |
| `domain-mismatch` | the subject of a verb is not of the class the verb expects (a warning in the lab) | type the subject with a class the verb's domain covers; `vocabulary_search` the verb shows the domain |
| `range-mismatch` | the object of a verb is not of the class the verb expects (a warning in the lab) | the unit goes on the variable, the quantity on the data point, the equipment node must be typed |
| `functional-conflict` | a verb that allows one value has two for the same subject | one `IsOfMeasurableQuantity`, one `HasUnitOfMeasure` per subject |
| `disjoint-classes` | a node is typed with two classes the vocabulary declares disjoint (a warning in the lab: `DataType` and `DrillingDataPoint`) | keep the prototype class as the type; drop the extra `BelongsToClass` when the user does not need it |
| `shacl` | a shape of the vocabulary project failed; `source` names it and `message` says what it wants | `DrillingSignalShape`: a unit on every signal (a warning in the lab for validity flags, which have none); `DrillingDataPointShape`: a quantity on every data point |
| `unit-quantity-dimension` | the unit's SI dimension is not the quantity's (`Kilogram` for a pressure) | pick the unit for the quantity: `vocabulary_search` the unit, read its parents |
| `belongs-to-class-used` | the manifest types nodes with `BelongsToClass` (deprecated; info) | prefer `TypeDictionaryURI`; harmless otherwise |
| `validity-flag-added` | a provided variable had no validity flag; `{id}_validitySignal` was added (info) | nothing; declare the flag yourself only to write it under your own name |
| `injected-variable-dropped`, `reference-to-injected-variable` | `InjectedVariables` are not supported; they and references to them are dropped (warning) | move them to `ProvidedVariables` or drop them |
| `name-characters-replaced` | a name carried a character an IRI cannot (a blank, `<`, `{`); stored with underscores (info) | rename to letters, digits, `_`, `.`, `-` so that the OPC UA node id and the IRI are what you expect |

The catalogue the service itself tests against is `src/DWIS.Semantic.Validation/README.md` of the
[DWIS-Blackboard-Semantic](https://github.com/D-WIS/DWIS-Blackboard-Semantic) repository; when a code is not
listed here, read it there.
