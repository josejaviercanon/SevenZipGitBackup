namespace SevenZipGitBackup.IgnoreEngine;

public sealed class ThreeTierIgnoreEvaluator
{
    private static readonly char[] WildcardCharacters = ['*', '?', '['];
    private readonly IReadOnlyList<IgnoreRuleEntry> _tier1;
    private readonly IReadOnlyList<IgnoreRuleEntry> _tier2;
    private readonly List<ScopedRules> _scopes = [];

    public ThreeTierIgnoreEvaluator(
        IReadOnlyList<IgnoreRuleEntry> tier1,
        IReadOnlyList<IgnoreRuleEntry> tier2,
        bool applyAllScopedRulesToFiles)
    {
        _tier1 = tier1;
        _tier2 = tier2;
        ApplyAllScopedRulesToFiles = applyAllScopedRulesToFiles;
    }

    public bool ApplyAllScopedRulesToFiles { get; }

    public void PushScope(string baseRelativePathLower, IReadOnlyList<IgnoreRuleEntry> rules)
        => _scopes.Add(new ScopedRules(NormalizeBase(baseRelativePathLower), rules));

    public void PopScope()
    {
        if (_scopes.Count > 0)
        {
            _scopes.RemoveAt(_scopes.Count - 1);
        }
    }

    public bool IsIgnored(string relativePathLower, bool isDirectory)
    {
        var query = isDirectory ? EnsureTrailingSlash(relativePathLower) : relativePathLower;

        var scopedMatched = false;
        var scopedIgnored = false;
        foreach (var scope in _scopes)
        {
            var relative = RelativeTo(scope.BasePath, relativePathLower);
            if (relative is null)
            {
                continue;
            }

            if (!isDirectory && !ApplyAllScopedRulesToFiles && !HasDirectoryRule(scope.Rules) && !HasNegatedRule(scope.Rules))
            {
                continue;
            }

            var pathForScope = isDirectory ? EnsureTrailingSlash(relative) : relative;
            var result = Evaluate(scope.Rules, pathForScope, fileRulesOnly: !isDirectory && !ApplyAllScopedRulesToFiles);
            if (result.Matched)
            {
                scopedMatched = true;
                scopedIgnored = result.Ignored;
            }
        }

        if (scopedMatched)
        {
            return scopedIgnored;
        }

        var tier2Result = Evaluate(_tier2, query, fileRulesOnly: false);
        if (tier2Result.Matched)
        {
            return tier2Result.Ignored;
        }

        var tier1Result = Evaluate(_tier1, query, fileRulesOnly: false);
        return tier1Result.Matched && tier1Result.Ignored;
    }

    /// <summary>
    /// True when a negated rule could still re-include something below this directory, so pruning
    /// would be unsafe. Conservative by design.
    /// </summary>
    public bool MayContainNegatedDescendant(string relativeDirLower, IReadOnlyCollection<string> immediateChildNamesLower)
    {
        foreach (var rule in _tier1.Concat(_tier2))
        {
            if (rule.Negate && CouldMatchBelow(rule.Pattern, relativeDirLower, immediateChildNamesLower))
            {
                return true;
            }
        }

        foreach (var scope in _scopes)
        {
            var relative = RelativeTo(scope.BasePath, relativeDirLower);
            if (relative is null)
            {
                continue;
            }

            foreach (var rule in scope.Rules)
            {
                if (rule.Negate && CouldMatchBelow(rule.Pattern, relative, immediateChildNamesLower))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static MatchResult Evaluate(IReadOnlyList<IgnoreRuleEntry> rules, string path, bool fileRulesOnly)
    {
        var matched = false;
        var ignored = false;
        foreach (var rule in rules)
        {
            if (fileRulesOnly && !IsDirectoryRule(rule.Pattern) && !rule.Negate)
            {
                continue;
            }

            if (rule.Rule.IsMatch(path))
            {
                matched = true;
                ignored = !rule.Negate;
            }
        }

        return new MatchResult(matched, ignored);
    }

    private static bool HasDirectoryRule(IReadOnlyList<IgnoreRuleEntry> rules)
        => rules.Any(r => IsDirectoryRule(r.Pattern));

    private static bool HasNegatedRule(IReadOnlyList<IgnoreRuleEntry> rules)
        => rules.Any(r => r.Negate);

    private static bool IsDirectoryRule(string pattern)
        => pattern.EndsWith('/') || !Path.HasExtension(pattern.TrimEnd('/'));

    private static bool CouldMatchBelow(string pattern, string relativeDirLower, IReadOnlyCollection<string> childNames)
    {
        var body = pattern.TrimStart('/');
        if (body.Length == 0)
        {
            return false;
        }

        if (body.StartsWith("**/", StringComparison.Ordinal))
        {
            // A recursive negation can always re-include a descendant of any directory.
            return true;
        }

        if (!body.Contains('/'))
        {
            // Unanchored names match at any depth, so any descendant could be re-included.
            return true;
        }

        var dirSegments = relativeDirLower.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var patternSegments = body.Split('/', StringSplitOptions.RemoveEmptyEntries);

        var sawLiteral = false;
        foreach (var segment in patternSegments)
        {
            var cleaned = segment.TrimEnd('/');
            if (cleaned.Length == 0)
            {
                continue;
            }

            if (cleaned.IndexOfAny(WildcardCharacters) >= 0)
            {
                continue;
            }

            sawLiteral = true;
            if (dirSegments.Any(s => s.Equals(cleaned, StringComparison.OrdinalIgnoreCase)) ||
                childNames.Any(s => s.Equals(cleaned, StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }
        }

        // No literal segment to compare against means the rule is all wildcards: stay safe.
        return !sawLiteral;
    }

    private static string RelativeTo(string basePath, string path)
    {
        if (basePath.Length == 0)
        {
            return path;
        }

        if (path.Equals(basePath, StringComparison.Ordinal))
        {
            return string.Empty;
        }

        return path.StartsWith(basePath + "/", StringComparison.Ordinal)
            ? path[(basePath.Length + 1)..]
            : null!;
    }

    private static string NormalizeBase(string value)
        => value.Trim('/').ToLowerInvariant();

    private static string EnsureTrailingSlash(string value)
        => value.EndsWith('/') ? value : value + "/";

    private readonly record struct MatchResult(bool Matched, bool Ignored);

    private sealed record ScopedRules(string BasePath, IReadOnlyList<IgnoreRuleEntry> Rules);
}
