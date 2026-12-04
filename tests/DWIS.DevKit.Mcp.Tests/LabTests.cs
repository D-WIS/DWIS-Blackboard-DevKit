using System.Text.Json;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace DWIS.DevKit.Mcp.Tests;

/// <summary>
/// T-DEV-1 to T-DEV-3 (test plan G, R-DEV-1 to R-DEV-3) against the lab-in-a-box: the server is started over stdio
/// as an assistant starts it (<c>dotnet DWIS.DevKit.Mcp.dll</c> next to this assembly) and its tools are called
/// through the SDK's client. Skipped unless <c>DWIS_REALTIME_ENDPOINT</c> names the real-time process of a running
/// lab (<c>lab/lab.sh up</c>; <c>DWIS_SEMANTIC_API</c> names the semantic service, the lab's by default).
/// </summary>
public sealed class LabTests
{
    private static readonly string[] Tools = ["validate_manifest", "inject_manifest", "query", "find_signals", "vocabulary_search"];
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
