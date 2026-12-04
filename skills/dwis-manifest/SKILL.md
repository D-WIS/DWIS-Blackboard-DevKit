---
name: dwis-manifest
description: Write, check or fix a DWIS Blackboard manifest, the JSON file an application injects to describe its drilling signals (data points, quantities, units, equipment, provided variables) with the DWIS vocabulary. Use it when asked to describe signals for the Blackboard, to turn a list of signals into a manifest, to read a validation report, or to repair a manifest that is refused or warned about. Works with the dwis-blackboard MCP server (vocabulary_search, validate_manifest, inject_manifest) and the lab-in-a-box.
---

# DWIS manifest

A manifest is the JSON file an application (a "provider") injects into the Blackboard. It declares the
**provided variables** (the OPC UA variables the provider will write, the live values) and describes them with
the DWIS vocabulary: for each value a **data point** typed by a prototype class (`SPP`, `WOB`, `HookLoad` ...),
the **quantity** it measures, the **unit** of the variable, the **equipment** it sits at. Once accepted, the
manifest goes live: the data points answer SPARQL queries and the provided variables exist as OPC UA nodes.

Read before writing: [the manifest format](references/manifest-format.md) (every field) and
[the vocabulary patterns](references/vocabulary-patterns.md) (how a signal is described). Start from the
worked example [standpipe-pressure.manifest.json](../../examples/manifests/standpipe-pressure.manifest.json):
one provided variable, fully described, accepted with no error.

## The loop

1. **List the signals** with the user: for each, a short id (letters, digits, `_`, `.`, `-`; it becomes part
   of the OPC UA node id), what it measures, its unit, where it is measured, how often it is written.
2. **Find the vocabulary terms** with the `vocabulary_search` tool of the MCP server, never from memory:
   the prototype class (`vocabulary_search` with the signal's usual name, `kind: class`, for example
   `SPP`, `standpipe`, `hook load`), the quantity (`kind: individual`, for example `pressure`), the unit
   (`kind: individual`, for example `bar`), the equipment class (`kind: class`). Every answer carries the
   definition and the ancestors: a prototype class descends from `dwis:PrototypeData`, a quantity individual
   is typed by a quantity class under `dwis:MeasurableQuantity`, a unit individual by a unit class under
   `dwis:Unit`.
3. **Write the manifest** from the example: one provided variable per signal, one data point node per
   signal with the five references of the patterns file, one node per piece of equipment, shared.
4. **Validate** with `validate_manifest` (the file path or the JSON). Read `accepted`, `counts` and every
   finding; [validation findings](references/validation-findings.md) says what each code means and the fix.
   Repeat until `accepted` is true and `counts.errors` is 0. Warnings that the policy of the lab leaves
   (the validity flag without a unit, a domain or range hint) are fine; say so to the user instead of
   working around them.
5. **Inject** with `inject_manifest` when the user wants the manifest live in the lab; the answer maps each
   provided variable to the OPC UA node the application writes to. Injecting the same manifest again is
   accepted again (the live one is replaced).

## Rules that save a round trip

- Both IRI prefixes work on input: `http://ddhub.no/` (what the existing manifests and the OPC UA side use)
  and `http://d-wis.org/` (the canonical one in the store). Write the one the user's other manifests use;
  the example uses `http://ddhub.no/`.
- A class is named in `TypeDictionaryURI` by its bare name (`SPP`); a unit or quantity in a reference is the
  individual `http://ddhub.no/UnitAndQuantity/` plus the name (`Bar`, `PressureDrillingQuantity`), not the class.
- Do not add `BelongsToClass` references to type a node: `TypeDictionaryURI` is the type. `BelongsToClass`
  still works (older manifests use it) but is reported as deprecated.
- Every provided variable gets a validity flag `{id}_validitySignal` (a boolean the provider writes, true when
  the value can be trusted). Leave it out: the service adds it and reports an info `validity-flag-added`.
- `InjectedVariables` is ignored by this Blackboard: leave it empty.
- Provider name and manifest name make the manifest's id (`{provider}/{name made safe for a path}`);
  the same pair again replaces the live manifest. Pick them once and keep them.
- A CONFIG file (the DDBot toolkit's intermediate format) is not a manifest. To model signals as a CONFIG
  first, use the `model-dwis-config` skill of the [DDBot toolkit](https://github.com/D-WIS/DWIS.DDBot-toolkit);
  this skill writes the manifest the Blackboard accepts.
