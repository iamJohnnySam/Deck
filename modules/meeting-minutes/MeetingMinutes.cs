using System.Diagnostics;
using System.IO;
using Deck.Core.Apps;

namespace Deck.Modules.MeetingMinutes;

/// <summary>Takes meeting minutes with styles, bullets and pictures, kept as markdown files.</summary>
public sealed class MeetingMinutes(AppDescriptor descriptor) : IDeckApp
{
    private readonly Dictionary<string, MinutesWindow> open = new(StringComparer.OrdinalIgnoreCase);
    private AppSettings? settings;

    public AppDescriptor Descriptor { get; } = descriptor with { Icon = "\uE716" };

    /// <summary>The folder from Settings, or Documents\Meeting minutes.</summary>
    public string Folder => settings?.Get<string>("folder") is { Length: > 0 } chosen
        ? chosen
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Meeting minutes");

    public object CreatePanel(AppSettings settings)
    {
        this.settings = settings;
        return new MinutesPanel(this);
    }

    public void Invoke(string actionId)
    {
        if (actionId != "folder")
            return;
        Directory.CreateDirectory(Folder);
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{Folder}\"") { UseShellExecute = true });
    }

    /// <summary>Starts the minutes of a new meeting and opens them.</summary>
    public string Start(Meeting meeting)
    {
        Directory.CreateDirectory(Folder);
        var file = MinutesMarkdown.NewFile(Folder, meeting);
        File.WriteAllText(file, MinutesMarkdown.Write(meeting, []));
        Open(file);
        return file;
    }

    public void Open(string file)
    {
        if (!open.TryGetValue(file, out var window))
        {
            open[file] = window = new MinutesWindow(file);
            window.Closed += (_, _) => open.Remove(file);
            window.Show();
        }

        window.Activate();
    }

    /// <summary>The last 20 minutes written, newest first, with what to show for each.</summary>
    public IReadOnlyList<(string File, string Name, string When)> Recent()
    {
        if (!Directory.Exists(Folder))
            return [];
        return [.. new DirectoryInfo(Folder).GetFiles("*.md").OrderByDescending(f => f.LastWriteTimeUtc).Take(20).Select(f =>
        {
            var meeting = MinutesWindow.MeetingOf(f.FullName);
            return (f.FullName, meeting.Name, meeting.When);
        })];
    }
}
