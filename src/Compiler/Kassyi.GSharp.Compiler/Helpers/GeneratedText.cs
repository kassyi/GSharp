namespace Kassyi.GSharp.Compiler.Helpers;

internal static class GeneratedText
{
    /// <summary>
    /// <paramref name="addition"/> after <paramref name="existing"/>, starting on a line of its own: a <c>\n</c> goes
    /// between them unless <paramref name="existing"/> already ends with one. When either is empty the other is
    /// returned as it is.
    /// </summary>
    public static string AppendOnNewLine(string existing, string addition)
    {
        if (addition.Length == 0)
        {
            return existing;
        }

        if (existing.Length == 0)
        {
            return addition;
        }

        return existing[existing.Length - 1] == '\n'
            ? existing + addition
            : existing + "\n" + addition;
    }
}
