using System.Diagnostics;
using System.IO;
using System.Text;

namespace Deck.Modules.VideoDownloader;

/// <summary>The yt-dlp program on this PC.</summary>
public sealed class YtDlp(string program) : IVideoTool
{
    public async Task<int> RunAsync(IReadOnlyList<string> arguments, Action<string> output, Action<string> error, CancellationToken cancel)
    {
        cancel.ThrowIfCancellationRequested();
        using var process = new Process
        {
            StartInfo = new(program, arguments)
            {
                UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetDirectoryName(program)!,
                RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
            },
        };
        process.Start();
        // At once, and with the programs it started, so that nothing is left when Deck closes.
        await using (cancel.Register(() => Kill(process)))
        {
            await Task.WhenAll(ReadAsync(process.StandardOutput, output), ReadAsync(process.StandardError, error)).ConfigureAwait(false);
            await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
        }

        cancel.ThrowIfCancellationRequested();
        return process.ExitCode;
    }

    private static async Task ReadAsync(StreamReader from, Action<string> line)
    {
        while (await from.ReadLineAsync().ConfigureAwait(false) is { } text)
            line(text);
    }

    private static void Kill(Process process)
    {
        try
        {
            process.Kill(entireProcessTree: true);
        }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception or AggregateException)
        {
            // It has already ended.
        }
    }

    /// <summary>A program in the folders that Windows looks in, or null.</summary>
    public static string? Find(string name) => string.Join(Path.PathSeparator,
            new[] { EnvironmentVariableTarget.Process, EnvironmentVariableTarget.User, EnvironmentVariableTarget.Machine }.Select(t => Environment.GetEnvironmentVariable("PATH", t)))
        .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Where(Path.IsPathFullyQualified).Select(f => Path.Combine(f, name)).FirstOrDefault(File.Exists);
}
