using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using Deck.App.Apps;
using Deck.App.Platform;
using Deck.Core.Apps;
using Deck.Core.Storage;

namespace Deck.Modules.Ssh;

/// <summary>Saved SSH sessions, each opened in a window of its own and signed in with its saved password.</summary>
public sealed class SshSessions(AppDescriptor descriptor, WindowServices deck) : IDeckApp
{
    // Ssh asks this for the password. It reads it from Credential Manager through Deck, so the password is never in a file or on a command line.
    private const string AskPass = "@\"%DECK_EXE%\" --get-secret %DECK_SSH_SECRET%\r\n";

    private readonly JsonFileStore store = new(deck.DataFolder, TimeProvider.System);
    private readonly CredentialStore secrets = new(deck.SecretPrefix);

    public AppDescriptor Descriptor { get; } = descriptor with { Icon = "\uE756" };

    /// <summary>In Deck's data, so the sessions follow the user to their other PCs. Passwords stay on each PC.</summary>
    private string File => $"apps/{Descriptor.Id}/sessions.json";

    public object CreatePanel(AppSettings settings) => new SshPanel(this);

    public void Invoke(string actionId)
    {
    }

    public List<SshSession> All() => [.. store.Load<List<SshSession?>>(File).Value.Select(s => s?.Checked()).OfType<SshSession>().OrderBy(s => s.Name, StringComparer.CurrentCultureIgnoreCase)];

    /// <summary>Adds or replaces the session. An empty password keeps the one saved.</summary>
    public void Save(SshSession session, string password)
    {
        if (password.Length > 0)
            secrets.Set(Descriptor.Id, SecretKey(session), password);
        store.Save(File, All().Where(s => s.Id != session.Id).Append(session).ToList());
    }

    public void Delete(SshSession session)
    {
        store.Save(File, All().Where(s => s.Id != session.Id).ToList());
        secrets.Delete(Descriptor.Id, SecretKey(session));
    }

    public bool HasPassword(SshSession session) => secrets.Get(Descriptor.Id, SecretKey(session)) is not null;

    /// <summary>Opens the session in a new window. Returns a message for the user when it could not.</summary>
    public string? Connect(SshSession session)
    {
        // Windows' own ssh, as others (such as Git's) may not ask for passwords the same way.
        var ssh = Path.Combine(Environment.SystemDirectory, "OpenSSH", "ssh.exe");
        if (!System.IO.File.Exists(ssh))
            return "Windows' OpenSSH Client is not installed. Add it in Windows Settings, System, Optional features.";

        var hasPassword = HasPassword(session);
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"), "/c " + session.Command(ssh, hasPassword))
        {
            UseShellExecute = false,
            WorkingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        };
        if (hasPassword)
        {
            var askPass = Path.Combine(deck.SettingsFolder, $"{Descriptor.Id}-askpass.cmd");
            Directory.CreateDirectory(deck.SettingsFolder);
            if (!System.IO.File.Exists(askPass) || System.IO.File.ReadAllText(askPass) != AskPass)
                System.IO.File.WriteAllText(askPass, AskPass);
            start.Environment["SSH_ASKPASS"] = askPass;
            start.Environment["SSH_ASKPASS_REQUIRE"] = "force";
            start.Environment["DECK_EXE"] = Environment.ProcessPath;
            start.Environment["DECK_APP_ID"] = Descriptor.Id;
            start.Environment[SecretCommand.PrefixVariable] = deck.SecretPrefix;
            start.Environment["DECK_SSH_SECRET"] = SecretKey(session);
        }

        try
        {
            Process.Start(start)?.Dispose();
            return null;
        }
        catch (Win32Exception e)
        {
            return $"{session.Name} could not open: {e.Message}";
        }
    }

    private static string SecretKey(SshSession session) => $"password-{session.Id}";
}
