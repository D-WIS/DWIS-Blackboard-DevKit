using System.Diagnostics;
using System.Text.Json;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace DWIS.DevKit.Mcp.Tests;

/// <summary>
/// T-DEV-1 to T-DEV-4 (test plan G, R-DEV-1 to R-DEV-4) against the lab-in-a-box: the server is started over stdio
/// as an assistant starts it (<c>dotnet DWIS.DevKit.Mcp.dll</c> next to this assembly) and its tools are called
/// through the SDK's client. Skipped unless <c>DWIS_REALTIME_ENDPOINT</c> names the real-time process of a running
/// lab (<c>lab/lab.sh up</c>; <c>DWIS_SEMANTIC_API</c> names the semantic service, the lab's by default).
/// </summary>
public sealed class LabTests
{
    private static readonly string[] Tools = ["validate_manifest", "inject_manifest", "query", "find_signals", "vocabulary_search", "register_query", "watch_query", "read_values", "write_values", "run_conformance"];
    private static readonly string? Endpoint = Environment.GetEnvironmentVariable("DWIS_REALTIME_ENDPOINT");
    private static readonly string SemanticApi = Environment.GetEnvironmentVariable("DWIS_SEMANTIC_API") is { Length: > 0 } api ? api : "http://127.0.0.1:8080/api/v1";
    private static readonly string ManifestPath = Path.Combine(AppContext.BaseDirectory, "examples", "manifests", "smartconnect.manifest.json");
    private static readonly string ExamplePath = Path.Combine(AppContext.BaseDirectory, "examples", "manifests", "standpipe-pressure.manifest.json");

    [Fact]
    public async Task T_DEV_1_the_server_starts_and_lists_its_tools()
    {
        await using var client = await ConnectAsync();

        var tools = await client.ListToolsAsync(cancellationToken: TestContext.Current.CancellationToken);

        tools.Select(t => t.Name).Should().BeEquivalentTo(Tools);
        tools.Should().OnlyContain(t => !string.IsNullOrWhiteSpace(t.Description), "an assistant picks a tool by its description");
    }

    [Fact]
    public async Task T_DEV_2_validate_inject_query_and_find_signals_round_trip_the_SmartConnect_manifest()
    {
        await using var client = await ConnectAsync();

        // validate_manifest, the manifest given as a file path: the report of the semantic service, accepted, no error.
        var validated = await CallAsync(client, "validate_manifest", new() { ["manifest"] = ManifestPath });
        validated.TryGetProperty("error", out var validationError).Should().BeFalse(validationError.ToString());
        validated.GetProperty("accepted").GetBoolean().Should().BeTrue();
        validated.GetProperty("counts").GetProperty("errors").GetInt32().Should().Be(0);

        // inject_manifest, the manifest given as JSON text: the façade's answer with the provided variables mapped.
        var injected = await CallAsync(client, "inject_manifest", new() { ["manifest"] = await File.ReadAllTextAsync(ManifestPath, TestContext.Current.CancellationToken) });
        injected.TryGetProperty("error", out var injectionError).Should().BeFalse(injectionError.ToString());
        injected.GetProperty("success").GetBoolean().Should().BeTrue();
        injected.GetProperty("providedVariables").GetArrayLength().Should().BeGreaterThan(0);
        injected.GetProperty("providedVariables")[0].GetProperty("opcUaNodeId").GetString().Should().StartWith("ns=");

        // query: the standpipe pressure signal by its prototype class, through ResolveQuery.
        var queried = await CallAsync(client, "query", new() { ["sparql"] = "PREFIX dwis: <http://d-wis.org/> SELECT ?signal WHERE { ?dp a dwis:SPP ; dwis:HasDynamicValue ?signal . }" });
        queried.TryGetProperty("error", out var queryError).Should().BeFalse(queryError.ToString());
        queried.GetProperty("variables").EnumerateArray().Select(v => v.GetString()!.ToUpperInvariant()).Should().Contain("SIGNAL", "the façade answers the old server's header, upper-cased");
        SignalIds(queried).Should().Contain(id => id.Contains("pressureStandPipe", StringComparison.Ordinal));

        // find_signals: the same signal without writing SPARQL, the query text returned.
        var found = await CallAsync(client, "find_signals", new() { ["prototype"] = "SPP", ["provider"] = "SmartConnect" });
        found.TryGetProperty("error", out var findError).Should().BeFalse(findError.ToString());
        found.GetProperty("sparql").GetString().Should().Contain("?dataPoint a dwis:SPP .");
        SignalIds(found).Should().Contain(id => id.Contains("pressureStandPipe", StringComparison.Ordinal));

        // A wrong argument is an error the assistant can read, not a crash of the server.
        var refused = await CallAsync(client, "validate_manifest", new() { ["manifest"] = "not a manifest" });
        refused.GetProperty("error").GetString().Should().Contain("neither manifest JSON");
        var still = await client.ListToolsAsync(cancellationToken: TestContext.Current.CancellationToken);
        still.Should().HaveCount(Tools.Length);
    }

    [Fact]
    public async Task T_DEV_3_the_skills_worked_example_and_vocabulary_search_hold_against_the_lab()
    {
        await using var client = await ConnectAsync();

        // The worked example of the dwis-manifest skill: accepted, no error, nothing but the validity flag notes.
        var validated = await CallAsync(client, "validate_manifest", new() { ["manifest"] = ExamplePath });
        validated.TryGetProperty("error", out var validationError).Should().BeFalse(validationError.ToString());
        validated.GetProperty("accepted").GetBoolean().Should().BeTrue();
        validated.GetProperty("counts").GetProperty("errors").GetInt32().Should().Be(0);
        validated.GetProperty("findings").EnumerateArray().Select(f => f.GetProperty("code").GetString())
            .Should().BeSubsetOf(["validity-flag-added", "shacl"], "the skill tells the user these two are expected");

        // vocabulary_search as the skills use it: a name gives the term first with its definition and ancestors.
        var spp = await CallAsync(client, "vocabulary_search", new() { ["query"] = "SPP" });
        spp.TryGetProperty("error", out var searchError).Should().BeFalse(searchError.ToString());
        var first = spp.GetProperty("terms")[0];
        first.GetProperty("name").GetString().Should().Be("dwis:SPP");
        first.GetProperty("iri").GetString().Should().Be("http://d-wis.org/SPP");
        first.GetProperty("kind").GetString().Should().Be("class");
        first.GetProperty("definition").GetString().Should().Contain("Prototype signal");
        first.GetProperty("parents").EnumerateArray().Select(p => p.GetString()).Should().Contain(["dwis:PrototypeData", "dwis:DrillingDataPoint"], "the closed vocabulary lists every ancestor");

        // A verb with its domain and range; a unit as an individual; words of a definition; a kind that limits.
        var verb = await CallAsync(client, "vocabulary_search", new() { ["query"] = "HasDynamicValue", ["kind"] = "verb" });
        var hasDynamicValue = verb.GetProperty("terms")[0];
        hasDynamicValue.GetProperty("domain").EnumerateArray().Select(p => p.GetString()).Should().Contain("dwis:DrillingDataPoint");
        hasDynamicValue.GetProperty("range").EnumerateArray().Select(p => p.GetString()).Should().Contain("dwis:DynamicDrillingSignal");
        var bar = await CallAsync(client, "vocabulary_search", new() { ["query"] = "bar", ["kind"] = "individual", ["limit"] = 3 });
        bar.GetProperty("terms")[0].GetProperty("name").GetString().Should().Be("uq:Bar");
        bar.GetProperty("terms")[0].GetProperty("parents").EnumerateArray().Select(p => p.GetString()).Should().Contain("dwis:Unit");
        bar.GetProperty("more").GetBoolean().Should().BeTrue("Barrel and the other bar units are cut by the limit");
        var words = await CallAsync(client, "vocabulary_search", new() { ["query"] = "time-varying drilling signal", ["kind"] = "verb" });
        words.GetProperty("terms").EnumerateArray().Select(t => t.GetProperty("name").GetString()).Should().Contain("dwis:HasDynamicValue");
        var topDrive = await CallAsync(client, "vocabulary_search", new() { ["query"] = "top drive", ["kind"] = "class", ["limit"] = 1 });
        topDrive.GetProperty("terms")[0].GetProperty("name").GetString().Should().Be("dwis:TopDrive", "a name holding the words run together comes before a definition that mentions them");
        var refused = await CallAsync(client, "vocabulary_search", new() { ["query"] = " " });
        refused.GetProperty("error").GetString().Should().Contain("Give a word");

        // The cookbook of the dwis-query skill: its queries answer through the façade (the SmartConnect manifest is live after T-DEV-2 or any earlier run).
        foreach (var sparql in CookbookQueries())
        {
            var answer = await CallAsync(client, "query", new() { ["sparql"] = sparql });
            answer.TryGetProperty("error", out var queryError).Should().BeFalse($"{queryError} for {sparql}");
            answer.GetProperty("count").GetInt32().Should().BeGreaterThan(0, sparql);
        }
    }

    [Fact]
    public async Task T_DEV_4_a_query_with_ORDER_BY_watched_reports_every_row_in_the_new_order_when_only_the_order_changes()
    {
        await using var client = await ConnectAsync();

        // Two data points with one signal each; the query sorts the points by their signal (decision D-92 of the design repository).
        var provider = "DevKitT4o" + Guid.NewGuid().ToString("N")[..6];
        var sparql = $"PREFIX ddhub: <http://ddhub.no/> SELECT ?point WHERE {{ ?point ddhub:HasDynamicValue ?signal . FILTER(CONTAINS(STR(?point), \"/{provider}/\")) }} ORDER BY ?signal";
        var registered = await CallAsync(client, "register_query", new() { ["sparql"] = sparql });
        registered.TryGetProperty("error", out var registrationError).Should().BeFalse(registrationError.ToString());
        var queryId = registered.GetProperty("queryId").GetString()!;
        registered.GetProperty("initial").TryGetProperty("ordered", out _).Should().BeFalse("an empty answer has no order to give");

        // The manifest injected: both rows added, in the order of the answer, so no 'ordered' list.
        var injected = await CallAsync(client, "inject_manifest", new() { ["manifest"] = OrderedManifest(provider, swapped: false) });
        injected.TryGetProperty("error", out var injectionError).Should().BeFalse(injectionError.ToString());
        var watched = await CallAsync(client, "watch_query", new() { ["queryId"] = queryId, ["waitSeconds"] = 30 });
        watched.GetProperty("count").GetInt32().Should().BeGreaterThan(0, "the injection changes the query's answer");
        var added = watched.GetProperty("diffs")[0];
        added.GetProperty("added").EnumerateArray().Select(row => row[0].GetProperty("id").GetString()).Should().Equal(["P1", "P2"], "SPP sorts before WOB");
        added.TryGetProperty("ordered", out _).Should().BeFalse("appending the added rows gives the order");

        // The same manifest with the signals swapped: the same rows in the other order, and only the 'ordered' list says so.
        var swapped = await CallAsync(client, "inject_manifest", new() { ["manifest"] = OrderedManifest(provider, swapped: true) });
        swapped.TryGetProperty("error", out var swapError).Should().BeFalse(swapError.ToString());
        var moved = await CallAsync(client, "watch_query", new() { ["queryId"] = queryId, ["waitSeconds"] = 30, ["unregister"] = true });
        moved.GetProperty("count").GetInt32().Should().BeGreaterThan(0, "a change of order alone is a change for a query with ORDER BY");
        var diff = moved.GetProperty("diffs")[0];
        diff.GetProperty("added").GetArrayLength().Should().Be(0);
        diff.GetProperty("removed").GetArrayLength().Should().Be(0);
        diff.GetProperty("ordered").EnumerateArray().Select(row => row[0].GetProperty("id").GetString()).Should().Equal(["P2", "P1"], "P2 now carries SPP");
        moved.GetProperty("released").GetBoolean().Should().BeTrue();
    }

    private static string OrderedManifest(string provider, bool swapped) => $$"""
        {
          "ManifestName": "DevKit order",
          "Provider": { "Name": "{{provider}}", "Company": "D-WIS" },
          "InjectionInformation": { "InjectedNodesNamespaceAlias": "nodes", "ProvidedVariablesNamespaceAlias": "pv", "InjectedVariablesNamespaceAlias": "variables" },
          "ProvidedVariables": [
            { "VariableID": "SPP", "DataType": "double", "Rank": 0, "InitialValue": "12.5" },
            { "VariableID": "WOB", "DataType": "double", "Rank": 0, "InitialValue": "3" }
          ],
          "InjectedNodes": [
            { "UniqueName": "P1", "BrowseName": "P1", "DisplayName": "P1", "TypeDictionaryURI": "DrillingDataPoint" },
            { "UniqueName": "P2", "BrowseName": "P2", "DisplayName": "P2", "TypeDictionaryURI": "DrillingDataPoint" }
          ],
          "InjectedReferences": [
            { "Subject": { "NameSpace": "nodes", "ID": "P1" }, "VerbURI": "http://ddhub.no/HasDynamicValue", "Object": { "NameSpace": "pv", "ID": "{{(swapped ? "WOB" : "SPP")}}" } },
            { "Subject": { "NameSpace": "nodes", "ID": "P2" }, "VerbURI": "http://ddhub.no/HasDynamicValue", "Object": { "NameSpace": "pv", "ID": "{{(swapped ? "SPP" : "WOB")}}" } }
          ]
        }
        """;

    [Fact]
    public async Task T_DEV_4_a_query_registered_sees_the_manifest_injected_and_a_value_written_is_read_back_and_the_conformance_suite_reports()
    {
        await using var client = await ConnectAsync();

        // A provider of this run alone, so that the registered query starts empty whatever earlier runs left in the lab.
        var provider = "DevKitT4" + Guid.NewGuid().ToString("N")[..6];
        var manifest = (await File.ReadAllTextAsync(ExamplePath, TestContext.Current.CancellationToken)).Replace("\"DevKitExample\"", $"\"{provider}\"", StringComparison.Ordinal);
        var sparql = $"PREFIX dwis: <http://d-wis.org/> SELECT ?signal ?dataPoint WHERE {{ ?dataPoint dwis:HasDynamicValue ?signal . FILTER(STRSTARTS(STR(?dataPoint), \"http://d-wis.org/{provider}/\")) }}";

        // register_query before the injection: the initial diff is empty, the id and the diff variable come back.
        var registered = await CallAsync(client, "register_query", new() { ["sparql"] = sparql });
        registered.TryGetProperty("error", out var registrationError).Should().BeFalse(registrationError.ToString());
        var queryId = registered.GetProperty("queryId").GetString()!;
        queryId.Should().StartWith("q");
        registered.GetProperty("diffNodeId").GetString().Should().Contain("QueryDiff");
        registered.GetProperty("initial").GetProperty("added").GetArrayLength().Should().Be(0);
        var again = await CallAsync(client, "register_query", new() { ["sparql"] = sparql });
        again.GetProperty("queryId").GetString().Should().Be(queryId, "the same text is the same registration");
        again.GetProperty("registered").GetString().Should().StartWith("already");

        // inject_manifest, then watch_query: the diff with the signal added.
        var injected = await CallAsync(client, "inject_manifest", new() { ["manifest"] = manifest });
        injected.TryGetProperty("error", out var injectionError).Should().BeFalse(injectionError.ToString());
        var node = injected.GetProperty("providedVariables")[0].GetProperty("opcUaNodeId").GetString()!;
        var watched = await CallAsync(client, "watch_query", new() { ["queryId"] = queryId, ["waitSeconds"] = 30 });
        watched.TryGetProperty("error", out var watchError).Should().BeFalse(watchError.ToString());
        watched.GetProperty("count").GetInt32().Should().BeGreaterThan(0, "the injection changes the query's answer");
        var added = watched.GetProperty("diffs")[0].GetProperty("added");
        added.GetArrayLength().Should().Be(1);
        added[0][0].GetProperty("id").GetString().Should().Be($"{provider}.standpipePressure");
        var nothing = await CallAsync(client, "watch_query", new() { ["queryId"] = queryId, ["waitSeconds"] = 0 });
        nothing.GetProperty("count").GetInt32().Should().Be(0, "nothing changed since");

        // write_values, then read_values by node, by provider and by query: the value, its validity flag and its timestamp.
        var written = await CallAsync(client, "write_values", new() { ["values"] = new[] { new { node, value = 231.5, valid = true, sourceTimestamp = "2026-12-08T10:00:00Z" } } });
        written.TryGetProperty("error", out var writeError).Should().BeFalse(writeError.ToString());
        var first = written.GetProperty("values")[0];
        first.GetProperty("written").GetBoolean().Should().BeTrue(first.ToString());
        first.GetProperty("readBack").GetProperty("value").GetDouble().Should().Be(231.5);
        first.GetProperty("readBack").GetProperty("valid").GetBoolean().Should().BeTrue();
        var byNode = await CallAsync(client, "read_values", new() { ["nodes"] = new[] { node } });
        byNode.GetProperty("values")[0].GetProperty("value").GetDouble().Should().Be(231.5);
        byNode.GetProperty("values")[0].GetProperty("sourceTimestamp").GetDateTime().ToUniversalTime().Should().Be(new DateTime(2026, 12, 8, 10, 0, 0, DateTimeKind.Utc));
        var byProvider = await CallAsync(client, "read_values", new() { ["provider"] = provider });
        byProvider.GetProperty("count").GetInt32().Should().Be(1);
        byProvider.GetProperty("values")[0].GetProperty("opcUaNodeId").GetString().Should().Be(node);
        byProvider.GetProperty("values")[0].GetProperty("valid").GetBoolean().Should().BeTrue();
        var byQuery = await CallAsync(client, "read_values", new() { ["sparql"] = sparql });
        byQuery.GetProperty("count").GetInt32().Should().Be(1, "only the signals of the rows are read, not the data points");
        var invalid = await CallAsync(client, "write_values", new() { ["values"] = new[] { new { node, value = 0, valid = false } } });
        invalid.GetProperty("values")[0].GetProperty("readBack").GetProperty("valid").GetBoolean().Should().BeFalse();
        var refused = await CallAsync(client, "write_values", new() { ["values"] = new[] { new { node = "ns=2;s=NoSuchProvider.nothing", value = 1 } } });
        refused.GetProperty("values")[0].GetProperty("written").GetBoolean().Should().BeFalse();
        refused.GetProperty("values")[0].GetProperty("error").GetString().Should().Contain("could not be read before the write");

        // The query released.
        var released = await CallAsync(client, "watch_query", new() { ["queryId"] = queryId, ["waitSeconds"] = 0, ["unregister"] = true });
        released.GetProperty("released").GetBoolean().Should().BeTrue();
        var gone = await CallAsync(client, "watch_query", new() { ["queryId"] = queryId });
        gone.GetProperty("error").GetString().Should().Contain("register_query first");

        // run_conformance against the lab: the suite from its image (docker on this machine) or the command named by DWIS_CONFORMANCE_COMMAND; C-13 skipped without a second user.
        var report = await CallAsync(client, "run_conformance", new() { ["timeoutSeconds"] = 600 });
        report.TryGetProperty("error", out var conformanceError).Should().BeFalse(conformanceError.ToString());
        report.GetProperty("compatible").GetBoolean().Should().BeTrue(report.ToString());
        report.GetProperty("failed").GetInt32().Should().Be(0);
        report.GetProperty("checks").EnumerateArray().Select(c => c.GetProperty("id").GetString()).Should().Contain(["C-01", "C-06", "C-15"]);
        report.GetProperty("checks").EnumerateArray().Where(c => c.GetProperty("id").GetString() == "C-13").Should().ContainSingle().Which.GetProperty("outcome").GetString().Should().Be("skip");
    }

    [Fact]
    public async Task T_DEV_3_the_advisor_example_of_dwis_advisor_ready_finds_its_inputs_and_publishes_a_valid_output()
    {
        await using var client = await ConnectAsync();

        // The SmartConnect manifest live, so that the advisor has an SPP input (T-DEV-2 injects it too; injecting again replaces).
        var injected = await CallAsync(client, "inject_manifest", new() { ["manifest"] = await File.ReadAllTextAsync(ManifestPath, TestContext.Current.CancellationToken) });
        injected.TryGetProperty("error", out var injectionError).Should().BeFalse(injectionError.ToString());
        var found = await CallAsync(client, "find_signals", new() { ["prototype"] = "SPP", ["provider"] = "SmartConnect" });
        var input = found.GetProperty("rows").EnumerateArray().SelectMany(row => row.EnumerateArray())
            .Select(node => node.GetProperty("opcUaNodeId").GetString()).Should().ContainSingle(id => id!.Contains("/Variables/;s=", StringComparison.Ordinal) && id.Contains("pressureStandPipe", StringComparison.Ordinal), "the signal, not the data point").Subject!;

        // The advisor started as the skill says, next to this assembly (its project is referenced): it connects, injects
        // its manifest, finds and subscribes to the input, and says it is ready.
        var advisorName = "DevKitAdvisor" + Guid.NewGuid().ToString("N")[..6];
        using var advisor = new Process
        {
            StartInfo = new ProcessStartInfo("dotnet")
            {
                ArgumentList = { Path.Combine(AppContext.BaseDirectory, "DWIS.DevKit.Examples.Advisor.dll"), "--endpoint", Endpoint!, "--prototype", "SPP", "--provider", "SmartConnect", "--name", advisorName, "--seconds", "25", "--period", "2" },
                WorkingDirectory = AppContext.BaseDirectory,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
            },
        };
        var output = new List<string>();
        var ready = new TaskCompletionSource();
        advisor.OutputDataReceived += (_, e) =>
        {
            if (e.Data is null)
            {
                return;
            }

            lock (output)
            {
                output.Add(e.Data);
            }

            if (e.Data.StartsWith("advisor: ready", StringComparison.Ordinal))
            {
                ready.TrySetResult();
            }
        };
        advisor.Start();
        advisor.BeginOutputReadLine();
        var errors = advisor.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken);
        await ready.Task.WaitAsync(TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken);

        // Two input values written from the assistant's side: the advisor receives them, writes their mean with the flag true.
        foreach (var value in new[] { 150.5, 152.5 })
        {
            var written = await CallAsync(client, "write_values", new() { ["values"] = new[] { new { node = input, value, valid = true } } });
            written.GetProperty("values")[0].GetProperty("written").GetBoolean().Should().BeTrue(written.ToString());
            await Task.Delay(1500, TestContext.Current.CancellationToken);
        }

        var read = await CallAsync(client, "read_values", new() { ["provider"] = advisorName });
        read.TryGetProperty("error", out var readError).Should().BeFalse(readError.ToString());
        var mean = read.GetProperty("values").EnumerateArray().Should().ContainSingle(v => v.GetProperty("opcUaNodeId").GetString()!.EndsWith($";s={advisorName}.sppMean", StringComparison.Ordinal)).Subject;
        mean.GetProperty("value").GetDouble().Should().Be(151.5, "the mean of the two inputs the advisor received");
        mean.GetProperty("valid").GetBoolean().Should().BeTrue("fresh input keeps the flag true");

        // The advisor runs out its time, marks the output stale (no input for two periods), leaves, and sums up.
        await advisor.WaitForExitAsync(TestContext.Current.CancellationToken).WaitAsync(TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken);
        var lines = string.Join('\n', output);
        advisor.ExitCode.Should().Be(0, $"stdout:\n{lines}\nstderr:\n{await errors}");
        var summary = JsonSerializer.Deserialize<JsonElement>(output.Last(l => l.StartsWith('{')));
        summary.GetProperty("inputs").GetInt32().Should().BeGreaterThan(0);
        summary.GetProperty("validWrites").GetInt32().Should().BeGreaterThanOrEqualTo(2, lines);
        lines.Should().Contain("input stale, output flagged invalid");
        var after = await CallAsync(client, "read_values", new() { ["provider"] = advisorName });
        after.GetProperty("values").EnumerateArray().Single(v => v.GetProperty("opcUaNodeId").GetString()!.EndsWith($";s={advisorName}.sppMean", StringComparison.Ordinal)).GetProperty("valid").GetBoolean().Should().BeFalse("the advisor leaves its output flagged invalid");
    }

    /// <summary>The SPARQL blocks of the cookbook that run through the façade (the ones marked for the HTTP API are not read here).</summary>
    private static IEnumerable<string> CookbookQueries()
    {
        var cookbook = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "skills", "dwis-query", "references", "query-cookbook.md"));
        var sections = cookbook.Split("\n## ");
        foreach (var section in sections)
        {
            if (section.Contains("HTTP API", StringComparison.Ordinal) || section.Contains("`GET /manifests`", StringComparison.Ordinal))
            {
                continue;
            }

            var start = section.IndexOf("```sparql\n", StringComparison.Ordinal);
            if (start < 0)
            {
                continue;
            }

            start += "```sparql\n".Length;
            var end = section.IndexOf("```", start, StringComparison.Ordinal);
            yield return section[start..end].Trim();
        }
    }

    private static IEnumerable<string> SignalIds(JsonElement answer) =>
        answer.GetProperty("rows").EnumerateArray().SelectMany(row => row.EnumerateArray()).Select(node => node.GetProperty("id").GetString() ?? "");

    private static async Task<McpClient> ConnectAsync()
    {
        Assert.SkipWhen(string.IsNullOrWhiteSpace(Endpoint), "DWIS_REALTIME_ENDPOINT is not set: no lab to test against (lab/lab.sh up, then DWIS_REALTIME_ENDPOINT=opc.tcp://127.0.0.1:48030).");
        var transport = new StdioClientTransport(new StdioClientTransportOptions
        {
            Name = "DWIS Blackboard MCP server",
            Command = "dotnet",
            Arguments = [Path.Combine(AppContext.BaseDirectory, "DWIS.DevKit.Mcp.dll")],
            EnvironmentVariables = new Dictionary<string, string?>
            {
                ["BLACKBOARD_URL"] = Endpoint,
                ["DWIS_SEMANTIC_API"] = SemanticApi,
            },
        });
        return await McpClient.CreateAsync(transport, cancellationToken: TestContext.Current.CancellationToken);
    }

    private static async Task<JsonElement> CallAsync(McpClient client, string tool, Dictionary<string, object?> arguments)
    {
        var result = await client.CallToolAsync(tool, arguments, cancellationToken: TestContext.Current.CancellationToken);
        var text = result.Content.OfType<TextContentBlock>().Should().ContainSingle($"{tool} answers one text block").Subject.Text;
        return JsonSerializer.Deserialize<JsonElement>(text);
    }
}
