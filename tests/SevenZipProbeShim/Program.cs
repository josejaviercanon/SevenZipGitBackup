using System.Collections;
using System.Diagnostics;
using System.Text;

// Env set by the test harness:
//   SZ_PROBE_REAL_7Z  -> real 7z.exe (read lazily, only when forwarding)
//   SZ_PROBE_AUDIT    -> append-only audit file (required)
//   SZ_PROBE_EXIT_CODE -> optional; force exit only for archive command args[0] == "a"
string? auditFile = Environment.GetEnvironmentVariable("SZ_PROBE_AUDIT");
if (string.IsNullOrEmpty(auditFile))
{
    throw new InvalidOperationException("SZ_PROBE_AUDIT not set.");
}

var audit = new StringBuilder();
audit.AppendLine("=== INVOCATION ===");
audit.AppendLine($"CMDLINE: {Environment.CommandLine}");
for (int i = 0; i < args.Length; i++)
{
    audit.AppendLine($"ARG[{i}]: {args[i]}");
}

foreach (DictionaryEntry entry in Environment.GetEnvironmentVariables())
{
    string key = entry.Key?.ToString() ?? string.Empty;
    if (key.StartsWith("SZ_PROBE_", StringComparison.OrdinalIgnoreCase))
    {
        continue;
    }

    audit.AppendLine($"ENV[{key}]: {entry.Value}");
}

await File.AppendAllTextAsync(auditFile, audit.ToString(), Encoding.UTF8);

if (int.TryParse(Environment.GetEnvironmentVariable("SZ_PROBE_EXIT_CODE"), out int forced)
    && args is ["a", ..])
{
    return forced;
}

string realSevenZip = Environment.GetEnvironmentVariable("SZ_PROBE_REAL_7Z")
    ?? throw new InvalidOperationException("SZ_PROBE_REAL_7Z not set.");

var psi = new ProcessStartInfo
{
    FileName = realSevenZip,
    UseShellExecute = false
};
foreach (string arg in args)
{
    psi.ArgumentList.Add(arg);
}

using var child = Process.Start(psi)
    ?? throw new InvalidOperationException("Failed to launch real 7z.exe");
await child.WaitForExitAsync();
return child.ExitCode;
