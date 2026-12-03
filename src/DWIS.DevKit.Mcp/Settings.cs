namespace DWIS.DevKit.Mcp;

/// <summary>Where the server finds the Blackboard: two environment variables, the lab-in-a-box by default.</summary>
internal static class Settings
{
    /// <summary>The OPC UA endpoint of the real-time process (<c>BLACKBOARD_URL</c>, the variable the C# client reads too).</summary>
    public static string BlackboardUrl => Read("BLACKBOARD_URL", "opc.tcp://localhost:48030");

    /// <summary>The semantic service's HTTP API (<c>DWIS_SEMANTIC_API</c>), for what OPC UA cannot do.</summary>
    public static string SemanticApi => Read("DWIS_SEMANTIC_API", "http://localhost:8080/api/v1");

    private static string Read(string variable, string fallback)
    {
        var value = Environment.GetEnvironmentVariable(variable);
        return string.IsNullOrWhiteSpace(value) ? fallback : value.Trim();
    }
}
