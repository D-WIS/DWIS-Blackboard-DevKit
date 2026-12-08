using System.ComponentModel;
using System.Text.Json;
using DWIS.API.DTO;
using DWIS.Client.ReferenceImplementation.OPCFoundation;
using ModelContextProtocol.Server;

namespace DWIS.DevKit.Mcp;

/// <summary>
/// The five tools of milestone 5 (Appendix I.3, DevKit issues 1 and 2; the five of milestone 6 are in <see cref="LiveTools"/>): <c>validate_manifest</c> and
/// <c>vocabulary_search</c> through the semantic service's API, <c>inject_manifest</c>, <c>query</c> and
/// <c>find_signals</c> through OPC UA, so that they exercise exactly what the applications use (decision D-38).
/// Every tool answers JSON text; a failure the assistant can act on (no lab, not a manifest, a bad query) is
/// <c>{"error": "…"}</c> with the reason, not an exception.
/// </summary>
[McpServerToolType]
internal sealed class BlackboardTools
{
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    [McpServerTool(Name = "validate_manifest"), Description("Checks a DWIS manifest against the vocabulary and the validation policy of the Blackboard's semantic service, without storing anything. Returns the validation report: 'accepted' (true when the whole manifest would go live), the findings (each with its rule, severity, focus and message) and which parts would be live. Use it before inject_manifest and after every fix of the manifest.")]
    public static async Task<string> ValidateManifest(
        SemanticApi api,
        [Description("The manifest as JSON text, or the path of a .json file holding it.")] string manifest,
        CancellationToken cancellationToken)
    {
        string json;
        try
        {
            json = ManifestInput.Read(manifest);
        }
        catch (ManifestInputException e)
        {
            return Error(e.Message);
        }

        try
        {
            var (status, body) = await api.ValidateAsync(json, cancellationToken).ConfigureAwait(false);
            return status == 200 ? body : Error($"The semantic service answered {status}: {body}");
        }
        catch (HttpRequestException e)
        {
            return Error($"The semantic service at {api.BaseAddress} did not answer: {e.Message}. Is the lab-in-a-box up (lab/lab.sh up)? DWIS_SEMANTIC_API names its address.");
        }
        catch (TaskCanceledException)
        {
            return Error($"The semantic service at {api.BaseAddress} did not answer in time.");
        }
    }

    [McpServerTool(Name = "inject_manifest"), Description("Injects a DWIS manifest into the Blackboard through OPC UA (the DDHubServer.Inject method, as an application does). When accepted the manifest goes live: its data points answer queries and its provided variables exist as OPC UA nodes. The same manifest again is accepted again. Returns 'success', the namespace of the provided variables and, for each provided variable, the OPC UA node an application writes to. Validate first with validate_manifest.")]
    public static string InjectManifest(
        Blackboard blackboard,
        [Description("The manifest as JSON text, or the path of a .json file holding it.")] string manifest)
    {
        ManifestFile file;
        try
        {
            file = ManifestFile.FromJsonString(ManifestInput.Read(manifest));
        }
        catch (ManifestInputException e)
        {
            return Error(e.Message);
        }
        catch (Exception e)
        {
            return Error($"Not a manifest: {e.GetBaseException().Message}");
        }

        if (file is null)
        {
            return Error("Not a manifest: the JSON did not read as one.");
        }

        DWISClientOPCF client;
        try
        {
            client = blackboard.Connect();
        }
        catch (BlackboardUnavailableException e)
        {
            return Error(e.Message);
        }

        ManifestInjectionResult? result;
        try
        {
            result = client.Inject(file);
        }
        catch (Exception e)
        {
            return Error($"The injection failed: {e.GetBaseException().Message}");
        }

        if (result is null)
        {
            return Error("The Blackboard did not answer the injection.");
        }

        return JsonSerializer.Serialize(new
        {
            success = result.Success,
            providedVariablesNamespace = result.ProvidedVariablesNamespace,
            providedVariables = (result.ProvidedVariables ?? []).Select(m => new { id = m.ManifestItemID, opcUaNodeId = NodeId(m.InjectedID) }),
            injectedVariables = result.InjectedVariables?.Count ?? 0,
            injectedNodes = result.InjectedNodes?.Count ?? 0,
        }, Json);
    }

    [McpServerTool(Name = "query"), Description("Runs a SPARQL SELECT query on the Blackboard through OPC UA (the DDHubServer.ResolveQuery method): the live description of every injected manifest together with the vocabulary. Prefix dwis: <http://d-wis.org/> (the older ddhub: <http://ddhub.no/> is read as the same). Returns the variables and the rows; every value is a node (its namespace and id) with the OPC UA node id an application reads or subscribes to when the node is a signal.")]
    public static string Query(
        Blackboard blackboard,
        [Description("The SPARQL SELECT text.")] string sparql)
        => RunQuery(blackboard, sparql, echo: null);

    [McpServerTool(Name = "find_signals"), Description("Finds the signals of the Blackboard (the OPC UA variables carrying live values) by what they measure, without writing SPARQL: the prototype class of the data point (for example SPP, WOB, HookLoad), the quantity class (for example PressureDrillingQuantity), the equipment class the data point sits at (for example MudStandpipe), the provider that injected it (its name in the manifest). Give at least one. Class names are vocabulary names without prefix (dwis: is assumed) or full IRIs. Builds the query and runs it as 'query' does; the query text comes back with the rows so that it can be adapted.")]
    public static string FindSignals(
        Blackboard blackboard,
        [Description("The prototype class of the data point, for example SPP.")] string? prototype = null,
        [Description("The quantity class, for example PressureDrillingQuantity.")] string? quantity = null,
        [Description("The equipment class the data point is located at, for example MudStandpipe.")] string? equipment = null,
        [Description("The provider's name as in its manifest, for example SmartConnect.")] string? provider = null)
    {
        string sparql;
        try
        {
            sparql = SignalQuery.Build(prototype, quantity, equipment, provider);
        }
        catch (ArgumentException e)
        {
            return Error(e.Message);
        }

        return RunQuery(blackboard, sparql, echo: sparql);
    }

    [McpServerTool(Name = "vocabulary_search"), Description("Looks up the DWIS vocabulary of the Blackboard (the version its semantic service validates against): classes (prototypes such as SPP, equipment such as MudStandpipe, data point kinds), verbs (HasDynamicValue, IsOfMeasurableQuantity), attributes, and the unit and quantity individuals a manifest names (uq:Bar, uq:PressureDrillingQuantity). Every word given must appear in the name or the definition; an exact name comes first. Each term comes with its IRI, kind, definition, every ancestor (parents), and for verbs and attributes the domain and range. Use it to find the right class or verb before writing a manifest or a query, or to see what a name means.")]
    public static async Task<string> VocabularySearch(
        SemanticApi api,
        [Description("One or a few words: a name (SPP), part of a name (pressure), or a word of the definition (standpipe). Case does not matter.")] string query,
        [Description("Limit to one kind: class, verb, attribute or individual (units and quantities). Empty for all.")] string? kind = null,
        [Description("How many terms at most (default 20).")] int limit = 20,
        CancellationToken cancellationToken = default)
    {
        string sparql;
        try
        {
            sparql = DWIS.DevKit.Mcp.VocabularySearch.Build(query, kind, limit);
        }
        catch (ArgumentException e)
        {
            return Error(e.Message);
        }

        try
        {
            var (status, body) = await api.SparqlAsync(sparql, cancellationToken).ConfigureAwait(false);
            if (status != 200)
            {
                return Error($"The semantic service answered {status}: {body}");
            }

            var (terms, more) = DWIS.DevKit.Mcp.VocabularySearch.Read(body, limit);
            return JsonSerializer.Serialize(new
            {
                query,
                count = terms.Count,
                more,
                terms = terms.Select(t => new
                {
                    name = DWIS.DevKit.Mcp.VocabularySearch.Compact(t.Iri),
                    iri = t.Iri,
                    kind = t.Kind,
                    definition = t.Definition,
                    parents = t.Parents,
                    domain = t.Domain.Length > 0 ? t.Domain : null,
                    range = t.Range.Length > 0 ? t.Range : null,
                }),
            }, Json);
        }
        catch (HttpRequestException e)
        {
            return Error($"The semantic service at {api.BaseAddress} did not answer: {e.Message}. Is the lab-in-a-box up (lab/lab.sh up)? DWIS_SEMANTIC_API names its address.");
        }
        catch (TaskCanceledException)
        {
            return Error($"The semantic service at {api.BaseAddress} did not answer in time.");
        }
    }

    private static string RunQuery(Blackboard blackboard, string sparql, string? echo)
    {
        if (string.IsNullOrWhiteSpace(sparql))
        {
            return Error("The query text is empty.");
        }

        DWISClientOPCF client;
        try
        {
            client = blackboard.Connect();
        }
        catch (BlackboardUnavailableException e)
        {
            return Error(e.Message);
        }

        QueryResult? result;
        try
        {
            result = client.GetQueryResult(sparql);
        }
        catch (Exception e)
        {
            return Error($"The query failed: {e.GetBaseException().Message}");
        }

        if (result is null)
        {
            return Error("The Blackboard did not answer the query: the SPARQL may be malformed, or the semantic service is down.");
        }

        var rows = result.Results.Select(row => row.Items.Select(Node).ToArray()).ToArray();
        return JsonSerializer.Serialize(new
        {
            sparql = echo,
            // The façade answers the old server's header ("?SIGNAL" for ?signal): the names without the question mark.
            variables = result.VariablesHeader.Select(v => v.TrimStart('?')),
            count = rows.Length,
            rows,
        }, Json);
    }

    internal static object Node(NodeIdentifier node) => new
    {
        @namespace = node.NameSpace,
        id = node.ID,
        opcUaNodeId = $"nsu={node.NameSpace};s={node.ID}",
    };

    private static string? NodeId(DWISNodeID? node) => node is null ? null : $"ns={node.NameSpaceIndex};s={node.ID}";

    internal static string Error(string message) => JsonSerializer.Serialize(new { error = message }, Json);
}
