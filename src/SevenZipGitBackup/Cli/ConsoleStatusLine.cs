using System.Diagnostics;
using System.Globalization;
using SevenZipGitBackup.Archiving;
using SevenZipGitBackup.IgnoreEngine;

namespace SevenZipGitBackup.Cli;

internal sealed class ConsoleStatusLine : IDisposable
{
    private static readonly TimeSpan DefaultRefreshInterval = TimeSpan.FromSeconds(1);

    private readonly TextWriter _writer;
    private readonly object _gate = new();
    private readonly Stopwatch _phaseStopwatch = new();
    private readonly System.Threading.Timer _timer;
    private string _phase;
    private string? _progressDetail;
    private int _lastWidth;
    private bool _disposed;

    public ConsoleStatusLine(TextWriter writer, string phase, TimeSpan? refreshInterval = null)
    {
        _writer = writer;
        _phase = phase;
        _phaseStopwatch.Start();

        lock (_gate)
        {
            RenderLocked();
        }

        var interval = refreshInterval ?? DefaultRefreshInterval;
        _timer = new System.Threading.Timer(_ => OnTick(), null, interval, interval);
    }

    public static ConsoleStatusLine? TryStart(bool interactive, string phase, TextWriter? writer = null)
        => interactive ? new ConsoleStatusLine(writer ?? Console.Out, phase) : null;

    public void SetPhase(string phase)
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _phase = phase;
            _progressDetail = null;
            _phaseStopwatch.Restart();
            RenderLocked();
        }
    }

    public void UpdateScanProgress(ScanProgress progress)
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _progressDetail =
                $"{progress.FilesScanned.ToString("N0", CultureInfo.InvariantCulture)} files, " +
                SevenZipArgumentBuilder.FormatBytes(progress.BytesScanned);
        }
    }

    internal void RefreshNow()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            RenderLocked();
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            ClearLocked();
        }

        _timer.Dispose();
    }

    private void OnTick()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            try
            {
                RenderLocked();
            }
            catch (IOException)
            {
                // Console may be closing; progress is best-effort.
            }
            catch (ObjectDisposedException)
            {
                // Console may be closing; progress is best-effort.
            }
        }
    }

    private void RenderLocked()
    {
        var elapsed = FormatElapsed(_phaseStopwatch.Elapsed);
        var text = _progressDetail is null
            ? $"{_phase} {elapsed}"
            : $"{_phase} {_progressDetail}, {elapsed}";
        var padded = _lastWidth > text.Length
            ? text + new string(' ', _lastWidth - text.Length)
            : text;

        _writer.Write('\r');
        _writer.Write(padded);
        _writer.Flush();
        _lastWidth = text.Length;
    }

    private void ClearLocked()
    {
        if (_lastWidth > 0)
        {
            _writer.Write('\r');
            _writer.Write(new string(' ', _lastWidth));
            _writer.Write('\r');
            _writer.Flush();
            _lastWidth = 0;
        }
    }

    private static string FormatElapsed(TimeSpan elapsed)
        => elapsed.TotalHours >= 1
            ? elapsed.ToString(@"hh\:mm\:ss", CultureInfo.InvariantCulture)
            : elapsed.ToString(@"mm\:ss", CultureInfo.InvariantCulture);
}
