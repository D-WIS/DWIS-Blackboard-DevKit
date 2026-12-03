using System.Text;

namespace DWIS.DevKit.Mcp;

/// <summary>
/// The semantic service's HTTP API (specification 3.4), used for the one thing OPC UA cannot do (decision D-38):
/// <c>POST /manifests/validate</c>, the pipeline without storing.
/// </summary>
internal sealed class SemanticApi : IDisposable
{
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromMinutes(2) };

    /// <summary>The API's base address, with its trailing slash.</summary>
    public Uri BaseAddress { get; } = new(Settings.SemanticApi.TrimEnd('/') + "/");

    /// <summary>Posts a manifest to <c>manifests/validate</c>; the status and the body (the report, or a problem).</summary>
    public async Task<(int Status, string Body)> ValidateAsync(string manifestJson, CancellationToken cancellationToken)
    {
        using var content = new StringContent(manifestJson, Encoding.UTF8, "application/json");
        using var response = await _http.PostAsync(new Uri(BaseAddress, "manifests/validate"), content, cancellationToken).ConfigureAwait(false);
        return ((int)response.StatusCode, await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false));
    }

    public void Dispose() => _http.Dispose();
}
