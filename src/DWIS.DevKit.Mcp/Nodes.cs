using System.Globalization;
using System.Text.Json;
using DWIS.Client.ReferenceImplementation.OPCFoundation;
using Opc.Ua;

namespace DWIS.DevKit.Mcp;

/// <summary>
/// OPC UA node ids as the tools exchange them: the numeric form <c>ns=2;s=Provider.variable</c> (what
/// <c>inject_manifest</c> answers) and the expanded form <c>nsu=http://ddhub.no/Provider/Variables/;s=Provider.variable</c>
/// (what <c>query</c> and <c>find_signals</c> answer), and the values read and written on them.
/// </summary>
internal static class Nodes
{
    /// <summary>The node id for the client's session; <see cref="ArgumentException"/> when the text is neither form or names a namespace the Blackboard lacks.</summary>
    public static NodeId Parse(DWISClientOPCF client, string text)
    {
        var trimmed = (text ?? "").Trim();
        if (trimmed.Length == 0)
        {
            throw new ArgumentException("A node id is empty.");
        }

        try
        {
            if (trimmed.StartsWith("nsu=", StringComparison.Ordinal))
            {
                var expanded = ExpandedNodeId.Parse(trimmed);
                if (!client.GetNameSpaceIndex(expanded.NamespaceUri, out var index))
                {
                    throw new ArgumentException($"The namespace {expanded.NamespaceUri} of '{trimmed}' is not on this Blackboard: no live manifest declares it.");
                }

                return new NodeId(expanded.Identifier, index);
            }

            var node = NodeId.Parse(trimmed);
            if (node.IsNullNodeId)
            {
                throw new ArgumentException($"'{trimmed}' is not a node id.");
            }

            return node;
        }
        catch (ServiceResultException e)
        {
            throw new ArgumentException($"'{trimmed}' is not a node id (ns=2;s=Provider.variable or nsu=http://ddhub.no/Provider/Variables/;s=Provider.variable): {e.Message}", e);
        }
    }

    /// <summary>The numeric form of a node id.</summary>
    public static string Text(NodeId node) => $"ns={node.NamespaceIndex};s={node.Identifier}";

    /// <summary>The validity flag of a provided variable: the boolean node <c>{id}_validitySignal</c> in the same namespace (Appendix H.5, C-04).</summary>
    public static NodeId Validity(NodeId variable) => new($"{variable.Identifier}_validitySignal", variable.NamespaceIndex);

    /// <summary>True when the node is a validity flag itself.</summary>
    public static bool IsValidity(NodeId node) => node.Identifier is string s && s.EndsWith("_validitySignal", StringComparison.Ordinal);

    /// <summary>A value read from OPC UA as something JSON holds: the primitives as they are, arrays element by element, the rest as text.</summary>
    public static object? Json(object? value) => value switch
    {
        null => null,
        bool or string or double or float or int or long or short or byte or sbyte or ushort or uint or ulong or decimal => value,
        DateTime d => d.ToString("o", CultureInfo.InvariantCulture),
        Array a => a.Cast<object?>().Select(Json).ToArray(),
        _ => value.ToString(),
    };

    /// <summary>The .NET type name an assistant can read, for the value of a node.</summary>
    public static string? TypeName(object? value) => value switch
    {
        null => null,
        bool => "boolean",
        string => "string",
        double or float or decimal => "double",
        int or long or short or byte or sbyte or ushort or uint or ulong => "integer",
        DateTime => "dateTime",
        Array a => $"array of {a.Length}",
        _ => value.GetType().Name,
    };

    /// <summary>
    /// A JSON value as the value to write on a node: converted to the type of the node's current value when it has one
    /// (an integer node takes 3, a double node 3.0), a number as a double otherwise (the type most manifests declare).
    /// <see cref="ArgumentException"/> when the JSON is not a number, a boolean or a string, or cannot become the node's type.
    /// </summary>
    public static object ToWrite(JsonElement value, object? current)
    {
        object raw = value.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.String => value.GetString()!,
            JsonValueKind.Number => value.TryGetInt64(out var l) ? l : value.GetDouble(),
            _ => throw new ArgumentException($"A value to write is a number, a boolean or a string, not {value.ValueKind}."),
        };

        if (current is null || current is Array)
        {
            return raw is long whole ? (double)whole : raw;
        }

        if (current.GetType() == raw.GetType())
        {
            return raw;
        }

        try
        {
            return Convert.ChangeType(raw, current.GetType(), CultureInfo.InvariantCulture);
        }
        catch (Exception e) when (e is InvalidCastException or FormatException or OverflowException)
        {
            throw new ArgumentException($"The value {value.GetRawText()} cannot be written as {TypeName(current)}, the type of the node's current value.", e);
        }
    }
}
