using System.Collections.Concurrent;
using DWIS.API.DTO;
using DWIS.Client.ReferenceImplementation;
using DWIS.Client.ReferenceImplementation.OPCFoundation;

namespace DWIS.DevKit.Mcp;

/// <summary>
/// The queries this server registered on the Blackboard for the assistant (<c>register_query</c>), each with the
/// diffs the Blackboard pushed since the assistant last looked (<c>watch_query</c>). The registration is the C#
/// client's (<c>DDHubServer.RegisterQuery</c>, then a subscription to the diff variable, as an application does);
/// it lives as long as this server's OPC UA session and goes with it.
/// </summary>
internal sealed class Queries(Blackboard blackboard)
{
    private readonly Lock _gate = new();
    private readonly Dictionary<string, Registration> _byId = [];
    private int _next;

    /// <summary>One registered query: its short id, its text, its node and its diff variable, and the diffs not yet handed out.</summary>
    public sealed class Registration
    {
        private int _received;

        public required string Id { get; init; }

        public required string Sparql { get; init; }

        /// <summary>The node id of the query object the Blackboard answered (the second output of RegisterQuery).</summary>
        public string QueryNodeId { get; set; } = "";

        /// <summary>The node id of the diff variable the client subscribes to (QueryResultID of the initial diff).</summary>
        public string DiffNodeId { get; set; } = "";

        public required DateTime RegisteredAt { get; init; }

        public required DWISClientOPCF Client { get; init; }

        public Delegates.QueryResultUpdateCallBack? Callback { get; set; }

        public ConcurrentQueue<QueryResultsDiff> Pending { get; } = new();

        public SemaphoreSlim Signal { get; } = new(0);

        /// <summary>How many diffs the Blackboard pushed since the registration.</summary>
        public int Received => Volatile.Read(ref _received);

        internal void Push(QueryResultsDiff diff)
        {
            Interlocked.Increment(ref _received);
            Pending.Enqueue(diff);
            Signal.Release();
        }
    }

    /// <summary>Every registration, oldest first.</summary>
    public IReadOnlyList<Registration> All
    {
        get
        {
            lock (_gate)
            {
                return [.. _byId.Values.OrderBy(r => r.RegisteredAt)];
            }
        }
    }

    /// <summary>The registration with this id, or null.</summary>
    public Registration? Find(string id)
    {
        lock (_gate)
        {
            return _byId.GetValueOrDefault((id ?? "").Trim());
        }
    }

    /// <summary>
    /// Registers the query and returns the registration with the initial diff (what matches now). The same text
    /// registered again answers the existing registration with a null diff: its pending diffs are waiting in it.
    /// <see cref="BlackboardUnavailableException"/> without a session; <see cref="InvalidOperationException"/> when
    /// the Blackboard did not register the query.
    /// </summary>
    public (Registration Registration, QueryResultsDiff? Initial) Register(string sparql)
    {
        var text = sparql.Trim();
        var client = blackboard.Connect();
        lock (_gate)
        {
            var existing = _byId.Values.FirstOrDefault(r => r.Sparql == text && ReferenceEquals(r.Client, client));
            if (existing is not null)
            {
                return (existing, null);
            }

            var registration = new Registration
            {
                Id = $"q{_next + 1}",
                Sparql = text,
                RegisteredAt = DateTime.UtcNow,
                Client = client,
            };
            // An empty diff says nothing the assistant can act on; the first notification of the subscription may be one.
            Delegates.QueryResultUpdateCallBack callback = diff =>
            {
                if (diff is not null && !diff.IsEmpty())
                {
                    registration.Push(diff);
                }
            };
            registration.Callback = callback;

            var (json, node) = client.RegisterQuery(text, callback);
            if (string.IsNullOrEmpty(node) || string.IsNullOrEmpty(json))
            {
                throw new InvalidOperationException("The Blackboard did not register the query: the SPARQL may be malformed, or the semantic service is down.");
            }

            var initial = QueryResultsDiff.FromJsonString(json) ?? throw new InvalidOperationException("The Blackboard answered the registration with something that is not a query diff.");
            registration.QueryNodeId = node;
            registration.DiffNodeId = string.IsNullOrEmpty(initial.QueryResultID) ? node : initial.QueryResultID;
            _next++;
            _byId[registration.Id] = registration;
            return (registration, initial);
        }
    }

    /// <summary>
    /// The diffs received since the last call, in order; when there is none, waits up to <paramref name="wait"/> for
    /// the first and returns what arrived by then.
    /// </summary>
    public static async Task<List<QueryResultsDiff>> WatchAsync(Registration registration, TimeSpan wait, CancellationToken cancellationToken)
    {
        var diffs = Drain(registration);
        if (diffs.Count == 0 && wait > TimeSpan.Zero && await registration.Signal.WaitAsync(wait, cancellationToken).ConfigureAwait(false))
        {
            diffs = Drain(registration);
        }

        return diffs;
    }

    /// <summary>Releases the query on the Blackboard (<c>UnregisterQuery</c>) and forgets it; true when the Blackboard released it.</summary>
    public bool Unregister(Registration registration)
    {
        lock (_gate)
        {
            _byId.Remove(registration.Id);
        }

        return registration.Client.Connected && registration.Client.UnregisterQuery(registration.Sparql, registration.Callback);
    }

    private static List<QueryResultsDiff> Drain(Registration registration)
    {
        var diffs = new List<QueryResultsDiff>();
        while (registration.Pending.TryDequeue(out var diff))
        {
            diffs.Add(diff);
            registration.Signal.Wait(0);
        }

        return diffs;
    }
}
