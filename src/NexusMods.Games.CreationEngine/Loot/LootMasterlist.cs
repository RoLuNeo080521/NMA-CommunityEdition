using System.Text.RegularExpressions;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

namespace NexusMods.Games.CreationEngine.Loot;

/// <summary>
/// The rules of LOOT, a community tool, about the order of the plugins of a game.
/// </summary>
/// <remarks>
/// The format is described in https://github.com/loot/libloot/tree/master/docs/metadata. The lists are in the public
/// domain (CC0-1.0).
/// </remarks>
internal sealed class LootMasterlist
{
    private const string DefaultGroup = "default";

    private static readonly TimeSpan RegexTimeout = TimeSpan.FromSeconds(1);

    /// <summary>
    /// What the list says about a plugin.
    /// </summary>
    /// <param name="Group">The group of the plugin. The groups have an order.</param>
    /// <param name="After">The files that come before it, if the condition is met.</param>
    public record Plugin(string Group, IReadOnlyList<(string FileName, string? Condition)> After);

    private record Entry(string? Group, IReadOnlyList<(string FileName, string? Condition)> After);

    private readonly Dictionary<string, List<Entry>> _entries = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<(Regex Name, Entry Entry)> _regexEntries = [];

    /// <summary>
    /// For each group, all the ones that come before it.
    /// </summary>
    private readonly Dictionary<string, HashSet<string>> _previousGroups = new(StringComparer.OrdinalIgnoreCase);

    /// <exception cref="InvalidDataException">The list has another format.</exception>
    public static LootMasterlist Parse(string content)
    {
        try
        {
            var stream = new YamlStream();
            stream.Load(new StringReader(content));

            var root = (YamlMappingNode)stream.Documents[0].RootNode;
            if (!root.Children.ContainsKey("plugins")) throw new InvalidDataException("The list of LOOT has no plugins");

            var result = new LootMasterlist();
            result.ReadGroups(GetSequence(root, "groups").OfType<YamlMappingNode>());
            foreach (var plugin in GetSequence(root, "plugins").OfType<YamlMappingNode>()) result.ReadPlugin(plugin);
            return result;
        }
        catch (Exception e) when (e is YamlException or InvalidCastException or ArgumentException)
        {
            throw new InvalidDataException("The list of LOOT has an unknown format", e);
        }
    }

    /// <summary>
    /// Gets what the list says about a plugin.
    /// </summary>
    public Plugin GetPlugin(string fileName)
    {
        // The entries whose name isn't a pattern are more precise
        var entries = _entries.GetValueOrDefault(fileName, [])
            .Concat(_regexEntries.Where(row => IsMatch(row.Name, fileName)).Select(row => row.Entry))
            .ToArray();

        return new Plugin(
            Group: entries.Select(entry => entry.Group).FirstOrDefault(group => group is not null) ?? DefaultGroup,
            After: entries.SelectMany(entry => entry.After).ToArray()
        );
    }

    /// <summary>
    /// Whether the plugins of a group come after the ones of another group.
    /// </summary>
    public bool IsGroupAfter(string group, string otherGroup)
        => _previousGroups.TryGetValue(group, out var previousGroups) && previousGroups.Contains(otherGroup);

    /// <summary>
    /// Whether a name is a pattern, as LOOT recognizes them.
    /// </summary>
    public static bool IsPattern(string name) => name.AsSpan().ContainsAny(":\\*?|");

    public static Regex CreateRegex(string pattern) => new($"^(?:{pattern})$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, RegexTimeout);

    public static bool IsMatch(Regex regex, string fileName)
    {
        try
        {
            return regex.IsMatch(fileName);
        }
        catch (RegexMatchTimeoutException)
        {
            return false;
        }
    }

    private void ReadGroups(IEnumerable<YamlMappingNode> groups)
    {
        var after = groups.ToDictionary(
            group => GetString(group, "name") ?? "",
            group => GetSequence(group, "after").OfType<YamlScalarNode>().Select(node => node.Value ?? "").ToArray(),
            StringComparer.OrdinalIgnoreCase
        );

        foreach (var name in after.Keys)
        {
            var previousGroups = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var toVisit = new Stack<string>(after[name]);
            while (toVisit.TryPop(out var group))
            {
                if (!previousGroups.Add(group)) continue;
                foreach (var previousGroup in after.GetValueOrDefault(group, [])) toVisit.Push(previousGroup);
            }

            _previousGroups[name] = previousGroups;
        }
    }

    private void ReadPlugin(YamlMappingNode node)
    {
        // The required files come before the plugin too
        var after = GetSequence(node, "after").Concat(GetSequence(node, "req")).Select(ReadFile).ToArray();
        var entry = new Entry(GetString(node, "group"), after);
        if (entry.Group is null && after.Length == 0) return;

        var name = GetString(node, "name") ?? "";
        if (IsPattern(name)) _regexEntries.Add((CreateRegex(name), entry));
        else if (_entries.TryGetValue(name, out var entries)) entries.Add(entry);
        else _entries[name] = [entry];
    }

    private static (string FileName, string? Condition) ReadFile(YamlNode node)
    {
        return node is YamlMappingNode file
            ? (GetString(file, "name") ?? "", GetString(file, "condition"))
            : (((YamlScalarNode)node).Value ?? "", null);
    }

    private static string? GetString(YamlMappingNode node, string key)
    {
        if (node.Children.TryGetValue(key, out var value)) return ((YamlScalarNode)value).Value;

        // A node can take the values of another one, defined elsewhere in the list
        return node.Children.TryGetValue("<<", out var other) && other is YamlMappingNode otherNode ? GetString(otherNode, key) : null;
    }

    private static IEnumerable<YamlNode> GetSequence(YamlMappingNode node, string key)
        => node.Children.TryGetValue(key, out var value) ? ((YamlSequenceNode)value).Children : [];
}
