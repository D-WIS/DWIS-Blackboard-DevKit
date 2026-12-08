#!/usr/bin/env python3
"""A DWIS Blackboard client in Python, the worked example of the dwis-client-implementation skill (Appendix I.4).

It does what a client in any language does, with the plain OPC UA library asyncua (opcua-asyncio) and nothing of DWIS:

  1. open an OPC UA session (anonymous on the lab profile; credentials for the production profile, see the skill)
  2. find the DDHubServer object under Objects by its browse name, and its nine methods as its children (D-57)
  3. call Inject with a manifest: the input is a one-element string array, the output the ManifestInjectionResult JSON
  4. refresh the namespace table: the injection created the provider's namespaces, their indexes are new to the session
  5. call ResolveQuery: the QueryResult JSON, every value a node (namespace URI and id) to read or subscribe to
  6. read a signal and its validity flag by node id
  7. optionally RegisterQuery, subscribe to the diff variable for a while, then UnregisterQuery

Run against the lab-in-a-box:
  python -m pip install asyncua
  python examples/python-client/blackboard_client.py --manifest examples/manifests/standpipe-pressure.manifest.json
Options: --endpoint opc.tcp://localhost:48030 (or BLACKBOARD_URL), --query FILE (a SPARQL file; by default the signals
of the manifest's provider), --watch-seconds N (register the query and watch its diffs for N seconds). The result is
printed as one JSON document; the exit code is 0 when the manifest was accepted and the query answered.
"""
import argparse
import asyncio
import json
import os
import sys

from asyncua import Client, ua

METHODS = ["Inject", "Update", "Delete", "Register", "Resolve", "RegisterQuery", "UnregisterQuery", "ResolveQuery", "GetResources"]


async def find_server(client):
    """The DDHubServer object under Objects, found by browse name whatever its namespace, with its methods by name."""
    server = None
    for child in await client.nodes.objects.get_children():
        if (await child.read_browse_name()).Name == "DDHubServer":
            server = child
            break
    if server is None:
        raise SystemExit("no DDHubServer object under Objects: not a Blackboard endpoint")
    methods = {}
    for child in await server.get_children():
        name = (await child.read_browse_name()).Name
        if name in METHODS:
            methods[name] = child
    missing = [m for m in METHODS if m not in methods]
    if missing:
        raise SystemExit(f"DDHubServer lacks the method(s) {', '.join(missing)}")
    return server, methods


async def call(server, methods, name, text=None):
    """One method call: the input as a one-element string array, the outputs as asyncua returns them (one value, or a list)."""
    args = [] if text is None else [ua.Variant([text], ua.VariantType.String)]
    try:
        return await server.call_method(methods[name], *args)
    except ua.UaStatusCodeError as error:
        # The Blackboard refuses with a status: BadInvalidArgument for a text that is not what the method takes,
        # BadNotSupported for Register and Resolve, BadUserAccessDenied when the user may not write the provider.
        return {"status": error.code.name if hasattr(error.code, "name") else str(error)}


def node_id_text(node):
    """A node of a query answer as the node id text the session can read: nsu=<namespace>;s=<id>."""
    return f"nsu={node['NameSpace']};s={node['ID']}"


async def read_signal(client, namespace, identifier):
    """A signal's value with its timestamps and status, and its validity flag {id}_validitySignal, by expanded node id."""
    index = await client.get_namespace_index(namespace)
    value = await client.get_node(ua.NodeId(identifier, index)).read_data_value()
    flag = None
    try:
        flag = await client.get_node(ua.NodeId(f"{identifier}_validitySignal", index)).read_value()
    except ua.UaStatusCodeError:
        pass
    return {
        "opcUaNodeId": f"ns={index};s={identifier}",
        "value": value.Value.Value,
        "sourceTimestamp": value.SourceTimestamp.isoformat() if value.SourceTimestamp else None,
        "status": getattr(value.StatusCode, "name", str(value.StatusCode)) if value.StatusCode is not None else "Good",
        "valid": flag,
    }


async def watch(client, server, methods, sparql, seconds):
    """RegisterQuery: the initial diff and the diff variable; the variable monitored for a while; UnregisterQuery."""
    outputs = await call(server, methods, "RegisterQuery", sparql)
    if isinstance(outputs, dict):
        return outputs
    initial = json.loads(outputs[0])
    diffs = []

    class Handler:
        def datachange_notification(self, node, value, data):
            if value:
                diff = json.loads(value)
                if diff.get("Added") or diff.get("Removed"):
                    diffs.append(diff)

    # QueryResultID is the diff variable (ns=<index>;s=QueryDiff...), the session's own; QueryID (the second output) is the query object.
    variable = client.get_node(initial["QueryResultID"])
    subscription = await client.create_subscription(200, Handler())
    await subscription.subscribe_data_change(variable)
    await asyncio.sleep(seconds)
    await subscription.delete()
    released = await call(server, methods, "UnregisterQuery", sparql)
    return {"queryNodeId": outputs[1], "diffNodeId": initial["QueryResultID"], "initial": initial, "diffs": diffs, "released": released}


async def main():
    parser = argparse.ArgumentParser(description=__doc__.split("\n", 1)[0])
    parser.add_argument("--endpoint", default=os.environ.get("BLACKBOARD_URL") or "opc.tcp://localhost:48030")
    parser.add_argument("--manifest", required=True, help="the manifest file to inject")
    parser.add_argument("--query", help="a SPARQL file to resolve; by default the signals of the manifest's provider")
    parser.add_argument("--watch-seconds", type=int, default=0, help="register the query and watch its diffs for that long")
    options = parser.parse_args()

    with open(options.manifest, encoding="utf-8") as file:
        manifest_text = file.read()
    provider = json.loads(manifest_text)["Provider"]["Name"]
    if options.query:
        with open(options.query, encoding="utf-8") as file:
            sparql = file.read().strip()
    else:
        sparql = ("PREFIX dwis: <http://d-wis.org/> SELECT ?signal ?dataPoint WHERE { ?dataPoint dwis:HasDynamicValue ?signal . "
                  f'FILTER(STRSTARTS(STR(?dataPoint), "http://d-wis.org/{provider}/")) }}')

    result = {"endpoint": options.endpoint, "provider": provider}
    # A long timeout: Inject answers once the semantic service has described the manifest, seconds for a large one.
    async with Client(url=options.endpoint, timeout=120) as client:
        server, methods = await find_server(client)
        result["ddhubServer"] = server.nodeid.to_string()

        # Inject: the answer maps each provided variable to the OPC UA node the provider writes.
        injected = await call(server, methods, "Inject", manifest_text)
        if isinstance(injected, dict):
            result["inject"] = injected
            print(json.dumps(result, indent=2))
            return 1
        injection = json.loads(injected)
        result["inject"] = {
            "success": injection.get("Success"),
            "providedVariablesNamespace": injection.get("ProvidedVariablesNamespace"),
            "providedVariables": [
                {"id": m["ManifestItemID"], "opcUaNodeId": f"ns={m['InjectedID']['NameSpaceIndex']};s={m['InjectedID']['ID']}"}
                for m in injection.get("ProvidedVariables") or []
            ],
        }

        # The namespace table has grown: read it again before turning namespace URIs into indexes.
        namespaces = await client.get_namespace_array()
        result["namespaces"] = len(namespaces)

        # ResolveQuery: the rows, every value a node split into its namespace URI and its id.
        resolved = await call(server, methods, "ResolveQuery", sparql)
        if isinstance(resolved, dict):
            result["query"] = resolved
            print(json.dumps(result, indent=2))
            return 1
        answer = json.loads(resolved)
        rows = answer.get("Results") or []
        result["query"] = {"variables": answer.get("VariablesHeader"), "count": len(rows), "rows": [[node_id_text(n) for n in row["Items"]] for row in rows]}

        # Read the signals the rows name (the nodes under a .../Variables/ namespace), with their validity flags.
        signals = {(n["NameSpace"], n["ID"]) for row in rows for n in row["Items"] if n["NameSpace"].endswith("/Variables/")}
        result["signals"] = [await read_signal(client, namespace, identifier) for namespace, identifier in sorted(signals)]

        if options.watch_seconds > 0:
            result["watch"] = await watch(client, server, methods, sparql, options.watch_seconds)

    print(json.dumps(result, indent=2, default=str))
    return 0 if result["inject"].get("success") and result["query"]["count"] > 0 else 1


if __name__ == "__main__":
    sys.exit(asyncio.run(main()))
