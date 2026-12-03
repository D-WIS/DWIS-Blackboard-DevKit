using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace DWIS.DevKit.Mcp;

/// <summary>
/// The query templates behind <c>find_signals</c> (Appendix I.3): a data point is typed by its prototype class
/// (<c>?dataPoint a dwis:SPP</c>), measures a quantity (<c>dwis:IsOfMeasurableQuantity</c>, an individual typed by
/// the quantity class), sits at a piece of equipment (<c>dwis:IsLocatedAtEquipment</c>, typed by the equipment
/// class) and carries its value in a signal (<c>dwis:HasDynamicValue</c>, the OPC UA variable). The data points of
/// a provider live under <c>http://d-wis.org/{provider}/</c>. The inferred graph of every manifest (Appendix C.6)
/// types each data point by every superclass too, so a broad class such as <c>PrototypeData</c> finds everything.
/// </summary>
internal static partial class SignalQuery
{
    private const string Dwis = "http://d-wis.org/";

    /// <summary>The SPARQL for the criteria given; <see cref="ArgumentException"/> when none is, or one is malformed.</summary>
    public static string Build(string? prototype, string? quantity, string? equipment, string? provider)
    {
        if (IsEmpty(prototype) && IsEmpty(quantity) && IsEmpty(equipment) && IsEmpty(provider))
        {
            throw new ArgumentException("Give at least one criterion: the prototype class, the quantity class, the equipment class or the provider.");
        }

        var sparql = new StringBuilder();
        sparql.Append("PREFIX dwis: <").Append(Dwis).Append(">\n");
        sparql.Append("SELECT ?signal ?dataPoint WHERE {\n");
        sparql.Append("  ?dataPoint dwis:HasDynamicValue ?signal .\n");
        if (!IsEmpty(prototype))
        {
            sparql.Append(CultureInfo.InvariantCulture, $"  ?dataPoint a {Term(prototype, "prototype")} .\n");
        }

        if (!IsEmpty(quantity))
        {
            sparql.Append(CultureInfo.InvariantCulture, $"  ?dataPoint dwis:IsOfMeasurableQuantity ?quantity .\n  ?quantity a {Term(quantity, "quantity")} .\n");
        }

        if (!IsEmpty(equipment))
        {
            sparql.Append(CultureInfo.InvariantCulture, $"  ?dataPoint dwis:IsLocatedAtEquipment ?equipment .\n  ?equipment a {Term(equipment, "equipment")} .\n");
        }

        if (!IsEmpty(provider))
        {
            var name = provider!.Trim();
            if (!NameRegex().IsMatch(name))
            {
                throw new ArgumentException($"The provider '{name}' is not a plain name (letters, digits, '_', '-' and '.').");
            }

            sparql.Append(CultureInfo.InvariantCulture, $"  FILTER(STRSTARTS(STR(?dataPoint), \"{Dwis}{name}/\"))\n");
        }

        sparql.Append('}');
        return sparql.ToString();
    }

    /// <summary>A class as the query names it: a full IRI in angle brackets, else <c>dwis:</c> and the name (a <c>dwis:</c> or <c>ddhub:</c> prefix given is dropped).</summary>
    private static string Term(string? value, string what)
    {
        var name = value!.Trim();
        if (name.Contains("://", StringComparison.Ordinal))
        {
            if (name.Any(char.IsWhiteSpace) || name.Contains('>', StringComparison.Ordinal))
            {
                throw new ArgumentException($"The {what} '{name}' is not an IRI.");
            }

            return "<" + name + ">";
        }

        foreach (var prefix in new[] { "dwis:", "ddhub:" })
        {
            if (name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                name = name[prefix.Length..];
                break;
            }
        }

        if (!NameRegex().IsMatch(name))
        {
            throw new ArgumentException($"The {what} '{name}' is not a vocabulary class name (letters, digits, '_', '-' and '.') nor an IRI.");
        }

        return "dwis:" + name;
    }

    private static bool IsEmpty(string? value) => string.IsNullOrWhiteSpace(value);

    [GeneratedRegex("^[A-Za-z0-9_.-]+$")]
    private static partial Regex NameRegex();
}
