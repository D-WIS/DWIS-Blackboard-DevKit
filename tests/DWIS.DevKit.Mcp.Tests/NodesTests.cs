using System.Text.Json;
using Opc.Ua;

namespace DWIS.DevKit.Mcp.Tests;

/// <summary>The node ids and values behind read_values and write_values (M6.9), without a Blackboard.</summary>
public sealed class NodesTests
{
    private static readonly double[] Pair = [1.0, 2.0];

    [Fact]
    public void The_numeric_form_and_the_validity_flag()
    {
        var node = new NodeId("SmartConnect.pressureStandPipe", 2);

        Nodes.Text(node).Should().Be("ns=2;s=SmartConnect.pressureStandPipe");
        Nodes.Validity(node).Should().Be(new NodeId("SmartConnect.pressureStandPipe_validitySignal", 2));
        Nodes.IsValidity(node).Should().BeFalse();
        Nodes.IsValidity(Nodes.Validity(node)).Should().BeTrue();
    }

    [Fact]
    public void A_value_read_becomes_something_JSON_holds()
    {
        Nodes.Json(12.5).Should().Be(12.5);
        Nodes.Json(true).Should().Be(true);
        Nodes.Json("text").Should().Be("text");
        Nodes.Json(null).Should().BeNull();
        Nodes.Json(Pair).Should().BeEquivalentTo(new object[] { 1.0, 2.0 });
        Nodes.Json(new DateTime(2026, 12, 8, 10, 0, 0, DateTimeKind.Utc)).Should().Be("2026-12-08T10:00:00.0000000Z");
        Nodes.Json(new NodeId(5)).Should().Be("i=5", "what has no JSON form is its text");
        Nodes.TypeName(3).Should().Be("integer");
        Nodes.TypeName(3.0f).Should().Be("double");
    }

    [Theory]
    [InlineData("3", 2.5, typeof(double), 3.0)]
    [InlineData("3", 2, typeof(int), 3)]
    [InlineData("3.7", 2, typeof(int), 4)]
    [InlineData("3", null, typeof(double), 3.0)]
    [InlineData("true", false, typeof(bool), true)]
    [InlineData("\"12\"", 1.5, typeof(double), 12.0)]
    [InlineData("\"on\"", "off", typeof(string), "on")]
    public void A_JSON_value_takes_the_type_of_the_node(string json, object? current, Type expectedType, object expected)
    {
        var value = Nodes.ToWrite(JsonSerializer.Deserialize<JsonElement>(json), current);

        value.Should().BeOfType(expectedType);
        value.Should().Be(expected);
    }

    [Fact]
    public void A_value_that_cannot_become_the_type_is_refused_with_the_reason()
    {
        var text = JsonSerializer.Deserialize<JsonElement>("\"abc\"");
        var act = () => Nodes.ToWrite(text, 1.5);
        act.Should().Throw<ArgumentException>().WithMessage("*cannot be written as double*");

        var array = JsonSerializer.Deserialize<JsonElement>("[1, 2]");
        var actArray = () => Nodes.ToWrite(array, 1.5);
        actArray.Should().Throw<ArgumentException>().WithMessage("*a number, a boolean or a string*");
    }
}
