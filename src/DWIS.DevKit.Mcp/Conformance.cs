using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace DWIS.DevKit.Mcp;

/// <summary>
/// The conformance suite of the Tests repository (Appendix H.5: the checks C-01 to C-15 that define "Blackboard API 2
/// compatible") run as a process by <c>run_conformance</c>, three ways: the command <c>DWIS_CONFORMANCE_COMMAND</c>
/// names (<c>dotnet /path/DWIS.Blackboard.Conformance.dll</c>, a checkout of the Tests repository); the suite copied
/// into this server's image (<c>DWIS_CONFORMANCE_DLL</c>, set by the Dockerfile); else <c>docker run</c> of the suite's
/// image on the lab's network. The suite writes its JSON report to a folder of this run (mounted into the container
/// on the Docker way); when none appears, the report is read from the lines it printed (PASS, FAIL or SKIP per check).
/// </summary>
internal static partial class Conformance
{
    /// <summary>How the suite will run: the command up to the program or image, the endpoint it is pointed at, which of the three ways.</summary>
    public sealed record Plan(IReadOnlyList<string> Command, string Endpoint, string Route);

    /// <summary>One check of the report.</summary>
    public sealed record Check(string Id, string Name, string Outcome, string? Reason, long? Ms);

    /// <summary>The run: the checks, the summary, the exit code, the output when the suite could not even start.</summary>
    public sealed record Report(Plan Plan, int ExitCode, bool TimedOut, IReadOnlyList<Check> Checks, string Summary, string Output);

    /// <summary>
    /// Chooses the way to run and the endpoint: the one given, else <c>DWIS_CONFORMANCE_ENDPOINT</c>, else the server's
    /// own Blackboard, except through Docker where a Blackboard on this machine's localhost is the lab's
    /// <c>opc.tcp://realtime:48030</c> on the lab's network. <see cref="InvalidOperationException"/> when none of the
    /// three ways is there.
    /// </summary>
    public static Plan Resolve(string? endpoint, string blackboardUrl, string? command, string? dll, string image, string network, string? conformanceEndpoint, Func<string, bool> fileExists, Func<string, bool> onPath)
    {
        var chosen = Trimmed(endpoint) ?? Trimmed(conformanceEndpoint);
        if (Trimmed(command) is { } text)
        {
            return new Plan(Split(text), chosen ?? blackboardUrl, "command");
        }

        if (Trimmed(dll) is { } path && fileExists(path))
        {
            return new Plan(["dotnet", path], chosen ?? blackboardUrl, "dll");
        }

        if (onPath("docker"))
        {
            var target = chosen ?? (IsLocalhost(blackboardUrl) ? "opc.tcp://realtime:48030" : blackboardUrl);
            return new Plan(["docker", "run", "--rm", "--network", network, image], target, "image");
        }

        throw new InvalidOperationException("No way to run the conformance suite: DWIS_CONFORMANCE_COMMAND names no command, DWIS_CONFORMANCE_DLL names no file, and docker is not on the PATH. Install Docker (the suite runs from its image digiwells/dwis.blackboard.conformance), or build the Tests repository and set DWIS_CONFORMANCE_COMMAND to 'dotnet /path/to/DWIS.Blackboard.Conformance.dll'.");
    }

    /// <summary>Runs the suite as the plan says, with the folder of manifests when given, and reads its report.</summary>
    public static async Task<Report> RunAsync(Plan plan, string? manifests, TimeSpan timeout, CancellationToken cancellationToken)
    {
        var reports = Path.Combine(Path.GetTempPath(), "dwis-conformance-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(reports);
        if (!OperatingSystem.IsWindows())
        {
            // The suite runs as the image's own user: the folder must take its file.
            File.SetUnixFileMode(reports, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute | UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherWrite | UnixFileMode.OtherExecute);
        }

        var reportFile = Path.Combine(reports, "report.json");
        try
        {
            var arguments = Arguments(plan, Trimmed(manifests) is { } m ? Path.GetFullPath(m) : null, reports);
            var start = new ProcessStartInfo(plan.Command[0])
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            foreach (var argument in arguments)
            {
                start.ArgumentList.Add(argument);
            }

            // Docker Desktop's shell on Windows would otherwise turn /manifests into a Windows path.
            start.Environment["MSYS_NO_PATHCONV"] = "1";

            using var process = new Process { StartInfo = start };
            process.Start();
            var output = process.StandardOutput.ReadToEndAsync(cancellationToken);
            var errors = process.StandardError.ReadToEndAsync(cancellationToken);
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            limit.CancelAfter(timeout);
            var timedOut = false;
            try
            {
                await process.WaitForExitAsync(limit.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                timedOut = true;
                try
                {
                    process.Kill(entireProcessTree: true);
                }
                catch (InvalidOperationException)
                {
                }
            }

            var stdout = await output.ConfigureAwait(false);
            var stderr = await errors.ConfigureAwait(false);
            var (checks, summary) = File.Exists(reportFile) ? ParseReport(await File.ReadAllTextAsync(reportFile, cancellationToken).ConfigureAwait(false)) : ParseLines(stdout);
            var exitCode = timedOut ? -1 : process.ExitCode;
            var tail = checks.Count == 0 || exitCode == 2 ? Tail(stdout + "\n" + stderr, 2000) : "";
            return new Report(plan, exitCode, timedOut, checks, timedOut ? $"the suite did not finish within {timeout.TotalSeconds:0} seconds" : summary, tail);
        }
        finally
        {
            try
            {
                Directory.Delete(reports, recursive: true);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }

    /// <summary>The arguments after the program: the mounts on the Docker way, the endpoint, the manifests, the report file.</summary>
    public static List<string> Arguments(Plan plan, string? manifests, string reports)
    {
        var arguments = new List<string>(plan.Command.Skip(1));
        if (plan.Route == "image")
        {
            var image = arguments[^1];
            arguments.RemoveAt(arguments.Count - 1);
            arguments.AddRange(["-v", $"{reports}:/reports"]);
            if (manifests is not null)
            {
                arguments.AddRange(["-v", $"{manifests}:/manifests:ro"]);
            }

            arguments.Add(image);
            arguments.AddRange(["--endpoint", plan.Endpoint, "--report-json", "/reports/report.json"]);
            if (manifests is not null)
            {
                arguments.AddRange(["--manifests", "/manifests"]);
            }
        }
        else
        {
            arguments.AddRange(["--endpoint", plan.Endpoint, "--report-json", Path.Combine(reports, "report.json")]);
            if (manifests is not null)
            {
                arguments.AddRange(["--manifests", manifests]);
            }
        }

        return arguments;
    }

    /// <summary>The checks from the suite's JSON report (<c>checks[]</c> with <c>id</c>, <c>name</c>, <c>passed</c>, <c>skipped</c>, <c>reason</c>, <c>ms</c>) and a summary from its counts.</summary>
    public static (IReadOnlyList<Check> Checks, string Summary) ParseReport(string json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        var checks = new List<Check>();
        if (root.TryGetProperty("checks", out var items))
        {
            foreach (var item in items.EnumerateArray())
            {
                var skipped = item.TryGetProperty("skipped", out var s) && s.GetBoolean();
                var passed = item.TryGetProperty("passed", out var p) && p.GetBoolean();
                var reason = item.TryGetProperty("reason", out var r) && r.ValueKind == JsonValueKind.String ? r.GetString() : null;
                long? ms = item.TryGetProperty("ms", out var t) && t.ValueKind == JsonValueKind.Number ? t.GetInt64() : null;
                checks.Add(new Check(item.GetProperty("id").GetString() ?? "", item.GetProperty("name").GetString() ?? "", skipped ? "skip" : passed ? "pass" : "fail", string.IsNullOrEmpty(reason) ? null : reason, skipped ? null : ms));
            }
        }

        var failed = checks.Count(c => c.Outcome == "fail");
        var summary = $"{(failed == 0 ? "every check passed" : "FAILED")} ({checks.Count(c => c.Outcome == "pass")} passed, {failed} failed, {checks.Count(c => c.Outcome == "skip")} skipped)";
        return (checks, summary);
    }

    /// <summary>
    /// The checks from the suite's lines when no report file came (<c>PASS  C-01 name (12 ms)</c>,
    /// <c>FAIL  C-03 name: reason (5 ms)</c>, <c>SKIP  C-13 name: reason</c>; the reason is what follows the last
    /// ": ", since a name may hold one) and its summary line.
    /// </summary>
    public static (IReadOnlyList<Check> Checks, string Summary) ParseLines(string output)
    {
        var checks = new List<Check>();
        var summary = "";
        foreach (var raw in output.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            var match = CheckLine().Match(line);
            if (match.Success)
            {
                var outcome = match.Groups["outcome"].Value switch { "PASS" => "pass", "FAIL" => "fail", _ => "skip" };
                var text = match.Groups["text"].Value;
                string? reason = null;
                if (outcome != "pass")
                {
                    var at = text.LastIndexOf(": ", StringComparison.Ordinal);
                    if (at > 0)
                    {
                        reason = text[(at + 2)..];
                        text = text[..at];
                    }
                }

                long? ms = match.Groups["ms"].Success ? long.Parse(match.Groups["ms"].Value, CultureInfo.InvariantCulture) : null;
                checks.Add(new Check(match.Groups["id"].Value, text, outcome, reason, ms));
            }
            else if (line.StartsWith("conformance:", StringComparison.Ordinal))
            {
                summary = line["conformance:".Length..].Trim();
            }
        }

        return (checks, summary);
    }

    /// <summary>The command as one line, for the answer.</summary>
    public static string Line(Plan plan) => string.Join(' ', plan.Command) + " --endpoint " + plan.Endpoint;

    private static string? Trimmed(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    private static bool IsLocalhost(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && (uri.IsLoopback || uri.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase));

    /// <summary>A command line split on spaces, with double quotes around an argument that holds one.</summary>
    public static List<string> Split(string line)
    {
        var parts = new List<string>();
        var current = new StringBuilder();
        var quoted = false;
        foreach (var c in line)
        {
            if (c == '"')
            {
                quoted = !quoted;
            }
            else if (c == ' ' && !quoted)
            {
                if (current.Length > 0)
                {
                    parts.Add(current.ToString());
                    current.Clear();
                }
            }
            else
            {
                current.Append(c);
            }
        }

        if (current.Length > 0)
        {
            parts.Add(current.ToString());
        }

        return parts;
    }

    /// <summary>True when a program of that name is on the PATH (with .exe or .cmd on Windows).</summary>
    public static bool OnPath(string program)
    {
        var path = Environment.GetEnvironmentVariable("PATH") ?? "";
        var names = OperatingSystem.IsWindows() ? [program + ".exe", program + ".cmd", program + ".bat", program] : new[] { program };
        return path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries).Any(dir => names.Any(n => File.Exists(Path.Combine(dir.Trim('"'), n))));
    }

    private static string Tail(string text, int length) => text.Length <= length ? text.Trim() : text[^length..].Trim();

    [GeneratedRegex(@"^(?<outcome>PASS|FAIL|SKIP)\s+(?<id>C-\d\d)\s+(?<text>.*?)(?:\s\((?<ms>\d+) ms\))?\s*$")]
    private static partial Regex CheckLine();
}
