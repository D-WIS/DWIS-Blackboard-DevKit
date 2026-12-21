using System.ComponentModel;
using System.Globalization;
using System.Text.Json;
using DWIS.API.DTO;
using DWIS.Client.ReferenceImplementation.OPCFoundation;
using ModelContextProtocol.Server;
using Opc.Ua;

namespace DWIS.DevKit.Mcp;

/// <summary>
/// The five tools of milestone 6 (Appendix I.3 and I.6, DevKit issue 5): <c>register_query</c> and <c>watch_query</c>
/// (a query registered on the Blackboard, its diffs as they come), <c>read_values</c> and <c>write_values</c> (the
/// live values of the signals with their validity flags), <c>run_conformance</c> (the conformance suite of the Tests
/// repository against an endpoint). The first four go through the unchanged C# client over OPC UA, as the first five
/// tools do (D-38); the suite runs as a process. Every tool answers JSON text; a failure the assistant can act on is
/// <c>{"error": "…"}</c> with the reason.
/// </summary>
[McpServerToolType]
internal sealed class LiveTools
{
    private const int MaxNodes = 500;

    /// <summary>One value to write: the node, the value, the validity flag (true unless said otherwise), the source timestamp (now unless given).</summary>
    public sealed record WriteRequest(
        [property: Description("The OPC UA node id of the provided variable, as inject_manifest answers it (ns=2;s=Provider.variable) or as query answers it (nsu=http://ddhub.no/Provider/Variables/;s=Provider.variable).")] string Node,
        [property: Description("The value: a number, a boolean or a string. It is converted to the type of the node's current value (an integer node takes 3, a double node 3.0).")] JsonElement Value,
        [property: Description("The validity flag written with the value (the boolean node {id}_validitySignal): true by default; false marks the value as not to be trusted.")] bool? Valid = true,
        [property: Description("The source timestamp of the value, ISO 8601; now when left out.")] string? SourceTimestamp = null);

    [McpServerTool(Name = "register_query"), Description("Registers a SPARQL SELECT query on the Blackboard for this session (the DDHubServer.RegisterQuery method, as an application does): the Blackboard keeps it and pushes a diff (rows added, rows removed; for a query with ORDER BY also the full new order of the rows when the order changed) every time a manifest injected, updated or deleted changes its answer. Returns the query's id for watch_query, the node ids of the query and of its diff variable (what an application subscribes to), and the initial diff: the rows that match now, each value a node (its namespace and id) with its OPC UA node id. The same query text registered again returns the existing registration. Use query for a one-off answer, this plus watch_query to see what changes.")]
    public static string RegisterQuery(
        Queries queries,
        [Description("The SPARQL SELECT text; the columns of every row follow its SELECT order.")] string sparql)
    {
        if (string.IsNullOrWhiteSpace(sparql))
        {
            return BlackboardTools.Error("The query text is empty.");
        }

        Queries.Registration registration;
        QueryResultsDiff? initial;
        try
        {
            (registration, initial) = queries.Register(sparql);
        }
        catch (BlackboardUnavailableException e)
        {
            return BlackboardTools.Error(e.Message);
        }
        catch (InvalidOperationException e)
        {
            return BlackboardTools.Error(e.Message);
        }
        catch (Exception e)
        {
            return BlackboardTools.Error($"The registration failed: {e.GetBaseException().Message}");
        }

        return JsonSerializer.Serialize(new
        {
            queryId = registration.Id,
            queryNodeId = registration.QueryNodeId,
            diffNodeId = registration.DiffNodeId,
            registered = initial is not null ? "now" : "already, by an earlier register_query of this session",
            registeredAt = registration.RegisteredAt,
            initial = initial is null ? null : Diff(initial),
            pending = registration.Pending.Count,
        }, BlackboardTools.Json);
    }

    [McpServerTool(Name = "watch_query"), Description("The diffs the Blackboard pushed for a registered query since the last watch_query (or since register_query): each with the rows added and the rows removed, and for a query with ORDER BY an 'ordered' list holding every row in the new order when the order changed (taking out the removed rows and appending the added ones would not give it): replace the rows with that list. When none is waiting, waits up to waitSeconds for the first one and returns what arrived by then; an empty list means nothing changed. Returns the diffs in order and how many are still waiting. Set unregister to release the query on the Blackboard after this call.")]
    public static async Task<string> WatchQuery(
        Queries queries,
        [Description("The query id register_query answered, for example q1.")] string queryId,
        [Description("How long to wait for the first diff when none is waiting, in seconds (default 10, at most 60; 0 returns at once).")] int waitSeconds = 10,
        [Description("True to release the query on the Blackboard after this call (DDHubServer.UnregisterQuery).")] bool unregister = false,
        CancellationToken cancellationToken = default)
    {
        var registration = queries.Find(queryId);
        if (registration is null)
        {
            var known = queries.All.Select(r => r.Id).ToArray();
            return BlackboardTools.Error(known.Length == 0
                ? $"No query '{queryId}' is registered in this session: register_query first."
                : $"No query '{queryId}' is registered in this session; registered: {string.Join(", ", known)}.");
        }

        var wait = TimeSpan.FromSeconds(Math.Clamp(waitSeconds, 0, 60));
        List<QueryResultsDiff> diffs;
        try
        {
            diffs = await Queries.WatchAsync(registration, wait, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return BlackboardTools.Error("The wait was cancelled.");
        }

        bool? released = null;
        if (unregister)
        {
            try
            {
                released = queries.Unregister(registration);
            }
            catch (Exception e)
            {
                return BlackboardTools.Error($"The query was watched but not released: {e.GetBaseException().Message}");
            }
        }

        return JsonSerializer.Serialize(new
        {
            queryId = registration.Id,
            sessionOpen = registration.Client.Connected,
            count = diffs.Count,
            diffs = diffs.Select(Diff),
            pending = registration.Pending.Count,
            receivedSinceRegistration = registration.Received,
            waitedSeconds = diffs.Count == 0 ? wait.TotalSeconds : (double?)null,
            released,
        }, BlackboardTools.Json);
    }

    [McpServerTool(Name = "read_values"), Description("Reads the current values of signals (the OPC UA variables of provided variables) with their timestamps and validity flags, over OPC UA as an application does. Give the node ids (as inject_manifest, query or find_signals answer them), or a provider's name to read every signal it provides, or a SPARQL SELECT whose rows name the signals. Each value comes with its type, its source and server timestamps, its OPC UA status, and the validity flag of the variable (the boolean {id}_validitySignal; null when the node has none).")]
    public static string ReadValues(
        Blackboard blackboard,
        [Description("The node ids to read: ns=2;s=Provider.variable or nsu=http://ddhub.no/Provider/Variables/;s=Provider.variable.")] IList<string>? nodes = null,
        [Description("A provider's name as in its manifest: every signal it provides is read.")] string? provider = null,
        [Description("A SPARQL SELECT; the signals in its rows (the nodes under a .../Variables/ namespace) are read.")] string? sparql = null)
    {
        if ((nodes is null || nodes.Count == 0) && string.IsNullOrWhiteSpace(provider) && string.IsNullOrWhiteSpace(sparql))
        {
            return BlackboardTools.Error("Give the node ids, a provider's name or a SPARQL query.");
        }

        DWISClientOPCF client;
        try
        {
            client = blackboard.Connect();
        }
        catch (BlackboardUnavailableException e)
        {
            return BlackboardTools.Error(e.Message);
        }

        var texts = new List<string>(nodes ?? []);
        string? query = null;
        if (!string.IsNullOrWhiteSpace(provider) || !string.IsNullOrWhiteSpace(sparql))
        {
            try
            {
                query = !string.IsNullOrWhiteSpace(sparql) ? sparql : SignalQuery.Build(null, null, null, provider);
            }
            catch (ArgumentException e)
            {
                return BlackboardTools.Error(e.Message);
            }

            QueryResult? result;
            try
            {
                result = client.GetQueryResult(query);
            }
            catch (Exception e)
            {
                return BlackboardTools.Error($"The query failed: {e.GetBaseException().Message}");
            }

            if (result is null)
            {
                return BlackboardTools.Error("The Blackboard did not answer the query: the SPARQL may be malformed, or the semantic service is down.");
            }

            var found = result.Results.SelectMany(row => row.Items).Where(n => !string.IsNullOrEmpty(n.NameSpace)).ToList();
            var signals = found.Where(n => n.NameSpace.EndsWith("/Variables/", StringComparison.Ordinal)).ToList();
            texts.AddRange((signals.Count > 0 ? signals : found).Select(n => $"nsu={n.NameSpace};s={n.ID}").Distinct());
        }

        if (texts.Count == 0)
        {
            return JsonSerializer.Serialize(new { sparql = query, count = 0, values = Array.Empty<object>() }, BlackboardTools.Json);
        }

        if (texts.Count > MaxNodes)
        {
            return BlackboardTools.Error($"{texts.Count} nodes to read; at most {MaxNodes} in one call.");
        }

        var values = new List<object>();
        foreach (var text in texts.Distinct())
        {
            NodeId node;
            try
            {
                node = Nodes.Parse(client, text);
            }
            catch (ArgumentException e)
            {
                values.Add(new { node = text, error = e.Message });
                continue;
            }

            values.Add(Read(client, node, text));
        }

        return JsonSerializer.Serialize(new { sparql = query, count = values.Count, values }, BlackboardTools.Json);
    }

    [McpServerTool(Name = "write_values"), Description("Writes values to provided variables of the lab-in-a-box, with their validity flags and source timestamps, over OPC UA as a providing application does; then reads them back. For the lab only: a Blackboard with users (credentials set for this server) refuses, since there the provider's own application writes its variables. Give the node ids as inject_manifest answers them. Returns, per node, the value read back, the flag, the timestamps and whether the write took.")]
    public static string WriteValues(
        Blackboard blackboard,
        [Description("The values to write, one per node.")] IList<WriteRequest> values)
    {
        if (values is null || values.Count == 0)
        {
            return BlackboardTools.Error("Give at least one value to write: {node, value, valid?, sourceTimestamp?}.");
        }

        if (Settings.HasCredentials)
        {
            return BlackboardTools.Error("write_values is for the lab-in-a-box: this server carries credentials (BLACKBOARD_USER or BLACKBOARD_CERTIFICATE), so the Blackboard has users and the providing application writes its own variables. Point the server at the lab to try a value.");
        }

        if (values.Count > MaxNodes)
        {
            return BlackboardTools.Error($"{values.Count} values; at most {MaxNodes} in one call.");
        }

        DWISClientOPCF client;
        try
        {
            client = blackboard.Connect();
        }
        catch (BlackboardUnavailableException e)
        {
            return BlackboardTools.Error(e.Message);
        }

        var writes = new List<(ushort NameSpace, string Id, object Value, DateTime SourceTimestamp)>();
        var planned = new List<(string Text, NodeId Node, bool? Valid, DateTime Timestamp)>();
        var answers = new List<object>();
        foreach (var request in values)
        {
            NodeId node;
            object current;
            DateTime timestamp;
            try
            {
                node = Nodes.Parse(client, request.Node);
                if (Nodes.IsValidity(node))
                {
                    throw new ArgumentException($"'{request.Node}' is a validity flag: write the variable and give valid instead.");
                }

                timestamp = request.SourceTimestamp is null
                    ? DateTime.UtcNow
                    : DateTime.Parse(request.SourceTimestamp, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal);
                var before = client.ReadValue(node) ?? throw new ArgumentException($"'{request.Node}' could not be read before the write: no session.");
                if (StatusCode.IsBad(before.StatusCode) && before.Value is null)
                {
                    throw new ArgumentException($"'{request.Node}' answers {StatusCode.LookupSymbolicId(before.StatusCode.Code)} on a read: not a provided variable of a live manifest?");
                }

                current = Nodes.ToWrite(request.Value, before.Value);
            }
            catch (ArgumentException e)
            {
                answers.Add(new { node = request.Node, written = false, error = e.Message });
                continue;
            }
            catch (FormatException e)
            {
                answers.Add(new { node = request.Node, written = false, error = $"The source timestamp '{request.SourceTimestamp}' is not a date: {e.Message}" });
                continue;
            }
            catch (ServiceResultException e)
            {
                answers.Add(new { node = request.Node, written = false, error = $"'{request.Node}' could not be read before the write: {StatusCode.LookupSymbolicId(e.StatusCode)}. Is it a provided variable of a live manifest?" });
                continue;
            }

            writes.Add((node.NamespaceIndex, (string)node.Identifier, current, timestamp));
            if (request.Valid is { } valid)
            {
                var flag = Nodes.Validity(node);
                writes.Add((flag.NamespaceIndex, (string)flag.Identifier, valid, timestamp));
            }

            planned.Add((request.Node, node, request.Valid, timestamp));
        }

        if (writes.Count > 0)
        {
            try
            {
                client.UpdateAnyVariables(writes.ToArray());
            }
            catch (Exception e)
            {
                return BlackboardTools.Error($"The write failed: {e.GetBaseException().Message}");
            }
        }

        foreach (var (text, node, valid, timestamp) in planned)
        {
            var read = Read(client, node, text);
            var after = client.ReadValue(node);
            var took = after is not null && after.SourceTimestamp == timestamp && !StatusCode.IsBad(after.StatusCode);
            answers.Add(new
            {
                node = text,
                written = took,
                wantedSourceTimestamp = timestamp,
                readBack = read,
                validityWritten = valid,
            });
        }

        return JsonSerializer.Serialize(new { count = answers.Count, values = answers }, BlackboardTools.Json);
    }

    [McpServerTool(Name = "run_conformance"), Description("Runs the conformance suite of the DWIS-Blackboard-Tests repository against a Blackboard endpoint and returns its report: the checks C-01 to C-15 (the DDHubServer object and its nine methods, inject, update and delete with their answers, the variables with their validity flags, queries and their diffs, the refusals; C-13 needs a second user and is skipped on the lab), each passed, failed or skipped with its reason. 'Blackboard API 2 compatible' means every check passes. The suite injects its own small manifest and deletes it. It runs as a process: a command named by DWIS_CONFORMANCE_COMMAND, else the suite shipped in this server's image, else the image digiwells/dwis.blackboard.conformance through docker on the lab's network. Takes half a minute or more.")]
    public static async Task<string> RunConformance(
        [Description("The OPC UA endpoint to check. Left out: this server's Blackboard; through docker, a Blackboard on localhost is reached as opc.tcp://realtime:48030 on the lab's network.")] string? endpoint = null,
        [Description("A folder with one folder per manifest holding manifest.json (as vectors/manifests of the DevKit), injected and deleted by the suite besides its own; left out: the suite's own manifest only.")] string? manifests = null,
        [Description("How long to let the suite run, in seconds (default 300, at most 900).")] int timeoutSeconds = 300,
        CancellationToken cancellationToken = default)
    {
        Conformance.Plan plan;
        try
        {
            plan = Conformance.Resolve(endpoint, Settings.BlackboardUrl, Settings.ConformanceCommand, Settings.ConformanceDll, Settings.ConformanceImage, Settings.LabNetwork, Settings.ConformanceEndpoint, File.Exists, Conformance.OnPath);
        }
        catch (InvalidOperationException e)
        {
            return BlackboardTools.Error(e.Message);
        }

        if (!string.IsNullOrWhiteSpace(manifests) && !Directory.Exists(manifests))
        {
            return BlackboardTools.Error($"The manifests folder '{manifests}' is not a folder on this server's machine.");
        }

        Conformance.Report report;
        try
        {
            report = await Conformance.RunAsync(plan, manifests, TimeSpan.FromSeconds(Math.Clamp(timeoutSeconds, 10, 900)), cancellationToken).ConfigureAwait(false);
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            return BlackboardTools.Error($"The suite could not start ({Conformance.Line(plan)}): {e.GetBaseException().Message}");
        }

        var failed = report.Checks.Count(c => c.Outcome == "fail");
        var passed = report.Checks.Count(c => c.Outcome == "pass");
        var skipped = report.Checks.Count(c => c.Outcome == "skip");
        if (report.Checks.Count == 0)
        {
            return BlackboardTools.Error($"The suite answered no check (exit code {report.ExitCode}, {Conformance.Line(plan)}): {report.Summary} {report.Output}".Trim());
        }

        return JsonSerializer.Serialize(new
        {
            endpoint = plan.Endpoint,
            compatible = failed == 0 && !report.TimedOut && report.ExitCode == 0,
            passed,
            failed,
            skipped,
            summary = report.Summary,
            exitCode = report.ExitCode,
            timedOut = report.TimedOut,
            checks = report.Checks,
            ranAs = Conformance.Line(plan),
            route = plan.Route,
            output = report.Output.Length > 0 ? report.Output : null,
        }, BlackboardTools.Json);
    }

    /// <summary>The value of a node with its timestamps, status and validity flag, as the answers carry it.</summary>
    private static object Read(DWISClientOPCF client, NodeId node, string text)
    {
        DataValue? value;
        try
        {
            value = client.ReadValue(node);
        }
        catch (ServiceResultException e)
        {
            return new { node = text, opcUaNodeId = Nodes.Text(node), status = StatusCode.LookupSymbolicId(e.StatusCode), error = $"The node could not be read: {StatusCode.LookupSymbolicId(e.StatusCode)}." };
        }

        if (value is null)
        {
            return new { node = text, opcUaNodeId = Nodes.Text(node), error = "No session with the Blackboard." };
        }

        bool? valid = null;
        if (!Nodes.IsValidity(node))
        {
            try
            {
                valid = client.ReadValue(Nodes.Validity(node))?.Value as bool?;
            }
            catch (ServiceResultException)
            {
                valid = null;
            }
        }

        return new
        {
            node = text,
            opcUaNodeId = Nodes.Text(node),
            value = Nodes.Json(value.Value),
            type = Nodes.TypeName(value.Value),
            sourceTimestamp = value.SourceTimestamp == DateTime.MinValue ? (DateTime?)null : value.SourceTimestamp,
            serverTimestamp = value.ServerTimestamp == DateTime.MinValue ? (DateTime?)null : value.ServerTimestamp,
            status = StatusCode.LookupSymbolicId(value.StatusCode.Code),
            valid,
        };
    }

    private static object Diff(QueryResultsDiff diff)
    {
        var shape = new Dictionary<string, object>
        {
            ["queryId"] = diff.QueryID,
            ["added"] = Rows(diff.Added),
            ["removed"] = Rows(diff.Removed),
        };
        if (diff.Ordered is not null)
        {
            // A query with ORDER BY whose rows moved (decision D-92 of the design repository, the old server's pull
            // request 12): every row in the new order, to replace the rows kept so far. Left out otherwise, as the
            // Blackboard leaves it out of the JSON.
            shape["ordered"] = Rows(diff.Ordered);
        }
        return shape;
    }

    private static object[][] Rows(IEnumerable<QueryResultRow>? rows) =>
        (rows ?? []).Select(row => row.Items.Select(BlackboardTools.Node).ToArray()).ToArray();
}
