using System.Diagnostics;
using System.Threading.Channels;
using Microsoft.Extensions.Logging;

namespace Earshot.Host.Infrastructure;

/// <summary>One running FFmpeg that takes data on stdin and gives data on stdout.</summary>
public sealed class FfmpegProcess : IDisposable
{
    public delegate void OutputHandler(ReadOnlySpan<byte> data);

    private readonly Process _process;
    private readonly Channel<ReadOnlyMemory<byte>> _input;
    private readonly OutputHandler _onOutput;
    private readonly Action _onExit;
    private readonly ILogger _logger;
    private int _disposed;

    /// <param name="path">Full path of ffmpeg.exe.</param>
    /// <param name="arguments">Command line, one item per argument.</param>
    /// <param name="inputQueue">How many pending writes to keep. When full, the oldest is dropped.</param>
    /// <param name="onOutput">Called from a background thread with every block read from stdout.</param>
    /// <param name="onExit">Called once if the process ends without being disposed.</param>
    /// <param name="logger">Receives what FFmpeg writes to stderr.</param>
    public FfmpegProcess(string path, IEnumerable<string> arguments, int inputQueue, OutputHandler onOutput, Action onExit, ILogger logger)
    {
        _onOutput = onOutput;
        _onExit = onExit;
        _logger = logger;
        _input = Channel.CreateBounded<ReadOnlyMemory<byte>>(
            new BoundedChannelOptions(inputQueue) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true });

        _process = Process.Start(new ProcessStartInfo(path, arguments)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        })!;
        ChildProcessJob.Add(_process);
        _process.ErrorDataReceived += (_, e) =>
        {
            if (!string.IsNullOrWhiteSpace(e.Data) && _disposed == 0)
            {
                _logger.LogWarning("ffmpeg: {Line}", e.Data);
            }
        };
        _process.BeginErrorReadLine();
        _ = Task.Run(WriteLoopAsync);
        _ = Task.Run(ReadLoopAsync);
    }

    /// <summary>Queues data. Never blocks.</summary>
    public void Write(ReadOnlyMemory<byte> data) => _input.Writer.TryWrite(data);

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }
        _input.Writer.TryComplete();
        try
        {
            _process.Kill();
        }
        catch (InvalidOperationException)
        {
            // Already gone.
        }
        _process.Dispose();
    }

    private async Task WriteLoopAsync()
    {
        try
        {
            var stdin = _process.StandardInput.BaseStream;
            await foreach (var data in _input.Reader.ReadAllAsync())
            {
                await stdin.WriteAsync(data);
                await stdin.FlushAsync();
            }
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException or InvalidOperationException)
        {
            // The process ended. The read loop reports it.
        }
    }

    private async Task ReadLoopAsync()
    {
        try
        {
            var stdout = _process.StandardOutput.BaseStream;
            var buffer = new byte[64 * 1024];
            int read;
            while ((read = await stdout.ReadAsync(buffer)) > 0)
            {
                _onOutput(buffer.AsSpan(0, read));
            }
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException or InvalidOperationException)
        {
            // The process ended.
        }
        catch (InvalidDataException e)
        {
            _logger.LogError(e, "Unexpected FFmpeg output");
        }
        if (_disposed == 0)
        {
            _onExit();
        }
    }
}
