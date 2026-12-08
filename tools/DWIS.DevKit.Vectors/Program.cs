// The recorder of the method vectors (M6.11, Appendix I.5 of the design): the nine methods of DDHubServer called on a
// Blackboard, each with a real input, what each answered written as one JSON file per method. The API page
// (docs/api.md) is generated from those files by vectors/make-api-page.py.
//
//   dotnet run --project tools/DWIS.DevKit.Vectors -- --endpoint opc.tcp://localhost:48030 --inputs vectors/methods/inputs --out vectors/methods
//                                                     [--compare vectors/methods]
//
// The inputs: inject.manifest.json (the manifest of Inject and Delete), update.manifest.json (the same manifest with a
// variable and a node added, for Update), query.sparql (the query of RegisterQuery, ResolveQuery and UnregisterQuery).
// Against a fresh lab-in-a-box (lab/lab.sh up), so that the namespace indexes in the answers are the first ones.
// --compare reads the files already in a folder and compares them with what was just recorded, after the parts that
// differ from one run to the next are made equal (the namespace indexes, the session part of the query node ids, the
// order of arrays): exit code 1 with the differences, which means the Rig Edition no longer answers what the page shows.
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Opc.Ua;
using Opc.Ua.Client;
using Opc.Ua.Configuration;

string? endpoint = null, inputs = null, output = null, compare = null;
for (var i = 0; i < args.Length; i++)
{
    switch (args[i])
    {
        case "--endpoint": endpoint = args[++i]; break;
        case "--inputs": inputs = args[++i]; break;
        case "--out": output = args[++i]; break;
        case "--compare": compare = args[++i]; break;
        default: Console.Error.WriteLine($"unknown option {args[i]}"); return 2;
    }
}
if (endpoint is null || inputs is null || output is null)
{
    Console.Error.WriteLine("usage: --endpoint URL --inputs DIR --out DIR [--compare DIR]");
    return 2;
}

var injectManifest = File.ReadAllText(Path.Combine(inputs, "inject.manifest.json"));
var updateManifest = File.ReadAllText(Path.Combine(inputs, "update.manifest.json"));
var query = File.ReadAllText(Path.Combine(inputs, "query.sparql")).Trim();
Directory.CreateDirectory(output);

using var blackboard = Blackboard.Connect(endpoint);
var records = new List<Record>();
void Call(string file, string method, string? inputFile, string? inputText, string what)
{
    var (status, outputs) = blackboard.TryCall(method, inputText is null ? [] : [inputText]);
    var declared = blackboard.OutputNames(method);
    var values = outputs.Select((o, i) => new OutputValue(i < declared.Count ? declared[i] : $"output{i}", o is bool b ? b : o?.ToString() ?? "")).ToList();
    var record = new Record(method, what, blackboard.InputName(method), inputFile, status == StatusCodes.Good ? "Good" : StatusCode.LookupSymbolicId(status.Code), values);
    records.Add(record);
    File.WriteAllText(Path.Combine(output, file + ".json"), JsonSerializer.Serialize(record, Json.Options) + "\n");
    Console.WriteLine($"{method,-16} {record.Status,-20} {values.Count} output(s)");
}

// The order a client uses: inject, register a query, update, resolve, unregister, resources, delete; the refusals.
Call("inject", "Inject", "inject.manifest.json", injectManifest, "inject a manifest: a provider's signals go live, each provided variable gets an OPC UA node");
Call("register-query", "RegisterQuery", "query.sparql", query, "register a SPARQL query: the initial diff (what matches now) and the node id of the diff variable the client subscribes to");
Call("update", "Update", "update.manifest.json", updateManifest, "update a live manifest with a new version under the same name and provider: the variables the new version lacks go, the new ones come");
Call("resolve-query", "ResolveQuery", "query.sparql", query, "run a SPARQL query once: the rows, every value split into its namespace and its id");
Call("unregister-query", "UnregisterQuery", "query.sparql", query, "unregister the query this session registered: true when it was released");
Call("get-resources", "GetResources", null, null, "the resource file: every individual the live manifests describe and the sentences between them");
Call("delete", "Delete", "inject.manifest.json", injectManifest, "delete a live manifest: its variables go; true when it was live");
Call("register", "Register", "acquisition.json", "{}", "acquisition (the old server's data-acquisition files): not supported by the Rig Edition (R-BC-2)");
Call("resolve", "Resolve", "acquisition.json", "{}", "acquisition: not supported by the Rig Edition (R-BC-2)");
Call("inject-refused", "Inject", "not-a-manifest.txt", "this is not a manifest", "inject a text that is not a manifest: refused");
File.WriteAllText(Path.Combine(output, "recorded.txt"), $"recorded from {endpoint} on {DateTime.UtcNow:yyyy-MM-dd} by tools/DWIS.DevKit.Vectors against the lab-in-a-box\n");

if (compare is null)
{
    return 0;
}
var differences = 0;
foreach (var file in Directory.GetFiles(output, "*.json").Select(Path.GetFileName).Order(StringComparer.Ordinal))
{
    var expectedFile = Path.Combine(compare, file!);
    if (!File.Exists(expectedFile))
    {
        Console.WriteLine($"DIFF  {file}: not in {compare}");
        differences++;
        continue;
    }
    var expected = Canonical.Of(File.ReadAllText(expectedFile));
    var actual = Canonical.Of(File.ReadAllText(Path.Combine(output, file!)));
    if (expected != actual)
    {
        Console.WriteLine($"DIFF  {file}:\n  expected {expected}\n  recorded {actual}");
        differences++;
    }
    else
    {
        Console.WriteLine($"SAME  {file}");
    }
}
Console.WriteLine(differences == 0 ? "the vectors are what the Blackboard answers" : $"{differences} vector(s) differ: record again (vectors/README.md) and review, or fix the Blackboard");
return differences == 0 ? 0 : 1;

/// <summary>One recorded call: the method, what it is for, its input argument and the file holding the input text, the status it answered and its outputs.</summary>
internal sealed record Record(string Method, string What, string? InputArgument, string? InputFile, string Status, List<OutputValue> Outputs);

/// <summary>One output of a call: the declared argument name and the value, a JSON text or a boolean.</summary>
internal sealed record OutputValue(string Name, object Value);

internal static class Json
{
    public static readonly JsonSerializerOptions Options = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
}

/// <summary>
/// A canonical text of a recorded file for the comparison: the JSON values inside the outputs parsed, the namespace
/// indexes and the session part of the query node ids replaced by a fixed value, every array sorted, every object's
/// keys sorted, so that two recordings of the same behaviour give the same text.
/// </summary>
internal static partial class Canonical
{
    public static string Of(string recordJson)
    {
        var record = JsonNode.Parse(recordJson)!.AsObject();
        var outputs = record["outputs"]?.AsArray();
        if (outputs is not null)
        {
            foreach (var o in outputs)
            {
                if (o?["value"] is JsonValue v && v.TryGetValue<string>(out var text) && text.TrimStart().StartsWith('{'))
                {
                    o["value"] = JsonNode.Parse(Normalise(text));
                }
                else if (o?["value"] is JsonValue s && s.TryGetValue<string>(out var id))
                {
                    o["value"] = Normalise(id);
                }
            }
        }
        var builder = new StringBuilder();
        Write(record, builder);
        return builder.ToString();
    }

    private static string Normalise(string text) => QueryNode().Replace(NamespaceIndex().Replace(NodeIdIndex().Replace(text, "ns=#;"), "\"NameSpaceIndex\":0"), "$1#_#");

    private static void Write(JsonNode? node, StringBuilder builder)
    {
        switch (node)
        {
            case JsonObject o:
                builder.Append('{');
                foreach (var (key, value) in o.OrderBy(p => p.Key, StringComparer.Ordinal))
                {
                    builder.Append(JsonSerializer.Serialize(key)).Append(':');
                    Write(value, builder);
                    builder.Append(',');
                }
                builder.Append('}');
                break;
            case JsonArray a:
                var items = a.Select(item => { var b = new StringBuilder(); Write(item, b); return b.ToString(); }).Order(StringComparer.Ordinal);
                builder.Append('[').Append(string.Join(",", items)).Append(']');
                break;
            default:
                builder.Append(node?.ToJsonString() ?? "null");
                break;
        }
    }

    [GeneratedRegex("\"NameSpaceIndex\":\\s*\\d+")]
    private static partial Regex NamespaceIndex();

    [GeneratedRegex("ns=\\d+;")]
    private static partial Regex NodeIdIndex();

    [GeneratedRegex("(QueryClient|QueryDiff)\\d+_[0-9A-Fa-f]+")]
    private static partial Regex QueryNode();
}

/// <summary>The Blackboard seen through a session of the OPC Foundation stack, as the conformance suite of the Tests repository sees it: no security, anonymous (the lab profile), <c>DDHubServer</c> found by browse name (D-57).</summary>
internal sealed class Blackboard : IDisposable
{
    private readonly Dictionary<string, ReferenceDescription> _methods = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (List<string> Inputs, List<string> Outputs)> _arguments = new(StringComparer.Ordinal);
    private NodeId? _server;

    private Blackboard(Session session)
    {
        Session = session;
    }

    public Session Session { get; }

    public static Blackboard Connect(string endpointUrl)
    {
        var quotas = new TransportQuotas { OperationTimeout = 600_000, MaxStringLength = 16 * 1024 * 1024, MaxByteStringLength = 16 * 1024 * 1024, MaxArrayLength = 65535, MaxMessageSize = 16 * 1024 * 1024, MaxBufferSize = 65535, ChannelLifetime = 300_000, SecurityTokenLifetime = 3_600_000 };
        var application = new ApplicationInstance { ApplicationName = "DWIS DevKit vectors", ApplicationType = ApplicationType.Client };
        var configuration = application.Build("urn:d-wis:blackboard:devkit:vectors", "https://github.com/D-WIS/DWIS-Blackboard-DevKit")
            .SetTransportQuotas(quotas)
            .AsClient()
            .AddSecurityConfiguration("CN=DWIS DevKit vectors", Path.Combine(Path.GetTempPath(), "dwis-blackboard-devkit", "vectors-pki"))
            .SetAutoAcceptUntrustedCertificates(true)
            .Create().GetAwaiter().GetResult();
        application.CheckApplicationInstanceCertificate(true, 0).GetAwaiter().GetResult();
        var endpoint = CoreClientUtils.SelectEndpoint(configuration, endpointUrl, useSecurity: false);
        var configured = new ConfiguredEndpoint(null, endpoint, EndpointConfiguration.Create(configuration));
        var session = Session.Create(configuration, configured, false, "vectors", 120_000, new UserIdentity(new AnonymousIdentityToken()), null).GetAwaiter().GetResult();
        var blackboard = new Blackboard(session);
        blackboard.Find();
        return blackboard;
    }

    private void Find()
    {
        Session.Browse(null, null, ObjectIds.ObjectsFolder, 0, BrowseDirection.Forward, ReferenceTypeIds.HierarchicalReferences, true, 0, out _, out var objects);
        var server = objects.SingleOrDefault(r => r.BrowseName.Name == "DDHubServer" && r.NodeClass == NodeClass.Object) ?? throw new InvalidOperationException("no DDHubServer object under Objects");
        _server = ExpandedNodeId.ToNodeId(server.NodeId, Session.NamespaceUris);
        Session.Browse(null, null, _server, 0, BrowseDirection.Forward, ReferenceTypeIds.HierarchicalReferences, true, 0, out _, out var children);
        foreach (var method in children.Where(r => r.NodeClass == NodeClass.Method))
        {
            _methods[method.BrowseName.Name] = method;
            var node = ExpandedNodeId.ToNodeId(method.NodeId, Session.NamespaceUris);
            Session.Browse(null, null, node, 0, BrowseDirection.Forward, ReferenceTypeIds.HierarchicalReferences, true, 0, out _, out var properties);
            List<string> Names(string property) => properties.Where(p => p.BrowseName.Name == property).SelectMany(p => (Session.ReadValue(ExpandedNodeId.ToNodeId(p.NodeId, Session.NamespaceUris)).Value as ExtensionObject[] ?? []).Select(e => e.Body).OfType<Argument>().Select(a => a.Name)).ToList();
            _arguments[method.BrowseName.Name] = (Names("InputArguments"), Names("OutputArguments"));
        }
    }

    public string? InputName(string method) => _arguments.TryGetValue(method, out var a) && a.Inputs.Count > 0 ? a.Inputs[0] : null;

    public List<string> OutputNames(string method) => _arguments.TryGetValue(method, out var a) ? a.Outputs : [];

    public (StatusCode Status, IList<object> Outputs) TryCall(string method, string[] input)
    {
        if (_server is null || !_methods.TryGetValue(method, out var reference))
        {
            throw new InvalidOperationException($"the method {method} was not found");
        }
        try
        {
            return (StatusCodes.Good, Session.Call(_server, ExpandedNodeId.ToNodeId(reference.NodeId, Session.NamespaceUris), input.Length == 0 ? [] : new object[] { input }));
        }
        catch (ServiceResultException e)
        {
            return (e.StatusCode, []);
        }
    }

    public void Dispose()
    {
        try
        {
            Session.Close();
        }
        catch (Exception)
        {
            // the server may be gone
        }
        Session.Dispose();
    }
}
