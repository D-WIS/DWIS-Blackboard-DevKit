---
name: dwis-client-implementation
description: Implement a DWIS Blackboard client in another language or OPC UA stack (Python, Java, C++, Rust, Go, or a bare OPC UA client), or fix one. Use it when asked how a client talks to the Blackboard, what the DDHubServer methods take and answer, how to find the object and its methods, how to inject a manifest, run or register a query, read or write a signal from a language other than C#, how to authenticate against a production Blackboard, or how to prove a client works. Works with the dwis-blackboard MCP server (query, read_values, run_conformance) and the API page and test vectors of the DevKit.
---

# Implementing a Blackboard client

The Blackboard API 2 is nine OPC UA method calls on one object, plus plain OPC UA reads, writes and
subscriptions on the variables they create. Any OPC UA client library does it; nothing of DWIS is needed on
the client side but the JSON shapes. Read [the protocol](references/protocol.md) for the object, the
methods, the node ids, the namespaces and the security, and [the pitfalls](references/pitfalls.md) for
what went wrong in the clients written so far. The exact JSON of every method, recorded from the Rig
Edition, is [the API page](../../docs/api.md); the recordings and the manifest library with the expected
reports are [the test vectors](../../vectors/README.md).

The worked example is [examples/python-client/blackboard_client.py](../../examples/python-client/blackboard_client.py)
(asyncua, 200 lines): finds `DDHubServer` by browse name, injects a manifest, refreshes the namespace table,
resolves a query, reads the signals with their validity flags, and optionally registers the query and
watches its diffs. `python -m pip install asyncua`, then
`python examples/python-client/blackboard_client.py --manifest examples/manifests/standpipe-pressure.manifest.json`
against the lab-in-a-box; the pull request workflow runs it.

## How to work

1. **Pick the OPC UA library** of the language (asyncua for Python, Eclipse Milo for Java, open62541 or the
   OPC Foundation stack for C++ and .NET). The client needs: a session with security `None` and anonymous
   (the lab) or `SignAndEncrypt` with a user name or a certificate (production); browse; call method; read;
   write; a subscription with data-change notifications. No events, no alarms, no history.
2. **Find the object** by browse name: the child `DDHubServer` of `Objects`, its methods as its children
   by their names. Never hard-code a namespace index or a node id: they are the server's.
3. **Implement the calls** one by one against the lab, checking each answer against the API page: `Inject`
   first (the example manifest), then `ResolveQuery`, then a read of a signal, then `RegisterQuery` with the
   subscription to the diff variable, then the rest. The MCP server's `query` and `read_values` show what the
   Blackboard answers the C# client for the same input, so a difference is in the new client.
4. **Prove it** with the conformance suite (`run_conformance`, or the image
   `digiwells/dwis.blackboard.conformance`): it checks the server, not the client, but a client that passes
   the same manifests and queries through its own calls and gets the suite's answers is right. Against the
   old DDHub server the vectors in `vectors/old-server/` say what it answered for the same manifest and query.
5. **Document** the credentials the client takes (the C# client's variable names of the protocol reference
   are the convention) and that `Register` and `Resolve` answer `BadNotSupported` on the Rig Edition.

## Rules that save a round trip

- Every input is a **one-element string array** (`String[]` with the JSON or SPARQL text), never a scalar
  string; every output is a scalar string (JSON) or boolean. `GetResources` takes nothing.
- After an `Inject`, **re-read the namespace table** (`NamespaceArray`, `i=2255`): the provider's namespaces
  `http://ddhub.no/{provider}/Variables/` and `http://ddhub.no/{provider}/` are new to the session, and the
  node ids in the answer use their indexes.
- A query answers nodes as `{ "NameSpace": "<URI>", "ID": "<id>" }`: the OPC UA node id is `nsu=<URI>;s=<id>`,
  or `ns=<index>;s=<id>` with the session's index for that URI. A signal is a node under a `.../Variables/`
  namespace; its validity flag is `<id>_validitySignal` in the same namespace.
- The diff variable of a registered query is `QueryResultID` of the initial diff (`ns=..;s=QueryDiff...`), not
  the method's second output (`QueryID`, the query object); subscribe to the variable, parse each value as a
  `QueryResultsDiff`, ignore an empty one. `UnregisterQuery` with the same text releases it.
- Keep the manifest's provider name and manifest name stable: they are the manifest's identity, and the same
  pair injected again replaces the live manifest.
- Status codes mean something: `BadInvalidArgument` is a text that is not what the method takes (a manifest
  the service refused, a query that is not a `SELECT`), `BadNotSupported` the acquisition methods,
  `BadUserAccessDenied` an identity not bound to the provider (production), `BadServiceUnsupported` or
  `BadTimeout` the semantic side unavailable.
- CONFIG files of the DDBot toolkit (its `model-dwis-config` skill, [DWIS.DDBot-toolkit](https://github.com/D-WIS/DWIS.DDBot-toolkit))
  are not manifests: a client sends manifests; `dwis-manifest` writes them.
