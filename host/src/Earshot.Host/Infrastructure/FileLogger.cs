using System.Threading.Channels;
using Microsoft.Extensions.Logging;

namespace Earshot.Host.Infrastructure;

/// <summary>Writes the log to one file per day, and keeps a week of them.</summary>
public sealed class FileLoggerProvider : ILoggerProvider
{
    private const int DaysToKeep = 7;

    /// <summary>A day's file stops growing here, so nothing that floods the log can fill the disk.</summary>
    private const long MaxFileBytes = 20 * 1024 * 1024;

    private readonly string _folder;
    private readonly Channel<string> _queue = Channel.CreateBounded<string>(
        new BoundedChannelOptions(10_000) { FullMode = BoundedChannelFullMode.DropOldest });
    private readonly Task _writer;

    public FileLoggerProvider(string folder)
    {
        _folder = folder;
        Directory.CreateDirectory(folder);
        foreach (var old in Directory.GetFiles(folder, "earshot-*.log").Where(f => File.GetLastWriteTime(f) < DateTime.Now.AddDays(-DaysToKeep)))
        {
            File.Delete(old);
        }
        _writer = Task.Run(WriteLoopAsync);
    }

    public ILogger CreateLogger(string categoryName) => new Logger(this, categoryName.Split('.')[^1]);

    public void Dispose()
    {
        _queue.Writer.TryComplete();
        _writer.Wait(TimeSpan.FromSeconds(2));
    }

    private void Add(string line) => _queue.Writer.TryWrite(line);

    private async Task WriteLoopAsync()
    {
        while (await _queue.Reader.WaitToReadAsync())
        {
            var path = Path.Combine(_folder, $"earshot-{DateTime.Now:yyyy-MM-dd}.log");
            await using var file = new StreamWriter(new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite));
            var full = file.BaseStream.Length >= MaxFileBytes;
            while (_queue.Reader.TryRead(out var line))
            {
                if (!full)
                {
                    await file.WriteLineAsync(line);
                }
            }
        }
    }

    private sealed class Logger(FileLoggerProvider provider, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Information;

        public void Log<TState>(LogLevel level, EventId id, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (IsEnabled(level))
            {
                var error = exception is null ? "" : Environment.NewLine + exception;
                provider.Add($"{DateTime.Now:HH:mm:ss.fff} {level.ToString()[..4].ToUpperInvariant()} [{category}] {formatter(state, exception)}{error}");
            }
        }
    }
}
