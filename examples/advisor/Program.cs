// A Blackboard-ready advisor, the worked example of the dwis-advisor-ready skill (Appendix I.4 of the design).
//
// An advisor consumes rig signals and publishes what it computes. This one takes every signal of one prototype class
// (standpipe pressure, SPP, by default), keeps a short window of the values it receives, and publishes their mean as
// its own signal with a validity flag: true while fresh input keeps coming, false once the input goes stale. Small as it
// is, it does everything an advisor does against the Blackboard, in the order the skill describes:
//
//   1. connect           one OPC UA session through the unchanged C# client (anonymous on the lab profile)
//   2. find the inputs   a SPARQL query by prototype class (and provider), answered with the signals' node ids
//   3. inject            the manifest that describes the output: a data point, its quantity, unit and equipment, the
//                        provided variable and its validity flag; the answer maps the variable to its OPC UA node
//   4. register          the same query registered, so that the Blackboard pushes a diff when an input appears or goes
//   5. subscribe         the input signals monitored; each change read with its validity flag
//   6. write             the output and its flag written with a source timestamp; stale input marks the flag false
//   7. reconnect         a dropped session reopened, the manifest injected again, the subscriptions remade
//   8. leave             the query released, the session closed
//
// Run against the lab-in-a-box:  dotnet run -- --seconds 30        (BLACKBOARD_URL or --endpoint names another Blackboard)
// Options: --prototype SPP  --provider SmartConnect (only that provider's inputs)  --name DevKitAdvisor (the advisor's
// own provider name)  --seconds 20 (how long to run; 0 for ever)  --period 2 (seconds between the stale checks).
// Standard output: one line per event, the last one a JSON summary; exit code 0 when the output was written at least once.
using System.Globalization;
using System.Text.Json;
using DWIS.API.DTO;
using DWIS.Client.ReferenceImplementation;
using DWIS.Client.ReferenceImplementation.OPCFoundation;
using Opc.Ua;

var endpoint = Environment.GetEnvironmentVariable("BLACKBOARD_URL") is { Length: > 0 } url ? url : "opc.tcp://localhost:48030";
var prototype = "SPP";
var provider = "";
var name = "DevKitAdvisor";
var seconds = 20;
var period = 2.0;
for (var i = 0; i < args.Length; i++)
{
    switch (args[i])
    {
        case "--endpoint": endpoint = args[++i]; break;
        case "--prototype": prototype = args[++i]; break;
        case "--provider": provider = args[++i]; break;
        case "--name": name = args[++i]; break;
        case "--seconds": seconds = int.Parse(args[++i], CultureInfo.InvariantCulture); break;
        case "--period": period = double.Parse(args[++i], CultureInfo.InvariantCulture); break;
        default: Console.Error.WriteLine($"unknown option {args[i]}"); return 2;
    }
}

var advisor = new Advisor(endpoint, prototype, provider, name, TimeSpan.FromSeconds(period));
return await advisor.RunAsync(seconds <= 0 ? Timeout.InfiniteTimeSpan : TimeSpan.FromSeconds(seconds));

/// <summary>The advisor: its session, its inputs, its output, and the loop that keeps them going.</summary>
internal sealed class Advisor(string endpoint, string prototype, string provider, string name, TimeSpan period) : IDisposable
{
    private const int Window = 5;
    private readonly Lock _gate = new();
    private readonly Queue<double> _values = new();
    private readonly string _output = (prototype.All(char.IsUpper) ? prototype.ToLowerInvariant() : char.ToLowerInvariant(prototype[0]) + prototype[1..]) + "Mean"; // SPP: sppMean; HookLoad: hookLoadMean
    private Delegates.QueryResultUpdateCallBack? _inputsChanged;
    private DWISClientOPCF? _client;
    private DateTime _lastInput = DateTime.MinValue;
    private bool _flag = true;
    private int _writes;
    private int _validWrites;
    private int _reconnects;
    private int _inputs;

    // The same delegate instance registers and unregisters the query.
    private Delegates.QueryResultUpdateCallBack InputsChanged => _inputsChanged ??= OnInputsChanged;

    /// <summary>The whole lifecycle; the exit code.</summary>
    public async Task<int> RunAsync(TimeSpan duration)
    {
        if (!Connect())
        {
            Console.Error.WriteLine($"advisor: no OPC UA session with {endpoint}; is the lab up (lab/lab.sh up)?");
            return 2;
        }

        Console.WriteLine($"advisor: connected to {endpoint}");
        if (!Publish())
        {
            Console.Error.WriteLine("advisor: the Blackboard refused the manifest of the output");
            return 3;
        }

        var inputs = FindInputs();
        _inputs = inputs.Count;
        Console.WriteLine($"advisor: {inputs.Count} input signal(s) of class {prototype}{(provider.Length > 0 ? $" from {provider}" : "")}");
        Register();
        Subscribe(inputs);
        Console.WriteLine("advisor: ready");

        // The loop: the stale check, the reconnect, the end.
        var stop = duration == Timeout.InfiniteTimeSpan ? DateTime.MaxValue : DateTime.UtcNow + duration;
        using var timer = new PeriodicTimer(period);
        while (DateTime.UtcNow < stop && await timer.WaitForNextTickAsync())
        {
            if (_client is not { Connected: true })
            {
                Reconnect();
                continue;
            }

            lock (_gate)
            {
                if (_flag && _values.Count > 0 && DateTime.UtcNow - _lastInput > period * 2)
                {
                    // No input for two periods: the output stays readable but is marked not to be trusted.
                    _flag = false;
                    Write(_values.Average(), false);
                    Console.WriteLine("advisor: input stale, output flagged invalid");
                }
            }
        }

        Leave();
        Console.WriteLine(JsonSerializer.Serialize(new { endpoint, prototype, provider, name, output = _output, inputs = _inputs, writes = _writes, validWrites = _validWrites, reconnects = _reconnects }));
        return _writes > 0 ? 0 : 1;
    }

    public void Dispose() => _client?.Dispose();

    // 1. connect: the client opens the session in its constructor; anonymous, no security, on the lab profile.
    // On a production Blackboard the client's credentials branch (not yet released) takes the credentials from BLACKBOARD_USER, BLACKBOARD_PASSWORD_FILE,
    // BLACKBOARD_CERTIFICATE, BLACKBOARD_CERTIFICATE_KEY and BLACKBOARD_TRUST (Appendix E.3 of the design).
    private bool Connect()
    {
        _client?.Dispose();
        _client = new DWISClientOPCF(new DefaultDWISClientConfiguration { ServerAddress = endpoint }, null);
        return _client.Connected;
    }

    // 2. find the inputs: the signals of every data point of the prototype class, the provider's only when one is named.
    private string InputsQuery =>
        $"PREFIX dwis: <http://d-wis.org/>\nSELECT ?signal ?dataPoint WHERE {{\n  ?dataPoint a dwis:{prototype} ; dwis:HasDynamicValue ?signal .\n" +
        (provider.Length > 0 ? $"  FILTER(STRSTARTS(STR(?dataPoint), \"http://d-wis.org/{provider}/\"))\n" : "") + "}";

    private List<NodeIdentifier> FindInputs()
    {
        var result = _client!.GetQueryResult(InputsQuery);
        return result is null
            ? []
            : result.Results.Select(row => row.Items[0]).Where(n => n.NameSpace.EndsWith("/Variables/", StringComparison.Ordinal)).DistinctBy(n => n.NameSpace + n.ID).ToList();
    }

    // 3. inject the manifest of the output: one data point of the same class as the inputs (the mean of standpipe
    // pressures is a standpipe pressure), its quantity and unit, the equipment, the provided variable, and the validity
    // flag the helper adds. The same manifest injected again (after a reconnect) replaces the live one.
    private bool Publish()
    {
        var manifest = new ManifestFile
        {
            ManifestName = $"{prototype} mean advice",
            Provider = new InjectionProvider { Name = name, Company = "D-WIS" },
            InjectionInformation = new InjectionInformation(),
            InjectedVariables = [],
            InjectedNodes =
            [
                new InjectedNode { TypeDictionaryURI = prototype, BrowseName = $"{_output}#01", UniqueName = $"{_output}#01", DisplayName = $"{_output}#01" },
                new InjectedNode { TypeDictionaryURI = "MudStandpipe", BrowseName = "standpipe", UniqueName = "standpipe", DisplayName = "standpipe" },
            ],
            InjectedReferences = [],
            ProvidedVariables = [new ProvidedVariable { VariableID = _output, Rank = 0, DataType = "double", InitialValue = "" }],
        };
        var nodes = manifest.InjectionInformation.InjectedNodesNamespaceAlias;
        var variables = manifest.InjectionInformation.ProvidedVariablesNamespaceAlias;
        manifest.InjectedReferences.Add(Reference(nodes, $"{_output}#01", "HasDynamicValue", variables, _output));
        manifest.InjectedReferences.Add(Reference(nodes, $"{_output}#01", "IsOfMeasurableQuantity", "http://ddhub.no/UnitAndQuantity/", "PressureDrillingQuantity"));
        manifest.InjectedReferences.Add(Reference(nodes, $"{_output}#01", "IsLocatedAtEquipment", nodes, "standpipe"));
        manifest.InjectedReferences.Add(Reference(variables, _output, "HasUnitOfMeasure", "http://ddhub.no/UnitAndQuantity/", "Bar"));
        ManifestFile.AddValidityFlags(manifest);

        var result = _client!.Inject(manifest);
        if (result is not { Success: true })
        {
            return false;
        }

        var node = result.ProvidedVariables?.FirstOrDefault(m => m.ManifestItemID == _output)?.InjectedID;
        Console.WriteLine($"advisor: output {name}.{_output} live{(node is null ? "" : $" at ns={node.NameSpaceIndex};s={node.ID}")}");
        return true;
    }

    private static InjectedReference Reference(string subjectNamespace, string subject, string verb, string objectNamespace, string @object) => new()
    {
        Subject = new NodeIdentifier { NameSpace = subjectNamespace, ID = subject },
        VerbURI = "http://ddhub.no/" + verb,
        Object = new NodeIdentifier { NameSpace = objectNamespace, ID = @object },
    };

    // 4. register the query: the Blackboard pushes a diff when a manifest changes its answer; new inputs get subscribed.
    private void Register()
    {
        try
        {
            var (_, node) = _client!.RegisterQuery(InputsQuery, InputsChanged);
            Console.WriteLine($"advisor: inputs query registered{(string.IsNullOrEmpty(node) ? " (no diff variable answered)" : "")}");
        }
        catch (Exception e) when (e is ServiceResultException or InvalidOperationException)
        {
            Console.WriteLine($"advisor: the query could not be registered ({e.Message}); the inputs are what the first query found");
        }
    }

    private void OnInputsChanged(QueryResultsDiff diff)
    {
        var added = diff.Added.Select(row => row.Items[0]).Where(n => n.NameSpace.EndsWith("/Variables/", StringComparison.Ordinal)).ToList();
        if (added.Count > 0)
        {
            Console.WriteLine($"advisor: {added.Count} input signal(s) appeared, {diff.Removed.Count} went");
            Interlocked.Add(ref _inputs, added.Count);
            Subscribe(added);
        }
    }

    // 5. subscribe: the client reads the current values first, then monitors the nodes; each change arrives with its
    // source timestamp. The validity flag of the input is read with the value: an input marked invalid is left out.
    // One Subscribe call per input, with the input as the subscription's user data: the client 2.2.56 hands the
    // subscription's user data (not the item's) to the callback for every change after the first read, so one
    // subscription per signal is the way to know which signal changed (2.2.57 hands the item's).
    private void Subscribe(List<NodeIdentifier> inputs)
    {
        if (inputs.Count == 0)
        {
            return;
        }

        _client!.ConfigureDataSubscription(TimeSpan.FromMilliseconds(500), TimeSpan.FromMilliseconds(250));
        foreach (var input in inputs)
        {
            object key = (input.NameSpace, input.ID);
            _client.Subscribe(key, OnInputChanged, (input.NameSpace, input.ID, key));
        }
    }

    private void OnInputChanged(object subscriptionUserData, UADataChange[] changes)
    {
        foreach (var change in changes)
        {
            if (change.UserData is not (string ns, string id) || change.Value is null || !TryDouble(change.Value, out var value))
            {
                continue;
            }

            if (!InputIsValid(ns, id))
            {
                Console.WriteLine($"advisor: {id} is flagged invalid, left out");
                continue;
            }

            lock (_gate)
            {
                _values.Enqueue(value);
                while (_values.Count > Window)
                {
                    _values.Dequeue();
                }

                _lastInput = DateTime.UtcNow;
                _flag = true;
                Write(_values.Average(), true);
                Console.WriteLine($"advisor: {id} = {value.ToString(CultureInfo.InvariantCulture)} at {change.SourceDateTime:HH:mm:ss.fff}, mean {_values.Average().ToString("0.###", CultureInfo.InvariantCulture)} written valid");
            }
        }
    }

    private bool InputIsValid(string ns, string id)
    {
        if (!_client!.GetNameSpaceIndex(ns, out var index))
        {
            return true;
        }

        try
        {
            return _client.ReadValue(new NodeId($"{id}_validitySignal", index))?.Value is not false;
        }
        catch (ServiceResultException)
        {
            return true; // no flag: nothing says the value is bad
        }
    }

    // 6. write: the output and its flag together, with the time the value is for. UpdateProvidedVariables writes the
    // variables the injection result mapped, by their ids in the manifest.
    private void Write(double value, bool valid)
    {
        if (_client is not { Connected: true })
        {
            return;
        }

        var now = DateTime.UtcNow;
        if (_client.UpdateProvidedVariables([(_output, value, now), ($"{_output}_validitySignal", valid, now)]))
        {
            _writes++;
            if (valid)
            {
                _validWrites++;
            }
        }
    }

    // 7. reconnect: the client reopens the session; the manifest is injected again (the lab keeps it, but another
    // Blackboard may have been restarted) and the inputs subscribed again, since a session's subscriptions go with it.
    private void Reconnect()
    {
        Console.WriteLine("advisor: session lost, reconnecting");
        if (!Connect())
        {
            return;
        }

        _reconnects++;
        if (Publish())
        {
            Register();
            Subscribe(FindInputs());
            Console.WriteLine("advisor: reconnected");
        }
    }

    // 8. leave: release the query and close the session; the output stays live on the Blackboard, its last flag telling.
    private void Leave()
    {
        try
        {
            if (_client is { Connected: true })
            {
                Write(_values.Count > 0 ? _values.Average() : 0.0, false);
                _client.UnregisterQuery(InputsQuery, InputsChanged);
            }
        }
        catch (Exception e) when (e is ServiceResultException or InvalidOperationException)
        {
            Console.WriteLine($"advisor: leaving without releasing the query ({e.Message})");
        }

        _client?.Dispose();
        _client = null;
    }

    private static bool TryDouble(object value, out double number)
    {
        switch (value)
        {
            case double d: number = d; return true;
            case float f: number = f; return true;
            case int i: number = i; return true;
            case long l: number = l; return true;
            default: number = 0; return false;
        }
    }
}
