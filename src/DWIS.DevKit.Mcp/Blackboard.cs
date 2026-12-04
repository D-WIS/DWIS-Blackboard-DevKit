using DWIS.Client.ReferenceImplementation;
using DWIS.Client.ReferenceImplementation.OPCFoundation;
using Microsoft.Extensions.Logging;

namespace DWIS.DevKit.Mcp;

/// <summary>
/// The OPC UA session with the real-time process, through the unchanged C# client (R-BC-1), opened on the first
/// tool that needs it and reopened when it dropped. One session for the server's lifetime: the client learns the
/// provider namespaces of the manifests it injects, and a query answer names nodes in those namespaces.
/// </summary>
internal sealed class Blackboard(ILoggerFactory loggers) : IDisposable
{
    private readonly Lock _gate = new();
    private DWISClientOPCF? _client;

    /// <summary>The endpoint the session is opened to.</summary>
    public string Url { get; } = Settings.BlackboardUrl;

    /// <summary>The connected client; <see cref="BlackboardUnavailableException"/> with the reason when there is none.</summary>
    public DWISClientOPCF Connect()
    {
        lock (_gate)
        {
            if (_client is { Connected: true })
            {
                return _client;
            }

            _client?.Dispose();
            _client = null;
            DWISClientOPCF client;
            try
            {
                client = new DWISClientOPCF(new DefaultDWISClientConfiguration { ServerAddress = Url }, loggers.CreateLogger<DWISClientOPCF>());
            }
            catch (Exception e)
            {
                throw new BlackboardUnavailableException($"Could not open an OPC UA session with {Url}: {e.GetBaseException().Message}. Is the lab-in-a-box up (lab/lab.sh up)? BLACKBOARD_URL names the endpoint.", e);
            }

            if (!client.Connected)
            {
                client.Dispose();
                throw new BlackboardUnavailableException($"No OPC UA session with {Url}. Is the lab-in-a-box up (lab/lab.sh up)? BLACKBOARD_URL names the endpoint.");
            }

            _client = client;
            return client;
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _client?.Dispose();
            _client = null;
        }
    }
}

/// <summary>The Blackboard cannot be reached; the message says where it was looked for.</summary>
internal sealed class BlackboardUnavailableException : Exception
{
    public BlackboardUnavailableException()
    {
    }

    public BlackboardUnavailableException(string message) : base(message)
    {
    }

    public BlackboardUnavailableException(string message, Exception inner) : base(message, inner)
    {
    }
}
