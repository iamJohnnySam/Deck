namespace Deck.App.Updates;

/// <summary>Where new versions come from. Versions are plain text, such as "1.2.0".</summary>
public interface IUpdateFeed
{
    /// <summary>False for a copy that was built or unzipped, which cannot update itself.</summary>
    bool IsInstalled { get; }

    /// <summary>A version that is downloaded and waits to be put in place.</summary>
    string? Pending { get; }

    /// <summary>Looks for a newer version, and gives null when there is none.</summary>
    Task<string?> CheckAsync();

    /// <summary>Downloads the version that was found last.</summary>
    Task DownloadAsync();

    /// <summary>Puts the waiting version in place once Deck has closed, which the caller must do at once.</summary>
    void ApplyAfterExit(bool restart);
}
