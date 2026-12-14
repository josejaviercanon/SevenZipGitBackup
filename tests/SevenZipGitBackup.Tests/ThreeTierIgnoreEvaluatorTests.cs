using SevenZipGitBackup.IgnoreEngine;
using Xunit;

namespace SevenZipGitBackup.Tests;

public sealed class ThreeTierIgnoreEvaluatorTests
{
    [Theory]
    [InlineData("debug/app.dll")]
    [InlineData("Debug/App.dll")]
    [InlineData("src/debug/app.dll")]
    public void RootCharacterClassesMatchCaseInsensitively(string path)
    {
        using var temp = new TempDirectory();
        var ignore = temp.CreateFile("root.gitignore", "[Dd]ebug/\n");
        var tier1 = GitignoreLoader.LoadTier1(ignore, standardMode: true);
        var evaluator = new ThreeTierIgnoreEvaluator(tier1.Rules, [], applyAllScopedRulesToFiles: false);

        Assert.True(evaluator.IsIgnored(path.ToLowerInvariant(), isDirectory: false));
    }

    [Fact]
    public void Tier1WithoutRecursivePrefixIsRootAnchored()
    {
        using var temp = new TempDirectory();
        var ignore = temp.CreateFile("root.gitignore", "dist/\n");
        var tier1 = GitignoreLoader.LoadTier1(ignore, standardMode: false);
        var evaluator = new ThreeTierIgnoreEvaluator(tier1.Rules, [], applyAllScopedRulesToFiles: false);

        Assert.True(evaluator.IsIgnored("dist/a.js", isDirectory: false));
        Assert.False(evaluator.IsIgnored("nested/dist/a.js", isDirectory: false));
    }

    [Fact]
    public void Tier1RecursivePrefixMatchesAtAnyDepth()
    {
        using var temp = new TempDirectory();
        var ignore = temp.CreateFile("root.gitignore", "**/node_modules/\n");
        var tier1 = GitignoreLoader.LoadTier1(ignore, standardMode: false);
        var evaluator = new ThreeTierIgnoreEvaluator(tier1.Rules, [], applyAllScopedRulesToFiles: false);

        Assert.True(evaluator.IsIgnored("src/Node_Modules/pkg/index.js", isDirectory: false));
    }

    [Fact]
    public void Tier2PatternsAreGlobal()
    {
        using var temp = new TempDirectory();
        var ignore = temp.CreateFile("tier2.gitignore", "bin/\n");
        var tier2 = GitignoreLoader.LoadTier2(ignore);
        var evaluator = new ThreeTierIgnoreEvaluator([], tier2.Rules, applyAllScopedRulesToFiles: false);

        Assert.True(evaluator.IsIgnored("src/bin/app.dll", isDirectory: false));
        Assert.True(evaluator.IsIgnored("bin/app.dll", isDirectory: false));
    }

    [Fact]
    public void ScopedGitignoreDoesNotLeakToSiblings()
    {
        using var temp = new TempDirectory();
        var ignore = temp.CreateFile("scoped.gitignore", "dist/\n");
        var scoped = GitignoreLoader.LoadScoped(ignore);
        var evaluator = new ThreeTierIgnoreEvaluator([], [], applyAllScopedRulesToFiles: false);
        evaluator.PushScope("ProjectA", scoped.Rules);

        Assert.True(evaluator.IsIgnored("projecta/dist/app.js", isDirectory: false));
        Assert.False(evaluator.IsIgnored("projectb/dist/app.js", isDirectory: false));
    }

    [Fact]
    public void NegatedFileInsideIgnoredDirectoryIsRetained()
    {
        using var temp = new TempDirectory();
        var ignore = temp.CreateFile(
            "tier1.gitignore",
            ".vscode/*\n!.vscode/settings.json\n");
        var tier1 = GitignoreLoader.LoadTier1(ignore, standardMode: false);
        var evaluator = new ThreeTierIgnoreEvaluator(tier1.Rules, [], applyAllScopedRulesToFiles: false);

        Assert.False(evaluator.IsIgnored(".vscode/settings.json", isDirectory: false));
        Assert.True(evaluator.IsIgnored(".vscode/launch.json", isDirectory: false));
        Assert.True(evaluator.MayContainNegatedDescendant(".vscode", ["settings.json", "launch.json"]));
    }

    [Fact]
    public void ScopedNegationReincludesFileEvenInDirectoryOnlyMode()
    {
        using var temp = new TempDirectory();
        var ignore = temp.CreateFile(
            "tier2.gitignore",
            "**/.vscode/\n");
        var scopedIgnore = temp.CreateFile(
            "scoped.gitignore",
            ".vscode/*\n!.vscode/settings.json\n");

        var tier2 = GitignoreLoader.LoadTier2(ignore);
        var scoped = GitignoreLoader.LoadScoped(scopedIgnore);
        var evaluator = new ThreeTierIgnoreEvaluator([], tier2.Rules, applyAllScopedRulesToFiles: false);
        evaluator.PushScope("app", scoped.Rules);

        Assert.False(evaluator.IsIgnored("app/.vscode/settings.json", isDirectory: false));
    }

    [Fact]
    public void Tier2NegationOverridesTier1Ignore()
    {
        using var temp = new TempDirectory();
        var tier1 = GitignoreLoader.LoadTier1(
            temp.CreateFile("tier1.gitignore", "/logs/\n"),
            standardMode: false);
        var tier2 = GitignoreLoader.LoadTier2(
            temp.CreateFile("tier2.gitignore", "!logs/\n"));
        var evaluator = new ThreeTierIgnoreEvaluator(tier1.Rules, tier2.Rules, applyAllScopedRulesToFiles: false);

        Assert.False(evaluator.IsIgnored("logs/app.log", isDirectory: false));
    }

    [Fact]
    public void ScopedRulesApplyOnlyToTheirSubtree()
    {
        using var temp = new TempDirectory();
        var scoped = GitignoreLoader.LoadScoped(
            temp.CreateFile("projecta.gitignore", "*.tmp\n"));
        var evaluator = new ThreeTierIgnoreEvaluator([], [], applyAllScopedRulesToFiles: true);
        evaluator.PushScope("ProjectA", scoped.Rules);

        Assert.True(evaluator.IsIgnored("projecta/cache.tmp", isDirectory: false));
        Assert.False(evaluator.IsIgnored("ProjectB/cache.tmp".ToLowerInvariant(), isDirectory: false));
    }

    [Fact]
    public void MissingIgnoreFileProducesWarningAndNoRules()
    {
        var result = GitignoreLoader.LoadTier1("Z:\\does-not-exist.gitignore", standardMode: false);

        Assert.Empty(result.Rules);
        Assert.NotEmpty(result.Warnings);
    }
}
