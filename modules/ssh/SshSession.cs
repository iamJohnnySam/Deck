using System.IO;
using System.Text.RegularExpressions;

namespace Deck.Modules.Ssh;

/// <summary>One saved session. Its password is in Windows Credential Manager, never here.</summary>
public sealed partial record SshSession(string Id, string Name, string Host, int Port, string User, string KeyFile)
{
    public string Address => $"{(User.Length > 0 ? User + "@" : "")}{Host}{(Port == 22 ? "" : $":{Port}")}";

    /// <summary>A session from what was typed, or null with the reason. Everything is checked because it ends up on a command line.</summary>
    public static SshSession? Make(string? id, string name, string host, string port, string user, string keyFile, out string why)
    {
        (name, host, user, keyFile) = (name.Trim(), host.Trim(), user.Trim(), keyFile.Trim());
        var hasPort = int.TryParse(port.Trim(), out var number);
        why = name.Length == 0 ? "Give the session a name."
            : name.Length > 60 ? "Keep the name to 60 characters."
            : !SafeHost().IsMatch(host) ? "Type a host name or address, such as server.example.com or 192.168.1.10."
            : !hasPort || number is < 1 or > 65535 ? "The port is a number from 1 to 65535."
            : !SafeUser().IsMatch(user) ? "The user name may hold letters, digits and . _ - @ \\ only."
            : keyFile.Length > 0 && (!Path.IsPathFullyQualified(keyFile) || keyFile.IndexOfAny(['"', '%']) >= 0) ? "Choose the key file with Browse, or leave it empty."
            : "";
        return why.Length > 0 ? null : new(id ?? Guid.NewGuid().ToString("N"), name, host, number, user, keyFile);
    }

    /// <summary>The session if it is still safe to run. Its file is synced, so it could have been changed on another PC or by hand.</summary>
    public SshSession? Checked() => SafeId().IsMatch(Id ?? "") && Make(Id, Name ?? "", Host ?? "", Port.ToString(), User ?? "", KeyFile ?? "", out _) is { } same && same == this ? this : null;

    /// <summary>What cmd.exe runs: ssh in this window, which waits on a failure so that its message can be read.</summary>
    public string Command(string ssh, bool hasPassword)
    {
        var parts = new List<string> { $"title {UnsafeInTitle().Replace(Name, " ")} & \"{ssh}\"", $"-p {Port}" };
        if (KeyFile.Length > 0)
            parts.Add($"-i \"{KeyFile}\"");

        // The saved password answers every question ssh asks, so it must not be asked to trust a new host: it learns that host's key instead.
        // A key that has changed is still refused.
        if (hasPassword)
            parts.Add("-o StrictHostKeyChecking=accept-new -o NumberOfPasswordPrompts=1");
        if (User.Length > 0)
            parts.Add($"-l {User}");
        parts.Add($"{Host} || pause");
        return string.Join(' ', parts);
    }

    [GeneratedRegex(@"\A[0-9a-f]{32}\z")]
    private static partial Regex SafeId();

    [GeneratedRegex(@"\A[A-Za-z0-9]([A-Za-z0-9._:-]*[A-Za-z0-9])?\z")]
    private static partial Regex SafeHost();

    [GeneratedRegex(@"\A([A-Za-z0-9._@\\][A-Za-z0-9._@\\-]*)?\z")]
    private static partial Regex SafeUser();

    [GeneratedRegex(@"[^\w .()@-]")]
    private static partial Regex UnsafeInTitle();
}
