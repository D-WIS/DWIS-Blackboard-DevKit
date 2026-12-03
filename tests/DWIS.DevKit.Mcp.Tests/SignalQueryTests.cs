using DWIS.DevKit.Mcp;

namespace DWIS.DevKit.Mcp.Tests;

/// <summary>The query templates of <c>find_signals</c> (Appendix I.3), no Blackboard needed.</summary>
public sealed class SignalQueryTests
{
    [Fact]
    public void A_prototype_alone_types_the_data_point()
    {
        var sparql = SignalQuery.Build("SPP", null, null, null);

        sparql.Should().StartWith("PREFIX dwis: <http://d-wis.org/>");
        sparql.Should().Contain("?dataPoint dwis:HasDynamicValue ?signal .");
        sparql.Should().Contain("?dataPoint a dwis:SPP .");
        sparql.Should().NotContain("IsOfMeasurableQuantity").And.NotContain("IsLocatedAtEquipment").And.NotContain("FILTER");
    }

    [Fact]
    public void All_four_criteria_make_the_full_pattern()
    {
        var sparql = SignalQuery.Build("dwis:SPP", "ddhub:PressureDrillingQuantity", "http://d-wis.org/MudStandpipe", "SmartConnect");

        sparql.Should().Contain("?dataPoint a dwis:SPP .");
        sparql.Should().Contain("?dataPoint dwis:IsOfMeasurableQuantity ?quantity .").And.Contain("?quantity a dwis:PressureDrillingQuantity .");
        sparql.Should().Contain("?dataPoint dwis:IsLocatedAtEquipment ?equipment .").And.Contain("?equipment a <http://d-wis.org/MudStandpipe> .");
        sparql.Should().Contain("FILTER(STRSTARTS(STR(?dataPoint), \"http://d-wis.org/SmartConnect/\"))");
        sparql.Should().EndWith("}");
    }

    [Fact]
    public void No_criterion_is_refused()
    {
        var act = () => SignalQuery.Build(null, " ", "", null);

        act.Should().Throw<ArgumentException>().WithMessage("*at least one criterion*");
    }

    [Theory]
    [InlineData("SPP WOB", null)]
    [InlineData("dwis:", null)]
    [InlineData(null, "Smart Connect")]
    [InlineData(null, "a/../b")]
    public void A_malformed_name_is_refused_before_any_query_runs(string? prototype, string? provider)
    {
        var act = () => SignalQuery.Build(prototype, null, null, provider);

        act.Should().Throw<ArgumentException>();
    }
}
