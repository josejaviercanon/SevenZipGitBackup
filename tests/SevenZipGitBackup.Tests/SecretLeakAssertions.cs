using System.Text;
using Xunit;

namespace SevenZipGitBackup.Tests;

public static class SecretLeakAssertions
{
    public static void AssertNotInText(string secret, string? content, string sourceLabel)
    {
        if (string.IsNullOrEmpty(content))
        {
            return;
        }

        foreach ((string name, string needle) in BuildTextNeedles(secret))
        {
            Assert.False(
                content.Contains(needle, StringComparison.Ordinal),
                $"SECRET LEAK ({name}) in {sourceLabel}.");
        }
    }

    public static void AssertNotInDirectoryTree(string secret, string rootDirectory, params string[] excludedFilePaths)
    {
        if (!Directory.Exists(rootDirectory))
        {
            return;
        }

        var excluded = new HashSet<string>(
            excludedFilePaths.Select(Path.GetFullPath),
            StringComparer.OrdinalIgnoreCase);

        byte[][] needles = BuildBinaryNeedles(secret);

        foreach (string file in Directory.EnumerateFiles(rootDirectory, "*", SearchOption.AllDirectories))
        {
            if (excluded.Contains(Path.GetFullPath(file)))
            {
                continue;
            }

            byte[] bytes = File.ReadAllBytes(file);
            foreach (byte[] needle in needles)
            {
                Assert.False(
                    bytes.AsSpan().IndexOf(needle) >= 0,
                    $"SECRET LEAK in persisted artifact: {file}");
            }
        }
    }

    public static void AssertInvocationPresent(string auditText, string firstArg)
    {
        List<AuditInvocation> invocations = ParseAudit(auditText);
        Assert.True(
            invocations.Any(i => i.Args.Count > 0 && string.Equals(i.Args[0], firstArg, StringComparison.Ordinal)),
            $"Expected an audited 7z invocation starting with ARG[0]='{firstArg}'.");
    }

    public static void AssertVerifyArgsOmitPassword(string auditText, string secret, string label)
    {
        List<AuditInvocation> verifyInvocations = ParseAudit(auditText)
            .Where(i => i.Args.Count > 0 && string.Equals(i.Args[0], "t", StringComparison.Ordinal))
            .ToList();

        Assert.NotEmpty(verifyInvocations);

        foreach (AuditInvocation invocation in verifyInvocations)
        {
            foreach (string argument in invocation.Args)
            {
                bool forbidden = argument == "-p"
                    || argument.StartsWith("-p" + secret, StringComparison.Ordinal);

                Assert.False(forbidden, $"Verify invocation contains forbidden -p argument ({label}).");
            }
        }
    }

    private static List<AuditInvocation> ParseAudit(string auditText)
    {
        var result = new List<AuditInvocation>();
        foreach (string block in auditText.Split("=== INVOCATION ===", StringSplitOptions.RemoveEmptyEntries))
        {
            var args = new List<string>();
            foreach (string rawLine in block.Split('\n'))
            {
                string line = rawLine.TrimEnd('\r');
                if (!line.StartsWith("ARG[", StringComparison.Ordinal))
                {
                    continue;
                }

                int marker = line.IndexOf("]: ", StringComparison.Ordinal);
                if (marker > 0)
                {
                    args.Add(line[(marker + 3)..]);
                }
            }

            result.Add(new AuditInvocation(args));
        }

        return result;
    }

    private static (string Name, string Value)[] BuildTextNeedles(string secret) =>
    [
        ("plaintext", secret),
        ("base64-utf8", Convert.ToBase64String(Encoding.UTF8.GetBytes(secret)))
    ];

    private static byte[][] BuildBinaryNeedles(string secret) =>
    [
        Encoding.UTF8.GetBytes(secret),
        Encoding.Unicode.GetBytes(secret)
    ];

    private sealed record AuditInvocation(List<string> Args);
}
