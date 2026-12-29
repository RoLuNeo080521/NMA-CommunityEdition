using FluentAssertions;
using NexusMods.Games.CreationEngine.Loot;

namespace NexusMods.Games.CreationEngine.Tests.Loot;

public class LootMasterlistTests
{
    private const string Content = """
        prelude:
          common:
            - &someMessage
              type: say
              content: 'Some message'
            - &framework
              name: 'Framework.esm'
              display: '[Some Framework](https://example.com)'
        bash_tags: [ 'Delev' ]
        groups:
          - name: 'Fixes'
          - name: 'default'
            after: [ 'Fixes' ]
          - name: &late 'Late Loaders'
            description: 'Some group'
            after: [ 'default' ]
          - name: 'Patches'
            after: [ *late ]
        plugins:
          - name: 'Some Fix.esp'
            group: 'Fixes'
            msg: [ *someMessage ]
          - name: 'Weather.esp'
            group: *late
            after:
              - 'Lights.esp'
              - name: 'Snow.esp'
                condition: 'active("Rain.esp")'
            req:
              - <<: *framework
              - '../skse64_loader.exe'
          - name: 'Weather( - .+)?\.esp'
            group: 'Patches'
            after: [ 'Roads.esp' ]
          - name: 'Nothing To Say.esp'
            url: [ 'https://example.com' ]
        """;

    [Fact]
    public void Plugins_HaveTheRulesOfTheirNameAndOfPatterns()
    {
        var list = LootMasterlist.Parse(Content);

        var weather = list.GetPlugin("weather.ESP");
        weather.Group.Should().Be("Late Loaders", "the entry with its name is more precise than the pattern");
        weather.After.Should().Equal(("Lights.esp", null), ("Snow.esp", "active(\"Rain.esp\")"), ("Framework.esm", null), ("../skse64_loader.exe", null), ("Roads.esp", null));

        var patch = list.GetPlugin("Weather - Patch.esp");
        patch.Group.Should().Be("Patches");
        patch.After.Should().Equal(("Roads.esp", null));

        foreach (var name in (string[])["Unknown.esp", "Nothing To Say.esp", "My Weather.esp", "Weather.esp.bak"])
        {
            list.GetPlugin(name).Should().BeEquivalentTo(new LootMasterlist.Plugin("default", []));
        }
    }

    [Theory]
    [InlineData("Late Loaders", "default", true)]
    [InlineData("Patches", "Fixes", true)]
    [InlineData("patches", "FIXES", true)]
    [InlineData("Fixes", "Patches", false)]
    [InlineData("default", "default", false)]
    [InlineData("default", "Unknown", false)]
    [InlineData("Unknown", "default", false)]
    public void Groups_ComeAfterAllThePreviousOnes(string group, string otherGroup, bool expected)
    {
        LootMasterlist.Parse(Content).IsGroupAfter(group, otherGroup).Should().Be(expected);
    }

    [Theory]
    [InlineData("")]
    [InlineData("404: Not Found")]
    [InlineData("plugins: 12")]
    [InlineData("plugins: [ { name: 'a.esp', group: [ 1 ] } ]")]
    [InlineData("plugins: [ { name: '(.esp', group: 'default' }, { name: '(|', group: 'default' } ]")]
    [InlineData("groups: [ { name: 'a' }, { name: 'a' } ]")]
    [InlineData("plugins: [ *unknown ]")]
    [InlineData("{ not yaml")]
    public void OtherContent_IsInvalid(string content)
    {
        var act = () => LootMasterlist.Parse(content);
        act.Should().Throw<InvalidDataException>();
    }

    [Theory]
    [InlineData("active(\"a.esp\")", true)]
    [InlineData("file(\"A.ESP\")", true)]
    [InlineData("active(\"x.esp\")", false)]
    [InlineData("active(\"(a|x)\\.esp\")", true)]
    [InlineData("is_master(\"m.esp\")", true)]
    [InlineData("is_master(\"a.esp\")", false)]
    [InlineData("is_master(\"x.esp\")", false)]
    [InlineData("not active(\"x.esp\")", true)]
    [InlineData("active(\"a.esp\") and active(\"x.esp\")", false)]
    [InlineData("active(\"a.esp\") or active(\"x.esp\") and active(\"x.esp\")", true)]
    [InlineData("(active(\"a.esp\") or active(\"x.esp\")) and active(\"x.esp\")", false)]
    [InlineData("not (is_master(\"a.esp\") or not active(\"m.esp\"))", true)]
    [InlineData("(is_master(\"a.esp\") and is_master(\"m.esp\")) or (not is_master(\"a.esp\") and not is_master(\"m.esp\"))", false)]
    [InlineData("version(\"x.esp\", >=, \"1.0\")", false)]
    [InlineData("checksum(\"x.esp\", 6ABC1129) or active(\"a.esp\")", true)]
    [InlineData("version(\"a.esp\", >=, \"1.0\")", null)]
    [InlineData("version(\"a.esp\", >=, \"1.0\") or active(\"a.esp\")", true)]
    [InlineData("version(\"a.esp\", >=, \"1.0\") and active(\"x.esp\")", false)]
    [InlineData("not version(\"a.esp\", >=, \"1.0\")", null)]
    [InlineData("file(\"../skse64_loader.exe\")", null)]
    [InlineData("file(\"SKSE/Plugins/a.esp\")", null)]
    [InlineData("active(\"a.esp\"", null)]
    [InlineData("active(\"a.esp\") active(\"a.esp\")", null)]
    [InlineData("active(\"a.esp\") $ or active(\"a.esp\")", null)]
    [InlineData("(active(\"a.esp\")", null)]
    [InlineData("", null)]
    public void Conditions_AreEvaluated(string condition, bool? expected)
    {
        var plugins = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase) { ["a.esp"] = false, ["m.esp"] = true };
        LootCondition.Evaluate(condition, plugins).Should().Be(expected);
    }
}
