using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace DeskKitty.Core;

public static class CommandLine
{
    /// <summary>One line that Windows programs split into the same arguments again.</summary>
    public static string Join(IEnumerable<string> arguments) => string.Join(" ", arguments.Select(Quote));

    private static string Quote(string argument)
    {
        if (argument.Length > 0 && !argument.Any(c => c is ' ' or '\t' or '\n' or '\v' or '"')) return argument;
        var line = new StringBuilder("\"");
        var slashes = 0;
        foreach (var c in argument)
        {
            // Backslashes only have a meaning in front of a quotation mark.
            if (c == '"') line.Append('\\', slashes + 1);
            slashes = c == '\\' ? slashes + 1 : 0;
            line.Append(c);
        }
        return line.Append('\\', slashes).Append('"').ToString();
    }
}
