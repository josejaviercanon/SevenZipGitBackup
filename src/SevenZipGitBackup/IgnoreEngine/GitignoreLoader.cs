using Ignore;

namespace SevenZipGitBackup.IgnoreEngine;

public sealed record IgnoreRuleEntry(string Pattern, bool Negate, IgnoreRule Rule);

public sealed record IgnoreLoadResult(IReadOnlyList<IgnoreRuleEntry> Rules, IReadOnlyList<string> Warnings);

public static class GitignoreLoader
{
    public static IgnoreLoadResult LoadTier1(string path, bool standardMode)
    {
        var warnings = new List<string>();
        var raw = ReadRaw(path, warnings);
        var rules = new List<IgnoreRuleEntry>();
        foreach (var line in raw)
        {
            var (negate, body) = SplitNegation(line);
            if (body.Length == 0)
            {
                continue;
            }

            if (!standardMode)
            {
                body = AnchorToRoot(body);
            }

            AddRule(rules, warnings, negate, body, path);
        }

        return new IgnoreLoadResult(rules, warnings);
    }

    public static IgnoreLoadResult LoadTier2(string path)
    {
        var warnings = new List<string>();
        var raw = ReadRaw(path, warnings);
        var rules = new List<IgnoreRuleEntry>();
        foreach (var line in raw)
        {
            var (negate, body) = SplitNegation(line);
            if (body.Length == 0)
            {
                continue;
            }

            body = MakeRecursive(body);
            AddRule(rules, warnings, negate, body, path);
        }

        return new IgnoreLoadResult(rules, warnings);
    }

    public static IgnoreLoadResult LoadScoped(string path)
    {
        var warnings = new List<string>();
        var raw = ReadRaw(path, warnings);
        var rules = new List<IgnoreRuleEntry>();
        foreach (var line in raw)
        {
            var (negate, body) = SplitNegation(line);
            if (body.Length == 0)
            {
                continue;
            }

            AddRule(rules, warnings, negate, body, path);
        }

        return new IgnoreLoadResult(rules, warnings);
    }

    internal static (bool Negate, string Body) SplitNegation(string line)
    {
        var trimmed = line.TrimEnd();
        if (trimmed.StartsWith('!'))
        {
            return (true, trimmed[1..].TrimStart());
        }

        return (false, trimmed.TrimStart());
    }

    private static string AnchorToRoot(string body)
    {
        if (body.StartsWith("**/", StringComparison.Ordinal) || body.StartsWith('/'))
        {
            return body;
        }

        return "/" + body;
    }

    private static string MakeRecursive(string body)
    {
        var anchored = body.TrimStart('/');
        if (anchored.StartsWith("**/", StringComparison.Ordinal))
        {
            return anchored;
        }

        return "**/" + anchored;
    }

    private static void AddRule(
        List<IgnoreRuleEntry> rules,
        List<string> warnings,
        bool negate,
        string body,
        string source)
    {
        var pattern = body.ToLowerInvariant();
        try
        {
            var rule = new IgnoreRule(pattern);
            rules.Add(new IgnoreRuleEntry(pattern, negate || rule.Negate, rule));
        }
        catch (Exception ex) when (ex is ArgumentException or FormatException)
        {
            warnings.Add($"Ignored invalid pattern '{body}' in {source}: {ex.Message}");
        }
    }

    private static List<string> ReadRaw(string path, List<string> warnings)
    {
        if (!File.Exists(path))
        {
            warnings.Add($"Ignore file not found: {path}");
            return [];
        }

        try
        {
            return File.ReadAllLines(path)
                .Where(line => !string.IsNullOrWhiteSpace(line) && !line.TrimStart().StartsWith('#'))
                .ToList();
        }
        catch (IOException ex)
        {
            warnings.Add($"Could not read ignore file '{path}': {ex.Message}");
            return [];
        }
    }
}
