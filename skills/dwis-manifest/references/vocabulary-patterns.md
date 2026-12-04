# How a signal is described

The DWIS vocabulary (version 2026-10-14 in the lab; `vocabulary_search` always answers from the version the
Blackboard runs) describes a signal with a few nodes and verbs. The patterns below are what the Blackboard's
own queries and `find_signals` rely on; use them as they are.

## The core pattern: one value

```text
data point  --HasDynamicValue-->         provided variable         (the live value)
   |  a {prototype class}                      |  HasUnitOfMeasure --> uq:{Unit}
   |--IsOfMeasurableQuantity--> uq:{Quantity}
   |--IsLocatedAtEquipment--> equipment node (a {equipment class})
   |--IsProvidedBy--> provider node (optional, a company class)
```

In manifest terms, for a signal `standpipePressure`:

| What | Node or reference |
|---|---|
| the data point | node `standpipePressure#01`, `TypeDictionaryURI` = the prototype class (`SPP`) |
| its live value | reference `Nodes:standpipePressure#01` `HasDynamicValue` `ProvidedVariables:standpipePressure` |
| what it measures | reference `Nodes:standpipePressure#01` `IsOfMeasurableQuantity` `http://ddhub.no/UnitAndQuantity/:PressureDrillingQuantity` |
| its unit | reference `ProvidedVariables:standpipePressure` `HasUnitOfMeasure` `http://ddhub.no/UnitAndQuantity/:Bar` |
| where it is measured | node `standpipe` typed `MudStandpipe`; reference `Nodes:standpipePressure#01` `IsLocatedAtEquipment` `Nodes:standpipe` |

The unit goes on the **provided variable**, the quantity on the **data point**: the service checks that the
unit's SI dimension matches the quantity's (`unit-quantity-dimension`), so `Bar` with `PressureDrillingQuantity`
passes and `Kilogram` with it is an error.

## Finding the terms

`vocabulary_search` answers from the Blackboard's own vocabulary; search, do not guess:

| Need | Search | Expect |
|---|---|---|
| the prototype class | the usual signal name or its words, `kind: class` (`SPP`, `WOB`, `hook load`, `FlowRateIn`); a name whose words run together comes first (`top drive` gives `TopDrive`) | a class whose parents include `dwis:PrototypeData`; its definition starts with "Prototype signal for" |
| the quantity | `kind: individual`, a word of the quantity (`pressure`, `force`, `length`) | `uq:...DrillingQuantity` or `uq:...StandardQuantity`; the parents are the quantity's classes under `dwis:MeasurableQuantity` |
| the unit | `kind: individual`, the unit's name (`bar`, `newton`, `metre`) | `uq:Bar`, `uq:Newton`, `uq:Metre`; the parents are the unit's classes under `dwis:Unit` |
| the equipment class | `kind: class`, the equipment's name (`standpipe`, `top drive`, `drawworks`) | a class under `dwis:DrillingEquipment` (or another equipment family) |
| a verb | `kind: verb` | the IRI, its domain (what the subject must be) and range (what the object must be) |

A term found by a word of its definition rather than its name is listed after the name matches. Short common
words (`in`, `of`, `rate`) match many definitions: search the name's words first, add a word of the definition
only to narrow, and raise `limit` when `more` is true.

## More than one value, and other kinds of data points

- **Several signals of the same kind** (two standpipe pressures): one data point node and one provided
  variable each, the same equipment node when it is the same equipment.
- **A derived or computed value** (not a measurement): type the data point by its prototype class as
  usual; add `DerivedMeasurement` or `ComputedData` as the kind only when the user says so and the
  vocabulary has the class (`vocabulary_search`). One `TypeDictionaryURI` per node: the other kind goes in a
  `BelongsToClass` reference (deprecated, but accepted with an info).
- **Mechanical or physical location** (a downhole sensor on the BHA, an angle against the high side): nodes
  typed `BHAMechanicalLogicalElement`, `GravityHighSideAngleLocation`, ...; verbs `IsMechanicallyLocatedAt`,
  `IsPhysicallyLocatedAt`. The `smartconnect-26` part of the Tests fixtures shows them.
- **The provider's organisation**: a node typed by the company class (`OdfjellDrilling`, a subclass of
  `DrillingContractor`) and `IsProvidedBy` from each data point. Optional; the service already ties every node
  to the provider.
- **Static parameters** (a constant such as a pipe diameter) are data points without `HasDynamicValue`,
  with the value in `Fields`; ask before using them, the usual case is a live value.

## Checking a pattern

`validate_manifest` runs the whole vocabulary check: unknown classes and verbs, domains and ranges, the
unit against the quantity, the SHACL shapes of the vocabulary project. The lab's policy softens to a warning
what the current vocabulary makes too strict (domain and range hints, the disjointness of `DataType` and
`DrillingDataPoint`, the unit shape on validity flags); see [validation findings](validation-findings.md).
