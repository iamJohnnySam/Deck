using System.IO;
using System.Net.Http;
using System.Security.Cryptography;

namespace Deck.Modules.VideoDownloader;

/// <summary>Gets yt-dlp from its own releases, and keeps it only when it is the file they published.</summary>
public sealed class YtDlpInstaller(HttpClient web, string folder)
{
    public const string Releases = "https://github.com/yt-dlp/yt-dlp/releases/latest/download/";
    private const string Name = "yt-dlp.exe";

    public string Program { get; } = Path.Combine(folder, Name);

    public bool IsInstalled => File.Exists(Program);

    /// <summary>Gets the newest version, in place of the one that is there.</summary>
    /// <param name="progress">Told how much has arrived, from 0 to 1.</param>
    public async Task InstallAsync(IProgress<double> progress, CancellationToken cancel = default)
    {
        var sums = await web.GetStringAsync(Releases + "SHA2-256SUMS", cancel);
        var expected = Checksum(sums) ?? throw new DownloadException("yt-dlp did not publish a checksum, so it was not downloaded.");
        Directory.CreateDirectory(folder);
        var arriving = Program + ".part";
        try
        {
            using (var answer = await web.GetAsync(Releases + Name, HttpCompletionOption.ResponseHeadersRead, cancel))
            {
                answer.EnsureSuccessStatusCode();
                await using var from = await answer.Content.ReadAsStreamAsync(cancel);
                await using var to = File.Create(arriving);
                var buffer = new byte[128 * 1024];
                long arrived = 0;
                for (int read; (read = await from.ReadAsync(buffer, cancel)) > 0;)
                {
                    await to.WriteAsync(buffer.AsMemory(0, read), cancel);
                    arrived += read;
                    if (answer.Content.Headers.ContentLength is { } size and > 0)
                        progress.Report((double)arrived / size);
                }
            }

            await using (var file = File.OpenRead(arriving))
            {
                if (!Convert.ToHexString(await SHA256.HashDataAsync(file, cancel)).Equals(expected, StringComparison.OrdinalIgnoreCase))
                    throw new DownloadException("What arrived is not the file that yt-dlp published, so it was not kept. Try again later.");
            }

            File.Move(arriving, Program, overwrite: true);
        }
        finally
        {
            File.Delete(arriving);
        }
    }

    /// <summary>The checksum of yt-dlp.exe in the published list.</summary>
    public static string? Checksum(string sums) => sums.Split('\n')
        .Select(l => l.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        .FirstOrDefault(l => l is [{ Length: 64 }, Name])?[0];
}
