namespace Deck.Core.Pins;

public static class PinList
{
    private static readonly string[] ProgramExtensions = [".exe", ".com", ".bat", ".cmd", ".lnk"];

    public static bool TryAdd(IReadOnlyList<PinnedItem> pins, string input, out List<PinnedItem> result, out string? error)
    {
        result = [.. pins];
        if (!TryCreate(input, out var pin, out error))
            return false;

        if (pins.FirstOrDefault(p => p.Target.Equals(pin!.Target, StringComparison.OrdinalIgnoreCase)) is { } existing)
        {
            error = $"{existing.Name} is already pinned.";
            return false;
        }

        result.Add(pin!);
        return true;
    }

    /// <summary>Recognises a program, file, folder or web address.</summary>
    public static bool TryCreate(string input, out PinnedItem? pin, out string? error)
    {
        pin = null;
        error = null;
        var target = Environment.ExpandEnvironmentVariables(input.Trim().Trim('"'));

        if (Uri.TryCreate(target, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp))
        {
            pin = Create(uri.Host, PinKind.Link, target);
            return true;
        }

        if (!Path.IsPathFullyQualified(target))
        {
            error = "Enter a full path or a web address starting with https://.";
            return false;
        }

        if (Directory.Exists(target))
        {
            var name = Path.GetFileName(Path.TrimEndingDirectorySeparator(target));
            pin = Create(name.Length > 0 ? name : target, PinKind.Folder, target);
            return true;
        }

        if (!File.Exists(target))
        {
            error = $"{target} was not found.";
            return false;
        }

        pin = ProgramExtensions.Contains(Path.GetExtension(target), StringComparer.OrdinalIgnoreCase)
            ? Create(Path.GetFileNameWithoutExtension(target), PinKind.Program, target)
            : Create(Path.GetFileName(target), PinKind.File, target);
        return true;
    }

    public static List<PinnedItem> Move(IReadOnlyList<PinnedItem> pins, string id, int newIndex)
    {
        var result = pins.ToList();
        var index = result.FindIndex(p => p.Id == id);
        if (index < 0)
            return result;
        var pin = result[index];
        result.RemoveAt(index);
        result.Insert(Math.Clamp(newIndex, 0, result.Count), pin);
        return result;
    }

    public static bool IsMissing(PinnedItem pin) =>
        pin.Kind != PinKind.Link && !File.Exists(pin.Target) && !Directory.Exists(pin.Target);

    private static PinnedItem Create(string name, PinKind kind, string target) =>
        new(Guid.NewGuid().ToString("N"), name, kind, target);
}
