namespace DWIS.DevKit.Mcp;

/// <summary>Where the server finds the Blackboard and the conformance suite: environment variables, the lab-in-a-box by default.</summary>
internal static class Settings
{
    /// <summary>The OPC UA endpoint of the real-time process (<c>BLACKBOARD_URL</c>, the variable the C# client reads too).</summary>
    public static string BlackboardUrl => Read("BLACKBOARD_URL", "opc.tcp://localhost:48030");

    /// <summary>The semantic service's HTTP API (<c>DWIS_SEMANTIC_API</c>), for what OPC UA cannot do.</summary>
    public static string SemanticApi => Read("DWIS_SEMANTIC_API", "http://localhost:8080/api/v1");

    /// <summary>The Docker network of the lab-in-a-box (<c>DWIS_LAB_NETWORK</c>): where <c>run_conformance</c> starts the suite's container.</summary>
    public static string LabNetwork => Read("DWIS_LAB_NETWORK", "dwis-lab_default");

    /// <summary>The image of the conformance suite (<c>DWIS_CONFORMANCE_IMAGE</c>), run by <c>run_conformance</c> when neither a command nor the copied suite is there.</summary>
    public static string ConformanceImage => Read("DWIS_CONFORMANCE_IMAGE", "digiwells/dwis.blackboard.conformance:edge");

    /// <summary>A command that runs the suite (<c>DWIS_CONFORMANCE_COMMAND</c>, for example <c>dotnet /path/DWIS.Blackboard.Conformance.dll</c>); null when not set.</summary>
    public static string? ConformanceCommand => Optional("DWIS_CONFORMANCE_COMMAND");

    /// <summary>The suite's assembly next to this server (<c>DWIS_CONFORMANCE_DLL</c>; the image sets it); null when not set.</summary>
    public static string? ConformanceDll => Optional("DWIS_CONFORMANCE_DLL");

    /// <summary>The endpoint the suite is pointed at when the tool gets none (<c>DWIS_CONFORMANCE_ENDPOINT</c>); null when not set.</summary>
    public static string? ConformanceEndpoint => Optional("DWIS_CONFORMANCE_ENDPOINT");

    /// <summary>True when the session carries credentials (<c>BLACKBOARD_USER</c> or <c>BLACKBOARD_CERTIFICATE</c> of the client 2.2.57, D-74): a Blackboard with users, not the lab.</summary>
    public static bool HasCredentials => Optional("BLACKBOARD_USER") is not null || Optional("BLACKBOARD_CERTIFICATE") is not null;

    private static string? Optional(string variable)
    {
        var value = Environment.GetEnvironmentVariable(variable);
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    private static string Read(string variable, string fallback)
    {
        var value = Environment.GetEnvironmentVariable(variable);
        return string.IsNullOrWhiteSpace(value) ? fallback : value.Trim();
    }
}
