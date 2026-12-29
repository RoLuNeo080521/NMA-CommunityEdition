using System.Text.RegularExpressions;

namespace NexusMods.Games.CreationEngine.Loot;

/// <summary>
/// The conditions of the rules of LOOT, like <c>active("a.esp") and not is_master("b.esp")</c>.
/// </summary>
/// <remarks>
/// Adapted from https://github.com/loot/libloot/blob/master/docs/metadata/conditions.rst.
/// </remarks>
internal static partial class LootCondition
{
    [GeneratedRegex("""\G\s*(?:(?<function>(?!(?:and|or|not)\b)\w+)\s*\((?<arguments>(?:"[^"]*"|[^"()])*)\)|(?<symbol>\(|\)|\w+))""")]
    private static partial Regex Token { get; }

    [GeneratedRegex("^\\s*\"(?<name>[^\"]*)\"")]
    private static partial Regex FirstArgument { get; }

    /// <summary>
    /// Evaluates a condition.
    /// </summary>
    /// <param name="condition">The condition.</param>
    /// <param name="plugins">The active plugins by name, and whether they are masters.</param>
    /// <returns>Null when it depends on something else than the plugins, like the version of a file.</returns>
    public static bool? Evaluate(string condition, IReadOnlyDictionary<string, bool> plugins)
    {
        var tokens = new Queue<Match>(Token.Matches(condition));
        var length = tokens.Sum(token => token.Length);

        var result = EvaluateAny();
        return tokens.Count == 0 && length == condition.TrimEnd().Length ? result : null;

        bool? EvaluateAny()
        {
            var value = EvaluateAll();
            while (IsNext("or"))
            {
                tokens.Dequeue();
                value |= EvaluateAll();
            }

            return value;
        }

        bool? EvaluateAll()
        {
            var value = EvaluateOne();
            while (IsNext("and"))
            {
                tokens.Dequeue();
                value &= EvaluateOne();
            }

            return value;
        }

        bool? EvaluateOne()
        {
            if (!tokens.TryDequeue(out var token)) return null;
            if (token.Groups["function"].Success) return EvaluateFunction(token.Groups["function"].Value, token.Groups["arguments"].Value, plugins);

            switch (token.Groups["symbol"].Value)
            {
                case "not":
                    return !EvaluateOne();
                case "(":
                    var value = EvaluateAny();
                    return tokens.TryDequeue(out var end) && end.Groups["symbol"].Value == ")" ? value : null;
                default:
                    return null;
            }
        }

        bool IsNext(string symbol) => tokens.TryPeek(out var token) && token.Groups["symbol"].Value == symbol;
    }

    private static bool? EvaluateFunction(string function, string arguments, IReadOnlyDictionary<string, bool> plugins)
    {
        var argument = FirstArgument.Match(arguments);
        if (!argument.Success) return null;

        // Only the plugins are known here, not the other files
        var name = argument.Groups["name"].Value;
        if (name.Contains('/') || !IsPlugin(name)) return null;

        var isActive = LootMasterlist.IsPattern(name)
            ? plugins.Keys.Any(plugin => LootMasterlist.IsMatch(LootMasterlist.CreateRegex(name), plugin))
            : plugins.ContainsKey(name);

        return function switch
        {
            "file" or "active" => isActive,
            "is_master" => plugins.GetValueOrDefault(name),
            // They are false for a missing file
            "version" or "checksum" or "file_size" when !isActive => false,
            _ => null,
        };
    }

    private static bool IsPlugin(string name)
        => name.EndsWith(".esp", StringComparison.OrdinalIgnoreCase)
           || name.EndsWith(".esm", StringComparison.OrdinalIgnoreCase)
           || name.EndsWith(".esl", StringComparison.OrdinalIgnoreCase);
}
