using System.Text.RegularExpressions;

namespace DWIS.DevKit.Mcp.Tests;

/// <summary>
/// T-DEV-3 (test plan G, R-DEV-3): each skill loads and its references resolve. A skill is a folder with a
/// SKILL.md whose front matter names it and says when it triggers; every link in it and in its references
/// must point at a file that exists, and every reference file must be reachable from SKILL.md, or an
/// assistant that loads the skill will miss it. The skills folder is copied next to the tests.
/// </summary>
public sealed partial class SkillTests
{
    private static readonly string SkillsRoot = Path.Combine(AppContext.BaseDirectory, "skills");

    public static TheoryData<string> Skills => [.. Directory.GetDirectories(SkillsRoot).Select(d => Path.GetFileName(d)!)];

    [Fact]
    public void The_four_skills_ship()
    {
        // dwis-manifest and dwis-query from milestone 5, dwis-advisor-ready and dwis-client-implementation from M6.10.
        Directory.GetDirectories(SkillsRoot).Select(Path.GetFileName).Should().Contain(["dwis-manifest", "dwis-query", "dwis-advisor-ready", "dwis-client-implementation"]);
    }

    [Theory]
    [MemberData(nameof(Skills))]
    public void The_front_matter_names_the_skill_and_says_when_it_triggers(string skill)
    {
        var text = File.ReadAllText(Path.Combine(SkillsRoot, skill, "SKILL.md"));

        var frontMatter = FrontMatter().Match(text);
        frontMatter.Success.Should().BeTrue("SKILL.md starts with a --- block");
        var fields = frontMatter.Groups[1].Value.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0)
            .ToDictionary(l => l[..l.IndexOf(':', StringComparison.Ordinal)], l => l[(l.IndexOf(':', StringComparison.Ordinal) + 1)..].Trim());
        fields.Should().ContainKey("name").WhoseValue.Should().Be(skill, "the name is the folder's");
        fields.Should().ContainKey("description").WhoseValue.Should().HaveLength(Math.Clamp(fields["description"].Length, 100, 1024), "a description an assistant picks the skill by: a sentence or three, under 1024 characters");
        fields["description"].Should().Contain("Use it when", "the description says when the skill triggers");
    }

    [Theory]
    [MemberData(nameof(Skills))]
    public void Every_link_resolves_and_every_reference_is_linked(string skill)
    {
        var folder = Path.Combine(SkillsRoot, skill);
        var files = Directory.GetFiles(folder, "*.md", SearchOption.AllDirectories);
        var linked = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var broken = new List<string>();
        foreach (var file in files)
        {
            foreach (Match link in Link().Matches(File.ReadAllText(file)))
            {
                var target = link.Groups[1].Value;
                if (target.StartsWith("http://", StringComparison.Ordinal) || target.StartsWith("https://", StringComparison.Ordinal) || target.StartsWith('#'))
                {
                    continue;
                }

                var path = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, target.Split('#')[0]));
                if (File.Exists(path))
                {
                    linked.Add(path);
                }
                else
                {
                    broken.Add($"{Path.GetRelativePath(folder, file)}: {target}");
                }
            }
        }

        broken.Should().BeEmpty("every relative link of {0} points at a file that ships", skill);
        var references = Directory.GetFiles(Path.Combine(folder, "references"), "*", SearchOption.AllDirectories).Select(Path.GetFullPath);
        references.Should().NotBeEmpty("a skill carries its references").And.BeSubsetOf(linked, "a reference nothing links to is never read");
    }

    [GeneratedRegex(@"\A---\r?\n(.*?)\r?\n---", RegexOptions.Singleline)]
    private static partial Regex FrontMatter();

    [GeneratedRegex(@"\]\(([^)\s]+)\)")]
    private static partial Regex Link();
}
