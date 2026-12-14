namespace SevenZipGitBackup.Cli;

public interface IInteractiveConsole
{
    bool IsInteractive { get; }

    string? ReadLine(string prompt);

    string? ReadSecret(string prompt);

    bool Confirm(string prompt, bool defaultValue);
}

public sealed class InteractivePrompter : IInteractiveConsole
{
    public bool IsInteractive => !Console.IsInputRedirected && !Console.IsOutputRedirected;

    public string? ReadLine(string prompt)
    {
        Console.Out.Write(prompt);
        return Console.ReadLine();
    }

    public string? ReadSecret(string prompt)
    {
        Console.Out.Write(prompt);
        var buffer = new System.Text.StringBuilder();
        while (true)
        {
            var key = Console.ReadKey(intercept: true);
            switch (key.Key)
            {
                case ConsoleKey.Enter:
                    Console.Out.WriteLine();
                    return buffer.ToString();
                case ConsoleKey.Backspace:
                    if (buffer.Length > 0)
                    {
                        buffer.Length--;
                        Console.Out.Write("\b \b");
                    }

                    break;
                case ConsoleKey.Escape:
                    Console.Out.WriteLine();
                    return null;
                default:
                    if (!char.IsControl(key.KeyChar))
                    {
                        buffer.Append(key.KeyChar);
                        Console.Out.Write('*');
                    }

                    break;
            }
        }
    }

    public bool Confirm(string prompt, bool defaultValue)
    {
        while (true)
        {
            Console.Out.Write(prompt);
            var answer = Console.ReadLine()?.Trim();
            if (string.IsNullOrEmpty(answer))
            {
                return defaultValue;
            }

            if (answer.Equals("y", StringComparison.OrdinalIgnoreCase) ||
                answer.Equals("yes", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (answer.Equals("n", StringComparison.OrdinalIgnoreCase) ||
                answer.Equals("no", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            Console.Out.WriteLine("Please answer Y or N.");
        }
    }
}
