using System.Text;

namespace NexusMods.Games.Generic;

/// <summary>
/// Text from outside the app, like the name of a mod, in the Markdown of a diagnostic.
/// </summary>
internal static class MarkdownText
{
    /// <summary>
    /// Escapes a text for the inside of a line, so that it's shown as it is.
    /// </summary>
    /// <remarks>
    /// The Markdown renderer of the app only knows the escapes below. It has none for links, images and code: their
    /// characters are replaced with similar ones, so that a text can't add a link or load an image.
    /// </remarks>
    public static string Escape(string text)
    {
        var sb = new StringBuilder(text.Length);
        foreach (var c in text)
        {
            _ = c switch
            {
                '\\' or '*' or '_' or '~' or '%' or ':' => sb.Append('\\').Append(c),
                '[' => sb.Append('('),
                ']' => sb.Append(')'),
                '`' => sb.Append('\''),
                '\r' or '\n' => sb.Append(' '),
                _ => sb.Append(c),
            };
        }

        return sb.ToString();
    }
}
