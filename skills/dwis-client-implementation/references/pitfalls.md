# Pitfalls: what went wrong in the clients so far

Appendix A.11 of the design reviewed the clients of [DWIS-Blackboard-Clients](https://github.com/D-WIS/DWIS-Blackboard-Clients)
(May 2026). Each line below cost someone a day.

| Pitfall | What happened | Do instead |
|---|---|---|
| Wrong method node ids | the Python 0.1 and Java clients called `s=ResolveQueryMethodName` (the C# constant's *name*) instead of `s=ResolveQuery`; every call failed with `BadNodeIdUnknown` | browse `DDHubServer` and take the method nodes by browse name; never type a node id |
| Namespace index hard-coded | the C# client 2.2.x built every node id with `ns=2` (the old server's table); on another server the index is another | find the object by browse name (D-57); map URIs to indexes with the session's `NamespaceArray` |
| Stale namespace table | after `Inject` the provider's namespaces exist but the session's cached table does not have them: `GetNamespaceIndex` fails or maps to the wrong index | re-read `NamespaceArray` after every `Inject` (and when a URI is unknown) |
| Scalar input | the method was called with one string instead of a one-element string array: `BadInvalidArgument` or `BadTypeMismatch` | pass `String[]` with one element, always |
| `QueryID` taken for the diff variable | the second output of `RegisterQuery` is the query *object*; subscribing to it gives nothing | subscribe to `QueryResultID` of the initial diff JSON (`ns=..;s=QueryDiff...`) |
| Polling the diff | the C# client 2.2.56 reads the diff variable every 100 ms | a monitored item on the diff variable; parse each notification as `QueryResultsDiff`, skip an empty one |
| Header case | `VariablesHeader` comes upper-cased (`SIGNAL` for `?signal`): a client matching the names as written found nothing | match case-insensitively, or go by position (`SELECT` order) |
| `SELECT *` | the header is then the store's order, not yours | `SELECT` named variables |
| Prefix confusion | queries with `http://d-wis.org/` and answers with `http://ddhub.no/` in the same program, compared as strings | treat the two as the same IRI root; compare the id and the part after the root |
| Write of the wrong type | a provided variable declared `double` written with an integer: `BadTypeMismatch`, silently dropped by `UpdateProvidedVariables` (it answers true anyway) | convert to the declared `DataType`; check the write's status code, or read back |
| Validity flag forgotten | the value was written, the flag never: consumers saw a value marked `true` from the initial value | write the flag with the value; the flag is `{id}_validitySignal` in the same namespace |
| Manifest identity | a new manifest name on every start: the Blackboard filled with dead manifests | one provider name and one manifest name per application, kept; the same pair replaces |
| Acquisition files | `Register` and `Resolve` ported from the old server: `BadNotSupported` on the Rig Edition | queries and subscriptions |
| Security `None` in production | the client offered only the unsecured endpoint and could not connect | `SignAndEncrypt` with a user or a certificate; read the `BLACKBOARD_*` variables |
| The session's queries | registered queries and subscriptions were expected to survive a reconnect | register and subscribe again after a reconnect; the diff variable is per session |
| Checked exceptions (Java) | the Milo client did not compile: `ensureQuerySubscription` threw checked exceptions it did not declare | handle `UaException` and `ExecutionException` where Milo's futures are joined |
| Blocking the callback thread | a synchronous call made from inside a data-change callback dead-locked the session | hand the notification to a queue and work on another thread (the Python client's `_enqueue`) |

When the answer differs from the API page, ask the MCP server the same thing (`query`, `read_values`,
`inject_manifest`): what it answers is what the C# client gets from the same Blackboard, so the difference
is in the new client or in its input.
