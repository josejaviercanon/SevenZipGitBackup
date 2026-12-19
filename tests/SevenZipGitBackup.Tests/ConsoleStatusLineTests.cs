using SevenZipGitBackup.Cli;
using SevenZipGitBackup.IgnoreEngine;
using Xunit;

namespace SevenZipGitBackup.Tests;

public sealed class ConsoleStatusLineTests
{
    [Fact]
    public void StatusLineRefreshesCountsAndClearsOnDispose()
    {
        var writer = new StringWriter();
        using (var status = new ConsoleStatusLine(writer, "Scanning source...", Timeout.InfiniteTimeSpan))
        {
            status.UpdateScanProgress(new ScanProgress(12_345, 8_000_000_000, 42));
            status.RefreshNow();
        }

        var output = writer.ToString();
        Assert.Contains("Scanning source...", output);
        Assert.Contains("12,345 files", output);
        Assert.Contains("\r", output);
        Assert.EndsWith("\r", output);
    }

    [Fact]
    public void NonInteractiveRunsDoNotStartStatusLine()
    {
        Assert.Null(ConsoleStatusLine.TryStart(interactive: false, "Scanning source..."));
    }
}
