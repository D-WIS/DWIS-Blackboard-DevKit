---
name: dwis-advisor-ready
description: Make an advisor or any application Blackboard-ready, publishing or consuming DWIS Blackboard signals with the C# client. Use it when asked to connect an application to the Blackboard, to make it find its input signals, publish its outputs as provided variables with validity flags, subscribe to signals or registered queries, or handle reconnection; also to review such code. Works with the dwis-blackboard MCP server (find_signals, validate_manifest, inject_manifest, register_query, watch_query, read_values, write_values) and with the dwis-manifest and dwis-query skills.
---

# Making an application Blackboard-ready

An **advisor** is an application that reads rig signals, computes something (a recommendation, a derived
value, a state) and publishes it. On the DWIS Blackboard it is a **consumer** of other providers' signals
and a **provider** of its own. Both sides go through one OPC UA session with the real-time process, using
the unchanged C# client `DWIS.Client.ReferenceImplementation.OPCFoundation` (2.2.56 on nuget.org): the
Blackboard answers queries about what is live, and the live values are OPC UA variables.

Read [the advisor lifecycle](references/advisor-lifecycle.md) for the eight steps and what each needs, and
[the C# client API](references/csharp-client-api.md) for the calls, what they return and what they do not
check. The worked example is [examples/advisor](../../examples/advisor/Program.cs): a small advisor that
publishes the mean of the standpipe pressures it receives, with its validity flag, against the lab-in-a-box
(`dotnet run --project examples/advisor -- --seconds 30`); the lab tests run it.

## How to work

1. **Name the inputs and the outputs** with the user: for each input, what it measures (the prototype class:
   `SPP`, `HookLoad`, `ROP` ...), which provider if it matters, how fresh it must be; for each output, what it
   is, its unit, how often it is written. Find the classes with `vocabulary_search`, never from memory.
2. **Check the inputs exist** on the Blackboard the application targets: `find_signals` with the prototype
   class (and the provider) answers the signals with their OPC UA node ids; `read_values` shows their current
   values and validity flags. No signal yet is normal in the lab: inject the provider's manifest
   (`examples/manifests/smartconnect.manifest.json` for rig signals) or write one with `dwis-manifest`.
3. **Write the output manifest** with the `dwis-manifest` skill: one provided variable per output, its data
   point typed by the right class, quantity, unit and equipment. Validate with `validate_manifest`. The
   advisor injects this manifest itself at start-up (step 3 of the lifecycle); keep the JSON next to the
   code or build it in code as the example does. Try it once from the assistant with `inject_manifest`.
4. **Write the code** along the lifecycle: connect, find inputs by query, inject, register the query,
   subscribe, write with the validity flag and a source timestamp, reconnect, leave. Start from the example;
   the API reference says which call does what.
5. **Try it against the lab**: run the application, then from the assistant `write_values` on an input
   signal (the lab only) and `read_values` on the output; `register_query` on the output's class before the
   application starts shows its manifest arriving as a diff. On a production Blackboard the application's
   identity must be bound to its provider name (Appendix E.3 of the design): a write or an inject refused
   with `BadUserAccessDenied` is that binding missing, not the code.

## Rules that save a round trip

- One session, kept for the application's life. The client opens it in its constructor; check `Connected`
  before the first call and keep checking it: a dropped session is reopened with `TryReconnect()`, and the
  subscriptions and the registered queries go with the old session, so make them again.
- Inject at every start. The same manifest (same provider and name) injected again replaces the live one,
  so a restart is harmless; the answer maps each provided variable to the OPC UA node the application writes.
- Write the value and its validity flag together, with the source timestamp of the value
  (`UpdateProvidedVariables` takes the variable ids of the manifest, the flag is `{id}_validitySignal`).
  Set the flag false when the output cannot be trusted (stale input, a failed computation) rather than
  stopping the writes: a consumer reads the flag, and a value that stops coming says nothing.
- Consume only valid inputs: read the input's flag with its value, or subscribe to both.
- Find inputs by what they are (a query by prototype class, quantity, equipment or provider), not by node
  id: node ids are the provider's and change when a provider re-injects on another server. Register that
  query to learn of inputs that appear or go while the application runs.
- Do not poll the diff variable or the signals yourself: the client subscribes (`Subscribe`, `RegisterQuery`)
  and calls back; the data subscription's intervals are set with `ConfigureDataSubscription`.
- The lab profile needs no credentials. The production profile (the client's credentials branch, not yet released; 2.2.56 and 2.2.57 connect anonymously) takes
  them from `BLACKBOARD_USER`, `BLACKBOARD_PASSWORD_FILE`, `BLACKBOARD_CERTIFICATE`, `BLACKBOARD_CERTIFICATE_KEY`
  and `BLACKBOARD_TRUST`; write the code so that nothing changes but the environment.
- A CONFIG file of the DDBot toolkit (its `model-dwis-config` skill, [DWIS.DDBot-toolkit](https://github.com/D-WIS/DWIS.DDBot-toolkit))
  describes signals for a model; the manifest the Blackboard accepts comes from `dwis-manifest`.
