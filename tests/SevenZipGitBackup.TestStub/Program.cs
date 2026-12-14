// Test helper that emulates 7-Zip's password prompt behaviour on redirected stdio.
// Usage: SevenZipGitBackup.TestStub [--mode single|double|none|fail|split|promptless|hang] [--exit N]

var mode = "single";
var exitCode = 0;

for (var i = 0; i < args.Length; i++)
{
    switch (args[i])
    {
        case "--mode" when i + 1 < args.Length:
            mode = args[++i];
            break;
        case "--exit" when i + 1 < args.Length:
            exitCode = int.Parse(args[++i], System.Globalization.CultureInfo.InvariantCulture);
            break;
    }
}

var expected = Environment.GetEnvironmentVariable("STUB_EXPECTED_PASSWORD");
var stdinRecord = Environment.GetEnvironmentVariable("STUB_STDIN_FILE");
var received = new List<string>();

switch (mode)
{
    case "none":
        Console.Out.Write("Everything is Ok");
        return exitCode;

    case "fail":
        Console.Error.Write("ERROR: simulated failure");
        return exitCode == 0 ? 2 : exitCode;

    case "hang":
        Thread.Sleep(TimeSpan.FromMinutes(5));
        return 0;

    case "promptless":
        // Emulates a build that blocks stdout buffering and never flushes the prompt.
        Thread.Sleep(1500);
        ReadPassword();
        Console.Out.Write("Everything is Ok");
        return exitCode;

    case "split":
        Console.Out.Write("Enter pass");
        Console.Out.Flush();
        Thread.Sleep(80);
        Console.Out.Write("word (will not be echoed):");
        Console.Out.Flush();
        ReadPassword();
        Console.Out.Write("Everything is Ok");
        return exitCode;

    case "double":
        Console.Out.Write("Enter password (will not be echoed):");
        Console.Out.Flush();
        ReadPassword();
        Console.Out.Write("Reenter password:");
        Console.Out.Flush();
        ReadPassword();
        Console.Out.Write("Creating archive");
        return exitCode;

    default:
        Console.Out.Write("Enter password (will not be echoed):");
        Console.Out.Flush();
        ReadPassword();
        Console.Out.Write("Everything is Ok");
        return exitCode;
}

void ReadPassword()
{
    var line = Console.In.ReadLine();
    if (line is null)
    {
        Console.Error.Write("ERROR: unexpected end of stdin");
        Environment.Exit(2);
    }

    received.Add(line);
    if (stdinRecord is not null)
    {
        File.AppendAllText(stdinRecord, line + "\n");
    }

    if (expected is not null && !string.Equals(line, expected, StringComparison.Ordinal))
    {
        Console.Error.Write("ERROR: wrong password");
        Environment.Exit(2);
    }
}
