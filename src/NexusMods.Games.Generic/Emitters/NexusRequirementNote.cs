using System.Net;
using System.Text.RegularExpressions;

namespace NexusMods.Games.Generic.Emitters;

/// <summary>
/// How much a mod needs one of its requirements.
/// </summary>
internal enum NexusRequirementImportance
{
    Required,
    Recommended,
    Optional,
}

/// <summary>
/// Reads the notes that mod authors write next to the requirements of their mods.
/// </summary>
/// <remarks>
/// Nexus Mods doesn't tell required, recommended and optional requirements apart: the only hint is the note, which is
/// free text, mostly in English. A requirement counts as required unless its note clearly says otherwise. The patterns
/// were tuned on the notes of the most downloaded mods of several games.
/// </remarks>
internal static partial class NexusRequirementNote
{
    private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    // "not", "isn't really", "no longer strictly"...
    private const string Not =
        @"\b(?:not|isn't|aren't|no longer|no|non|never|don't|dont|doesn't|doesnt|without being)[\s-]+" +
        @"(?:(?:be|a|an|any|really|strictly|absolutely|technically|actually|currently|necessarily|longer|completely|fully|entirely|always|hard|directly)\s+)*";

    private const string Needed = @"(?:requir\w*|need(?:ed|s)?|necessary|mandatory|dependency|essential|must)\b";

    // With the common misspellings
    private const string Recommended = @"(?:rec+om+[ea]nd(?:ed|ation|s)?|suggested)\b";

    [GeneratedRegex(Not + @"optional\b", Options)]
    private static partial Regex NotOptionalRegex();

    [GeneratedRegex(@"\b(?:optional(?:ly)?|soft[\s-]+(?:req\w*|dependency))\b", Options)]
    private static partial Regex OptionalRegex();

    // "Won't work without this", "If you do not have this, ..."
    [GeneratedRegex(@"\b(?:if\s+you\s+(?:do\s+not|don't|dont)\s+have\b|(?:not|won't|can't|doesn't|don't|wont|cannot|useless|nothing)\b[^.!?]{0,40}\bwithout\b)", Options)]
    private static partial Regex BrokenWithoutRegex();

    [GeneratedRegex(Not + Needed, Options)]
    private static partial Regex NotNeededRegex();

    [GeneratedRegex(@"\b" + Needed, Options)]
    private static partial Regex NeededRegex();

    [GeneratedRegex(Not + Recommended, Options)]
    private static partial Regex NotRecommendedRegex();

    [GeneratedRegex(@"\b" + Recommended, Options)]
    private static partial Regex RecommendedRegex();

    // "Only for the patch", "Required if you use the other version"
    [GeneratedRegex(@"\b(?:only\s+(?:(?:be\s+)?(?:required|needed|necessary)\s+)?(?:if|when|for)|if\s+(?:you(?:'re|\s+are)?\s+)?(?:use|using|enable|install(?:ing)?|choose|chose|want|wish|plan(?:ning)?|prefer|play(?:ing)?|like|have))\b", Options)]
    private static partial Regex ConditionalRegex();

    [GeneratedRegex(@"\s+", Options)]
    private static partial Regex WhitespaceRegex();

    /// <summary>
    /// Whether a note says that the requirement is recommended or optional. A requirement that only some users of the
    /// mod need, like "Only for the patch", counts as optional.
    /// </summary>
    public static NexusRequirementImportance GetImportance(string note)
    {
        note = Clean(note);
        if (note.Length == 0 || NotOptionalRegex().IsMatch(note)) return NexusRequirementImportance.Required;

        var isOptional = OptionalRegex().IsMatch(note);
        if (!isOptional && BrokenWithoutRegex().IsMatch(note)) return NexusRequirementImportance.Required;

        // "Not required but recommended" is recommended, "Required, the latest version is recommended" isn't
        var isNeeded = NeededRegex().IsMatch(NotNeededRegex().Replace(note, " "));
        if (!isNeeded && RecommendedRegex().IsMatch(note) && !NotRecommendedRegex().IsMatch(note)) return NexusRequirementImportance.Recommended;

        if (isOptional || NotNeededRegex().IsMatch(note) || ConditionalRegex().IsMatch(note)) return NexusRequirementImportance.Optional;
        return NexusRequirementImportance.Required;
    }

    /// <summary>
    /// The note on a single line, without the HTML entities the API returns.
    /// </summary>
    private static string Clean(string note)
    {
        return WhitespaceRegex().Replace(WebUtility.HtmlDecode(note), " ").Replace('\u2019', '\'').Trim();
    }

    /// <summary>
    /// A sentence with the note, to show in the details of a diagnostic.
    /// </summary>
    public static string ToMarkdown(string note)
    {
        note = Clean(note);
        return note.Length == 0
            ? "The mod author left no note about this requirement."
            : $"Note from the mod author: \"{MarkdownText.Escape(note)}\"";
    }
}
