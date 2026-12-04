using DWIS.DevKit.Mcp;

namespace DWIS.DevKit.Mcp.Tests;

/// <summary>The query behind <c>vocabulary_search</c> (Appendix I.3, decision D-79) and the reading of its answer, no Blackboard needed.</summary>
public sealed class VocabularySearchTests
{
    [Fact]
    public void Every_word_must_match_the_name_or_the_definition_and_the_exact_name_comes_first()
    {
        var sparql = VocabularySearch.Build("Standpipe Pressure", null, 20);

        sparql.Should().Contain("VALUES ?kind { owl:Class owl:ObjectProperty owl:DatatypeProperty }");
        sparql.Should().Contain("BIND(owl:NamedIndividual AS ?kind)", "the unit and quantity individuals are searched too");
        sparql.Should().Contain("FILTER(CONTAINS(LCASE(?name), \"standpipe\") || CONTAINS(LCASE(STR(?comment)), \"standpipe\"))");
        sparql.Should().Contain("FILTER(CONTAINS(LCASE(?name), \"pressure\") || CONTAINS(LCASE(STR(?comment)), \"pressure\"))");
        sparql.Should().Contain("ORDER BY (LCASE(?name) != \"standpipe pressure\") (!STRSTARTS(LCASE(?name), \"standpipepressure\")) (!CONTAINS(LCASE(?name), \"standpipepressure\")) ?name");
        sparql.Should().EndWith("LIMIT 21", "one row more than the limit tells whether the answer is cut");
    }

    [Theory]
    [InlineData("class", "VALUES ?kind { owl:Class }", false)]
    [InlineData("verb", "VALUES ?kind { owl:ObjectProperty }", false)]
    [InlineData("attribute", "VALUES ?kind { owl:DatatypeProperty }", false)]
    [InlineData("individual", "BIND(owl:NamedIndividual AS ?kind)", true)]
    public void A_kind_limits_the_search(string kind, string expected, bool individualsOnly)
    {
        var sparql = VocabularySearch.Build("bar", kind, 5);

        sparql.Should().Contain(expected);
        (!sparql.Contains("VALUES ?kind", StringComparison.Ordinal)).Should().Be(individualsOnly);
        sparql.Should().NotContain("UNION");
    }

    [Theory]
    [InlineData("", null, 20)]
    [InlineData("   ", null, 20)]
    [InlineData("spp", "unit", 20)]
    [InlineData("spp", null, 0)]
    public void An_empty_search_an_unknown_kind_or_no_limit_is_refused(string text, string? kind, int limit)
    {
        var act = () => VocabularySearch.Build(text, kind, limit);

        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void A_quote_in_the_search_cannot_break_out_of_the_literal()
    {
        var sparql = VocabularySearch.Build("a\"b\\c", null, 20);

        sparql.Should().Contain("\"a\\\"b\\\\c\"");
    }

    [Fact]
    public void The_answer_is_read_into_terms_with_compact_names_and_the_cut_is_reported()
    {
        const string json = """
            { "head": { "vars": ["term", "kind", "name", "definition", "parents", "domains", "ranges"] },
              "results": { "bindings": [
                { "term": { "type": "uri", "value": "http://d-wis.org/HasDynamicValue" }, "kind": { "type": "uri", "value": "http://www.w3.org/2002/07/owl#ObjectProperty" },
                  "name": { "type": "literal", "value": "HasDynamicValue" }, "definition": { "type": "literal", "value": "Indicates that the value is a time-varying drilling signal.\n" },
                  "parents": { "type": "literal", "value": "http://d-wis.org/HasValue http://d-wis.org/DWISVerb" },
                  "domains": { "type": "literal", "value": "http://d-wis.org/DrillingDataPoint" }, "ranges": { "type": "literal", "value": "http://d-wis.org/DynamicDrillingSignal" } },
                { "term": { "type": "uri", "value": "http://d-wis.org/UnitAndQuantity/Bar" }, "kind": { "type": "uri", "value": "http://www.w3.org/2002/07/owl#NamedIndividual" },
                  "name": { "type": "literal", "value": "Bar" }, "parents": { "type": "literal", "value": "http://d-wis.org/Bar http://d-wis.org/Unit http://www.w3.org/2002/07/owl#NamedIndividual" },
                  "domains": { "type": "literal", "value": "" }, "ranges": { "type": "literal", "value": "" } },
                { "term": { "type": "uri", "value": "http://d-wis.org/Barrel" }, "kind": { "type": "uri", "value": "http://www.w3.org/2002/07/owl#Class" }, "name": { "type": "literal", "value": "Barrel" } }
              ] } }
            """;

        var (terms, more) = VocabularySearch.Read(json, 2);

        more.Should().BeTrue("three rows came back for a limit of two");
        terms.Should().HaveCount(2);
        terms[0].Should().BeEquivalentTo(new VocabularySearch.Term("HasDynamicValue", "http://d-wis.org/HasDynamicValue", "verb", "Indicates that the value is a time-varying drilling signal.",
            ["dwis:DWISVerb", "dwis:HasValue"], ["dwis:DrillingDataPoint"], ["dwis:DynamicDrillingSignal"]));
        terms[1].Kind.Should().Be("individual");
        terms[1].Parents.Should().Equal("dwis:Bar", "dwis:Unit");
        terms[1].Definition.Should().BeNull();
        VocabularySearch.Compact(terms[1].Iri).Should().Be("uq:Bar");
        VocabularySearch.Compact("http://example.org/x").Should().Be("http://example.org/x");
    }
}
