using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;
using Deck.App.Platform;
using Deck.Core.Apps;
using Deck.Core.Storage;

namespace Deck.App.Apps;

/// <summary>Where window apps find things. The settings files hold every value in use, but no secrets.</summary>
public sealed record WindowServices(string DataFolder, string SettingsFolder, string SecretPrefix, Func<(string Mode, string Accent)> Theme);

/// <summary>An added app that is a program with its own window. It runs with the user's full rights.</summary>
public sealed class WindowApp(InstalledApp app, WindowServices deck) : IDeckApp, ILaunchedApp
{
    private Process? running;
    private AppSettings? followed;

    public AppDescriptor Descriptor { get; } = app.Manifest.Describe(app.Folder);

    private string SettingsFile => Path.GetFullPath(Path.Combine(deck.SettingsFolder, $"{app.Manifest.Id}.json"));

    public object CreatePanel(AppSettings settings) => throw new NotSupportedException("This app has its own window.");

    public void Invoke(string actionId) => throw new NotSupportedException("This app is started for each action.");

    public string? Launch(AppSettings settings, string? actionId)
    {
        if (actionId is null && running is { HasExited: false })
        {
            return ProcessTree.BringForward(running.Id) ? null : $"{app.Manifest.Name} is still starting, or has no window to show.";
        }

        try
        {
            Follow(settings);
            var started = Process.Start(Prepare(actionId));

            // An action may only pass a message to the copy that is already open, so that copy stays the one to bring forward.
            if (running is null or { HasExited: true })
            {
                running?.Dispose();
                running = started;
            }
            else
            {
                started?.Dispose();
            }

            return null;
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            return $"{app.Manifest.Name} could not start: {e.Message}";
        }
    }

    private ProcessStartInfo Prepare(string? actionId)
    {

        // Apart from the folder Deck keeps the app's settings in, so neither can overwrite the other.
        var data = Path.GetFullPath(Path.Combine(deck.DataFolder, "apps", app.Manifest.Id, "files"));
        Directory.CreateDirectory(data);
        var program = Path.GetFullPath(Path.Combine(app.Folder, app.Manifest.Entry));
        var start = new ProcessStartInfo(program)
        {
            WorkingDirectory = Path.GetFullPath(app.Folder),
            UseShellExecute = false,

            // A script's black console window would only be in the way.
            CreateNoWindow = Path.GetExtension(program).Equals(".cmd", StringComparison.OrdinalIgnoreCase),
        };
        if (actionId is not null)
        {
            start.ArgumentList.Add("--deck-action");
            start.ArgumentList.Add(actionId);
        }

        var (mode, accent) = deck.Theme();
        start.Environment["DECK_APP_ID"] = app.Manifest.Id;
        start.Environment["DECK_DATA_FOLDER"] = data;
        start.Environment["DECK_SETTINGS_FILE"] = SettingsFile;
        start.Environment["DECK_THEME"] = mode;
        start.Environment["DECK_ACCENT"] = accent;
        start.Environment["DECK_EXE"] = Environment.ProcessPath;
        start.Environment[SecretCommand.PrefixVariable] = deck.SecretPrefix;
        return start;
    }

    private void Follow(AppSettings settings)
    {
        WriteSettings(settings);
        if (followed == settings)
            return;
        followed = settings;
        settings.Changed += _ =>
        {
            // Removing the app's data deletes the file, and a later change must not bring it back.
            if (followed == settings && File.Exists(SettingsFile))
                WriteSettings(settings);
        };
    }

    private void WriteSettings(AppSettings settings)
    {
        var values = app.Manifest.Settings.Where(s => s.Type != SettingType.Secret).ToDictionary(s => s.Key, s => settings.Get<JsonElement>(s.Key));
        AtomicFile.Write(SettingsFile, JsonSerializer.SerializeToUtf8Bytes(values));
    }
}
