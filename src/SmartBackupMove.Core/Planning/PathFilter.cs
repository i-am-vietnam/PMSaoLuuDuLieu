using System.Collections.Immutable;
using System.Text;
using System.Text.RegularExpressions;

namespace SmartBackupMove.Core.Planning;

public static class PathFilter
{
    public static bool Includes(string relativePath, ImmutableArray<string> patterns)
    {
        if (patterns.IsDefaultOrEmpty)
            return true;
        var path = relativePath.Replace('\\', '/');
        return patterns.Any(pattern => Matches(path, pattern.Replace('\\', '/')));
    }

    private static bool Matches(string path, string pattern)
    {
        if (!pattern.Contains('/'))
            path = path[(path.LastIndexOf('/') + 1)..];
        var regex = new StringBuilder("^");
        for (var i = 0; i < pattern.Length; i++)
        {
            if (pattern[i] == '*' && i + 1 < pattern.Length && pattern[i + 1] == '*')
            {
                i++;
                if (i + 1 < pattern.Length && pattern[i + 1] == '/') { regex.Append("(?:.*/)?"); i++; }
                else regex.Append(".*");
            }
            else regex.Append(pattern[i] == '*' ? "[^/]*" : pattern[i] == '?' ? "[^/]" : Regex.Escape(pattern[i].ToString()));
        }
        return Regex.IsMatch(path, regex.Append('$').ToString(), RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking, TimeSpan.FromSeconds(1));
    }
}
