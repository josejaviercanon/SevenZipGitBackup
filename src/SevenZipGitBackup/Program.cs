using System.CommandLine;
using SevenZipGitBackup.Cli;

using var cancellation = new CancellationTokenSource();
Console.CancelKeyPress += (_, eventArgs) =>
{
    eventArgs.Cancel = true;
    cancellation.Cancel();
};

var configuration = new InvocationConfiguration
{
    EnableDefaultExceptionHandler = false
};

try
{
    return await BackupCommandFactory.Create()
        .Parse(args)
        .InvokeAsync(configuration, cancellation.Token);
}
catch (OperationCanceledException)
{
    Console.Error.WriteLine("Cancelled.");
    return ExitCodes.CancelledByUser;
}
