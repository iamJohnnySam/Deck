using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Deck.Core.Apps;
using Deck.Core.Live;

namespace Deck.App.Live;

public interface IClipboardWatch
{
    /// <summary>Raised when something was copied, between Start and Stop.</summary>
    event Action? Changed;
    void Start();
    void Stop();

    /// <summary>The copied text, or null when it is not text or its program asked for it not to be kept.</summary>
    string? Read();
    bool Write(string text);
}

public sealed record CopiedItem(string Text)
{
    public string Preview { get; } = CopiedTexts.Preview(Text);
}

/// <summary>The last texts copied. It starts only when asked to, and forgets everything when Deck closes.</summary>
public sealed partial class ClipboardApp : ObservableObject, IDeckApp
{
    private readonly CopiedTexts texts = new();
    private readonly IClipboardWatch clipboard;
    private readonly AppSettings settings;
    private bool isAllowed;
    private bool isWatching;

    public ClipboardApp(IClipboardWatch clipboard, Func<AppDescriptor, AppSettings> settings)
    {
        (this.clipboard, this.settings) = (clipboard, settings(Description));
        clipboard.Changed += () =>
        {
            if (isWatching && texts.Add(clipboard.Read(), Most))
                Show();
        };
        this.settings.Changed += _ => Follow();
    }

    public static AppDescriptor Description { get; } = new("clipboard", "Clipboard history", AppKind.BuiltIn, "\uE77F", [new("clear", "Clear the list")],
        [
            new("on", "Keep what I copy", SettingType.Toggle, SettingDefinition.Json(false), Local: true),
            new("most", "Texts to keep", SettingType.Number, SettingDefinition.Json(25), 1, 200),
        ]);

    public AppDescriptor Descriptor => Description;

    [ObservableProperty]
    public partial IReadOnlyList<CopiedItem> Items { get; private set; } = [];

    [ObservableProperty]
    public partial string? Error { get; private set; }

    public bool IsOn
    {
        get => settings.Get<bool>("on");
        set => settings.TrySet("on", SettingDefinition.Json(value), out _);
    }

    /// <summary>Says what the empty list is for.</summary>
    public string? Hint => Items.Count > 0 ? null : IsOn ? "Texts that you copy show here." : "Nothing is kept yet.";

    private int Most => (int)settings.Get<double>("most");

    public object CreatePanel(AppSettings settings) => new ClipboardPanel { DataContext = this };

    public void Invoke(string actionId)
    {
        if (actionId == "clear")
            Clear();
    }

    /// <summary>Whether the app itself is turned on in Deck.</summary>
    public void Allow(bool isAllowed)
    {
        if (this.isAllowed == isAllowed)
            return;
        this.isAllowed = isAllowed;
        Follow();
    }

    [RelayCommand]
    private void Copy(CopiedItem item) => Error = clipboard.Write(item.Text) ? null : "Another program is using the clipboard. Try again.";

    [RelayCommand]
    private void Remove(CopiedItem item)
    {
        texts.Remove(item.Text);
        Show();
    }

    [RelayCommand]
    private void Clear()
    {
        texts.Clear();
        Show();
    }

    private void Follow()
    {
        var watch = isAllowed && IsOn;
        if (watch != isWatching)
        {
            isWatching = watch;
            if (watch)
            {
                clipboard.Start();
            }
            else
            {
                clipboard.Stop();
                texts.Clear();
            }
        }

        texts.Trim(Most);
        Show();
        OnPropertyChanged(nameof(IsOn));
    }

    private void Show()
    {
        Items = [.. texts.Items.Select(t => new CopiedItem(t))];
        OnPropertyChanged(nameof(Hint));
    }
}
