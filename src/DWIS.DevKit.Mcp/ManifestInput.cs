namespace DWIS.DevKit.Mcp;

/// <summary>A manifest argument of a tool: the JSON text itself, or the path of a file holding it.</summary>
internal static class ManifestInput
{
    /// <summary>The manifest JSON; <see cref="ManifestInputException"/> when the argument is neither JSON nor a file.</summary>
    public static string Read(string? manifest)
    {
        if (string.IsNullOrWhiteSpace(manifest))
        {
            throw new ManifestInputException("Give the manifest as JSON text, or as the path of a .json file holding it.");
        }

        var text = manifest.Trim();
        if (text.StartsWith('{'))
        {
            return text;
        }

        if (File.Exists(text))
        {
            return File.ReadAllText(text);
        }

        var shown = text.Length > 80 ? text[..80] + "…" : text;
        throw new ManifestInputException($"'{shown}' is neither manifest JSON (it does not start with '{{') nor the path of an existing file.");
    }
}

/// <summary>The manifest argument cannot be read; the message says why.</summary>
internal sealed class ManifestInputException : Exception
{
    public ManifestInputException()
    {
    }

    public ManifestInputException(string message) : base(message)
    {
    }

    public ManifestInputException(string message, Exception inner) : base(message, inner)
    {
    }
}
