using System.IO.Compression;
using System.Security.Cryptography;
using Earshot.Core.Setup;

namespace Earshot.Host.Setup;

/// <summary>
/// Gets FFmpeg when the PC has none: the same build the tests of Earshot run with, from the releases of its author. There is
/// nothing to install, just one file in the folder of Earshot. The hash is fixed, so a file that is not that one is never used.
/// </summary>
internal sealed class FfmpegDownload(HttpClient http, string target)
{
    public const string Address = "https://github.com/GyanD/codexffmpeg/releases/download/6.1.1/ffmpeg-6.1.1-essentials_build.zip";

    /// <summary>SHA-256 of that file, as winget publishes it (Gyan.FFmpeg.Essentials 6.1.1).</summary>
    private const string KnownHash = "742e32fc9f92681f9f254b925e1b613fdd8074ba40749d4879aefdb009b94cc5";

    private const long MaxBytes = 200 * 1024 * 1024;
    private const int BufferBytes = 128 * 1024;
    private const int Megabyte = 1024 * 1024;

    /// <summary>Only the tests expect something else.</summary>
    public string ExpectedHash { get; init; } = KnownHash;

    public async Task<SetupOutcome> RunAsync(Action<string> report, CancellationToken cancel)
    {
        var folder = Path.GetDirectoryName(target)!;
        Directory.CreateDirectory(folder);
        var zip = Path.Combine(folder, "ffmpeg.download");
        var extracted = Path.Combine(folder, "ffmpeg.extracted");
        try
        {
            var hash = await DownloadAsync(zip, report, cancel);
            if (!hash.Equals(ExpectedHash, StringComparison.OrdinalIgnoreCase))
            {
                return SetupOutcome.Failed("The downloaded file is not the expected one, so it was deleted");
            }
            report("Extracting");
            if (!await ExtractAsync(zip, extracted, cancel))
            {
                return SetupOutcome.Failed("The downloaded file does not contain ffmpeg.exe");
            }
            File.Move(extracted, target, overwrite: true);
            return SetupOutcome.Done(target);
        }
        catch (Exception e) when (e is HttpRequestException or IOException or InvalidDataException or UnauthorizedAccessException)
        {
            return SetupOutcome.Failed($"FFmpeg could not be downloaded: {e.Message}");
        }
        finally
        {
            File.Delete(zip);
            File.Delete(extracted);
        }
    }

    /// <summary>Returns the SHA-256 of what was downloaded.</summary>
    private async Task<string> DownloadAsync(string path, Action<string> report, CancellationToken cancel)
    {
        using var response = await http.GetAsync(Address, HttpCompletionOption.ResponseHeadersRead, cancel);
        response.EnsureSuccessStatusCode();
        var total = response.Content.Headers.ContentLength;
        await using var source = await response.Content.ReadAsStreamAsync(cancel);
        await using var file = File.Create(path);
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[BufferBytes];
        long received = 0;
        var reported = -1L;
        int read;
        while ((read = await source.ReadAsync(buffer, cancel)) > 0)
        {
            received += read;
            if (received > MaxBytes)
            {
                throw new InvalidDataException("the file is too big");
            }
            sha.AppendData(buffer, 0, read);
            await file.WriteAsync(buffer.AsMemory(0, read), cancel);
            if (received / Megabyte != reported)
            {
                reported = received / Megabyte;
                report(total is { } bytes ? $"Downloading: {reported} of {bytes / Megabyte} MB" : $"Downloading: {reported} MB");
            }
        }
        return Convert.ToHexString(sha.GetHashAndReset());
    }

    private static async Task<bool> ExtractAsync(string zip, string path, CancellationToken cancel)
    {
        await using var archive = await ZipFile.OpenReadAsync(zip, cancel);
        if (archive.Entries.FirstOrDefault(e => e.Name.Equals("ffmpeg.exe", StringComparison.OrdinalIgnoreCase)) is not { } entry)
        {
            return false;
        }
        await entry.ExtractToFileAsync(path, overwrite: true, cancel);
        return true;
    }
}
