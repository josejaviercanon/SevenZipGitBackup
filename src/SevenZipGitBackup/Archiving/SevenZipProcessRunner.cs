using System.Diagnostics;
using System.Text;
using SevenZipGitBackup.Configuration;
using SevenZipGitBackup.Security;

namespace SevenZipGitBackup.Archiving;

public sealed record ProcessOutcome(
    int ExitCode,
    bool WasCancelled,
    int PromptsAnswered,
    string OutputTail,
    string ErrorTail);

/// <summary>
/// Runs 7z.exe and answers password prompts over redirected stdin. The secret is never placed in
/// ProcessStartInfo.Arguments or ArgumentList.
/// </summary>
public sealed class SevenZipProcessRunner
{
    private const int TailLimit = 8192;
    private static readonly TimeSpan FallbackDelay = TimeSpan.FromMilliseconds(750);

    /// <summary>
    /// Test-only seam: invoked with the child process id immediately after <see cref="Process.Start"/>.
    /// Null in production. Lets tests pin a live handle with zero PID-reuse race.
    /// </summary>
    internal Action<int>? OnProcessStarted { get; set; }

    public async Task<ProcessOutcome> RunAsync(
        string executable,
        IReadOnlyList<string> arguments,
        string workingDirectory,
        SecretBuffer? password,
        bool nativePasswordPrompt,
        bool verifyMode,
        CancellationToken cancellationToken,
        ProcessPriority priority = ProcessPriority.BelowNormal)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = executable,
            WorkingDirectory = workingDirectory,
            UseShellExecute = false,
            CreateNoWindow = !nativePasswordPrompt
        };

        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        var managed = !nativePasswordPrompt && password is not null;
        if (managed)
        {
            startInfo.RedirectStandardInput = true;
            startInfo.RedirectStandardOutput = true;
            startInfo.RedirectStandardError = true;
            startInfo.StandardInputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
            startInfo.StandardOutputEncoding = Encoding.UTF8;
            startInfo.StandardErrorEncoding = Encoding.UTF8;
        }

        using var process = new Process { StartInfo = startInfo };
        if (!process.Start())
        {
            throw new InvalidOperationException($"Could not start '{executable}'.");
        }

        OnProcessStarted?.Invoke(process.Id);
        TrySetPriority(process, priority);

        if (!managed)
        {
            return await RunUnmanagedAsync(process, cancellationToken).ConfigureAwait(false);
        }

        using var state = new PromptState(process.StandardInput.BaseStream);
        var stdoutTask = PumpAsync(process.StandardOutput, state, password!, verifyMode, cancellationToken);
        var stderrTask = PumpAsync(process.StandardError, state, password!, verifyMode, cancellationToken);
        var fallbackTask = RunFallbackAsync(process, state, password!, verifyMode, cancellationToken);

        var cancelled = false;
        try
        {
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            cancelled = true;
            TryKill(process);
            await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            state.CloseInput();
        }

        try
        {
            await Task.WhenAll(stdoutTask, stderrTask).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException or OperationCanceledException)
        {
            // The process exited while a pump was still reading; exit code and tails stand.
        }

        try
        {
            await fallbackTask.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Expected when the run is cancelled.
        }

        return new ProcessOutcome(
            process.ExitCode,
            cancelled,
            state.PromptsAnswered,
            state.OutputTail,
            state.ErrorTail);
    }

    private static async Task<ProcessOutcome> RunUnmanagedAsync(Process process, CancellationToken cancellationToken)
    {
        var cancelled = false;
        try
        {
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            cancelled = true;
            TryKill(process);
            await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
        }

        return new ProcessOutcome(process.ExitCode, cancelled, 0, string.Empty, string.Empty);
    }

    private static async Task PumpAsync(
        StreamReader reader,
        PromptState state,
        SecretBuffer password,
        bool verifyMode,
        CancellationToken cancellationToken)
    {
        var buffer = new char[1024];
        while (true)
        {
            var read = await reader.ReadAsync(buffer.AsMemory(), cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                return;
            }

            state.Append(buffer.AsSpan(0, read));
            await state.AnswerPendingPromptsAsync(password, verifyMode, cancellationToken).ConfigureAwait(false);
        }
    }

    private static async Task RunFallbackAsync(
        Process process,
        PromptState state,
        SecretBuffer password,
        bool verifyMode,
        CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();
        while (!process.HasExited && !cancellationToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(100, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            if (stopwatch.Elapsed < FallbackDelay || state.PromptsAnswered > 0)
            {
                continue;
            }

            await state.AnswerFallbackAsync(password, verifyMode, cancellationToken).ConfigureAwait(false);
        }
    }

    private static void TrySetPriority(Process process, ProcessPriority priority)
    {
        try
        {
            process.PriorityClass = priority switch
            {
                ProcessPriority.Idle => ProcessPriorityClass.Idle,
                ProcessPriority.BelowNormal => ProcessPriorityClass.BelowNormal,
                ProcessPriority.High => ProcessPriorityClass.High,
                _ => ProcessPriorityClass.Normal
            };
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
        {
            // Priority is best-effort; 7-Zip can still run.
        }
    }

    private static void TryKill(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch (InvalidOperationException)
        {
            // Already exited.
        }
        catch (System.ComponentModel.Win32Exception)
        {
            // Access denied while the process is tearing down.
        }
    }

    private sealed class PromptState(Stream stdin) : IDisposable
    {
        private readonly object _gate = new();
        private readonly StringBuilder _tail = new();
        private int _enterAnswered;
        private int _reenterAnswered;
        private int _promptsAnswered;
        private int _fallbackWritten;
        private int _inputClosed;

        public int PromptsAnswered => _promptsAnswered;

        public string OutputTail
        {
            get
            {
                lock (_gate)
                {
                    return _tail.ToString();
                }
            }
        }

        public string ErrorTail => string.Empty;

        public void Append(ReadOnlySpan<char> characters)
        {
            lock (_gate)
            {
                _tail.Append(characters);
                if (_tail.Length > TailLimit)
                {
                    _tail.Remove(0, _tail.Length - TailLimit);
                }
            }
        }

        public async Task AnswerPendingPromptsAsync(SecretBuffer password, bool verifyMode, CancellationToken cancellationToken)
        {
            var text = OutputTail.ToLowerInvariant();

            if (ContainsPrompt(text, "reenter password"))
            {
                if (Interlocked.CompareExchange(ref _reenterAnswered, 1, 0) == 0)
                {
                    await WriteSecretAsync(password, cancellationToken).ConfigureAwait(false);
                    Interlocked.Increment(ref _promptsAnswered);
                    CloseInput();
                }

                return;
            }

            if (ContainsPrompt(text, "enter password"))
            {
                if (Interlocked.CompareExchange(ref _enterAnswered, 1, 0) == 0)
                {
                    await WriteSecretAsync(password, cancellationToken).ConfigureAwait(false);
                    Interlocked.Increment(ref _promptsAnswered);
                    if (verifyMode)
                    {
                        CloseInput();
                    }
                }
            }

            if (ShouldCloseInput(text))
            {
                CloseInput();
            }        }

        public async Task AnswerFallbackAsync(SecretBuffer password, bool verifyMode, CancellationToken cancellationToken)
        {
            if (Interlocked.CompareExchange(ref _fallbackWritten, 1, 0) != 0)
            {
                return;
            }

            if (Interlocked.CompareExchange(ref _enterAnswered, 1, 0) != 0)
            {
                return;
            }

            await WriteSecretAsync(password, cancellationToken).ConfigureAwait(false);
            Interlocked.Increment(ref _promptsAnswered);
            if (verifyMode)
            {
                CloseInput();
            }
        }

        public void CloseInput()
        {
            if (Interlocked.CompareExchange(ref _inputClosed, 1, 0) != 0)
            {
                return;
            }

            try
            {
                stdin.Close();
            }
            catch (ObjectDisposedException)
            {
                // Already closed.
            }
            catch (IOException)
            {
                // The child closed its end first.
            }
        }

        private async Task WriteSecretAsync(SecretBuffer password, CancellationToken cancellationToken)
        {
            try
            {
                await password.WriteUtf8LineAsync(stdin, cancellationToken).ConfigureAwait(false);
            }
            catch (ObjectDisposedException)
            {
                // The child closed stdin before we answered.
            }
            catch (IOException)
            {
                // Same.
            }
        }

        private static bool ContainsPrompt(string text, string keyword)
        {
            var index = text.IndexOf(keyword, StringComparison.Ordinal);
            if (index < 0)
            {
                return false;
            }

            var colon = text.IndexOf(':', index + keyword.Length);
            return colon >= 0;
        }

        private static bool ShouldCloseInput(string text)
            => text.Contains("everything is ok", StringComparison.Ordinal);

        public void Dispose() => CloseInput();
    }
}
