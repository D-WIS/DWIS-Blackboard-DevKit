using System.Globalization;
using System.Text;
using System.Text.Json;

namespace DWIS.DevKit.Mcp;

/// <summary>
/// The query behind <c>vocabulary_search</c> (Appendix I.3, decision D-79): the vocabulary graphs of the
/// Blackboard asked through the semantic service's SPARQL endpoint, so that the assistant sees exactly the
/// vocabulary version the Blackboard validates against. A term is a class, a verb (object property), an
/// attribute (datatype property) or a unit or quantity individual (<c>http://d-wis.org/UnitAndQuantity/…</c>,
/// what a manifest names in <c>IsOfMeasurableQuantity</c> and <c>HasUnitOfMeasure</c>). Every word of the
/// search must appear in the term's name or definition; the store orders the answer so that an exact name
/// comes first, then names starting with the search, then names holding its words run together, then the
/// rest alphabetically. The shipped vocabulary is
/// closed (decision D-47): the parents are every ancestor, not only the direct one.
/// </summary>
internal static class VocabularySearch
{
    /// <summary>The kinds a search can be limited to, as the tool names them.</summary>
    public static readonly string[] Kinds = ["class", "verb", "attribute", "individual"];

    private const string Dwis = "http://d-wis.org/";
    private const string Units = "http://d-wis.org/UnitAndQuantity/";
    private const string Owl = "http://www.w3.org/2002/07/owl#";

    /// <summary>
    /// The SPARQL for the search; <see cref="ArgumentException"/> when the text is empty or the kind unknown.
    /// Asks for one row more than <paramref name="limit"/> so that the caller knows when the answer is cut.
    /// </summary>
    public static string Build(string? text, string? kind, int limit)
    {
        var words = (text ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(w => w.ToLowerInvariant()).Distinct().ToArray();
        if (words.Length == 0)
        {
            throw new ArgumentException("Give a word or a few words to look for: a name (SPP, HasDynamicValue), part of one (pressure), or a word of the definition (standpipe).");
        }

        if (limit < 1)
        {
            throw new ArgumentException("The limit is at least 1.");
        }

        var kinds = KindFilter(kind);
        var whole = string.Join(' ', words);
        var joined = string.Concat(words);
        var sparql = new StringBuilder();
        sparql.Append("PREFIX rdfs: <http://www.w3.org/2000/01/rdf-schema#>\nPREFIX owl: <").Append(Owl).Append(">\n");
        sparql.Append("SELECT ?term ?kind ?name (SAMPLE(?comment) AS ?definition)\n");
        sparql.Append("  (GROUP_CONCAT(DISTINCT STR(?parent); separator=\" \") AS ?parents)\n");
        sparql.Append("  (GROUP_CONCAT(DISTINCT STR(?domain); separator=\" \") AS ?domains)\n");
        sparql.Append("  (GROUP_CONCAT(DISTINCT STR(?range); separator=\" \") AS ?ranges)\n");
        sparql.Append("WHERE {\n");
        if (kinds.Schema.Length > 0)
        {
            sparql.Append("  {\n    VALUES ?kind { ").Append(string.Join(' ', kinds.Schema)).Append(" }\n");
            sparql.Append("    ?term a ?kind .\n");
            sparql.Append(CultureInfo.InvariantCulture, $"    FILTER(STRSTARTS(STR(?term), \"{Dwis}\") && !STRSTARTS(STR(?term), \"{Units}\"))\n");
            sparql.Append("    OPTIONAL { ?term rdfs:comment ?comment }\n");
            sparql.Append("    OPTIONAL { ?term rdfs:subClassOf ?parent . FILTER(isIRI(?parent)) }\n");
            sparql.Append("    OPTIONAL { ?term rdfs:subPropertyOf ?parent . FILTER(isIRI(?parent)) }\n");
            sparql.Append("    OPTIONAL { ?term rdfs:domain ?domain . FILTER(isIRI(?domain)) }\n");
            sparql.Append("    OPTIONAL { ?term rdfs:range ?range . FILTER(isIRI(?range)) }\n");
            sparql.Append("  }\n");
        }

        if (kinds.Individuals)
        {
            sparql.Append(kinds.Schema.Length > 0 ? "  UNION {\n" : "  {\n");
            sparql.Append("    ?term a ?parent .\n");
            sparql.Append(CultureInfo.InvariantCulture, $"    FILTER(STRSTARTS(STR(?term), \"{Units}\") && isIRI(?parent))\n");
            sparql.Append("    BIND(owl:NamedIndividual AS ?kind)\n");
            sparql.Append("  }\n");
        }

        sparql.Append("  BIND(REPLACE(STR(?term), \"^.*/\", \"\") AS ?name)\n");
        foreach (var word in words)
        {
            sparql.Append(CultureInfo.InvariantCulture, $"  FILTER(CONTAINS(LCASE(?name), \"{Escape(word)}\") || CONTAINS(LCASE(STR(?comment)), \"{Escape(word)}\"))\n");
        }

        sparql.Append("}\nGROUP BY ?term ?kind ?name\n");
        // An exact name first, then a name that starts with the search, then a name holding the words run together
        // ("top drive" finds TopDrive before the terms whose definition mentions one), then the alphabet.
        sparql.Append(CultureInfo.InvariantCulture, $"ORDER BY (LCASE(?name) != \"{Escape(whole)}\") (!STRSTARTS(LCASE(?name), \"{Escape(joined)}\")) (!CONTAINS(LCASE(?name), \"{Escape(joined)}\")) ?name\n");
        sparql.Append(CultureInfo.InvariantCulture, $"LIMIT {limit + 1}");
        return sparql.ToString();
    }

    /// <summary>The terms of a SPARQL results JSON answer, in its order; at most <paramref name="limit"/> and whether more matched.</summary>
    public static (IReadOnlyList<Term> Terms, bool More) Read(string resultsJson, int limit)
    {
        using var document = JsonDocument.Parse(resultsJson);
        var bindings = document.RootElement.GetProperty("results").GetProperty("bindings");
        var terms = new List<Term>();
        foreach (var row in bindings.EnumerateArray())
        {
            if (terms.Count == limit)
            {
                return (terms, true);
            }

            var iri = Value(row, "term") ?? "";
            terms.Add(new Term(
                Name: Value(row, "name") ?? iri,
                Iri: iri,
                Kind: KindName(Value(row, "kind")),
                Definition: Value(row, "definition")?.Trim(),
                Parents: Names(Value(row, "parents")),
                Domain: Names(Value(row, "domains")),
                Range: Names(Value(row, "ranges"))));
        }

        return (terms, false);
    }

    /// <summary>A term as the tool answers it: names compact (<c>dwis:SPP</c>, <c>uq:Bar</c>), the IRI in full.</summary>
    public sealed record Term(string Name, string Iri, string Kind, string? Definition, string[] Parents, string[] Domain, string[] Range);

    /// <summary>A compact name for an IRI of the vocabulary: <c>dwis:X</c>, <c>uq:X</c> for the unit and quantity individuals, else the IRI.</summary>
    public static string Compact(string iri) =>
        iri.StartsWith(Units, StringComparison.Ordinal) ? "uq:" + iri[Units.Length..]
        : iri.StartsWith(Dwis, StringComparison.Ordinal) && !iri[Dwis.Length..].Contains('/', StringComparison.Ordinal) ? "dwis:" + iri[Dwis.Length..]
        : iri;

    private static (string[] Schema, bool Individuals) KindFilter(string? kind)
    {
        var wanted = (kind ?? "").Trim().ToLowerInvariant();
        return wanted switch
        {
            "" or "all" => (["owl:Class", "owl:ObjectProperty", "owl:DatatypeProperty"], true),
            "class" => (["owl:Class"], false),
            "verb" => (["owl:ObjectProperty"], false),
            "attribute" => (["owl:DatatypeProperty"], false),
            "individual" => ([], true),
            _ => throw new ArgumentException($"The kind '{kind}' is unknown: class, verb, attribute or individual (a unit or a quantity), or nothing for all."),
        };
    }

    private static string KindName(string? kindIri) => kindIri switch
    {
        Owl + "Class" => "class",
        Owl + "ObjectProperty" => "verb",
        Owl + "DatatypeProperty" => "attribute",
        Owl + "NamedIndividual" => "individual",
        _ => kindIri ?? "",
    };

    private static string? Value(JsonElement row, string variable) =>
        row.TryGetProperty(variable, out var cell) && cell.TryGetProperty("value", out var value) ? value.GetString() : null;

    private static string[] Names(string? spaceSeparated) =>
        (spaceSeparated ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(iri => iri != Owl + "Thing" && iri != Owl + "NamedIndividual")
            .Select(Compact).Order(StringComparer.Ordinal).ToArray();

    /// <summary>The word inside a SPARQL string literal: quotes, backslashes and line breaks escaped.</summary>
    private static string Escape(string word) =>
        word.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal)
            .Replace("\n", " ", StringComparison.Ordinal).Replace("\r", " ", StringComparison.Ordinal);
}
