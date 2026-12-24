using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Deck.App.Platform;
using Deck.App.Themes;
using Deck.Core.Edge;
using Deck.Core.Notes;
using Deck.Core.Settings;

namespace Deck.App.Notes;

/// <summary>One note on the desktop. It is placed in physical pixels, so mixed display scaling cannot shift it.</summary>
public sealed partial class NoteWindow : Window, INoteWindow
{
    // These would change what is seen but not what is saved.
    private static readonly HashSet<ICommand> NotKept =
    [
        EditingCommands.IncreaseFontSize, EditingCommands.DecreaseFontSize, EditingCommands.ToggleSubscript, EditingCommands.ToggleSuperscript,
        EditingCommands.AlignLeft, EditingCommands.AlignCenter, EditingCommands.AlignRight, EditingCommands.AlignJustify, EditingCommands.ToggleNumbering,
    ];

    private readonly NotesApp app;
    private readonly ThemeService theme;
    private readonly Action openSettings;
    private readonly Action signIn;
    private readonly nint handle;
    private bool isTextChanged;
    private bool isLoading;
    private bool isClosing;

    public NoteWindow(NoteViewModel model, NotesApp app, ThemeService theme, Action openSettings, Action signIn)
    {
        (Model, this.app, this.theme, this.openSettings, this.signIn) = (model, app, theme, openSettings, signIn);
        InitializeComponent();
        DataContext = model;
        Words.Visibility = HasText ? Visibility.Visible : Visibility.Collapsed;
        Issues.Visibility = model.IsGitHub ? Visibility.Visible : Visibility.Collapsed;
        if (model.IsGitHub)
            (MinWidth, MinHeight) = (260, 280);
        ShowText();
        ShowLook();
        ShowFont();

        Words.TextChanged += (_, _) => isTextChanged |= !isLoading;
        DataObject.AddPastingHandler(Words, (_, e) => e.FormatToApply = DataFormats.UnicodeText);
        CommandManager.AddPreviewCanExecuteHandler(Words, (_, e) =>
        {
            if (NotKept.Contains(e.Command))
                (e.CanExecute, e.Handled) = (false, true);
        });
        DataObject.AddPastingHandler(Lines, OnPasteLines);
        PreviewKeyDown += OnShortcut;
        // It has no taskbar button to bring it back with.
        StateChanged += (_, _) => WindowState = WindowState.Normal;
        Activated += (_, _) => ShowFormats();
        Deactivated += (_, _) => ShowFormats();
        model.Replaced += OnReplaced;
        model.PropertyChanged += OnModelChanged;
        theme.Applied += ShowLook;
        app.Settings.Changed += OnSettingChanged;

        handle = new WindowInteropHelper(this).EnsureHandle();
        NativeMethods.SetWindowLong(handle, NativeMethods.GwlExStyle, NativeMethods.GetWindowLong(handle, NativeMethods.GwlExStyle) | NativeMethods.WsExToolWindow);
        NativeMethods.SetWindowLong(handle, NativeMethods.GwlStyle,
            NativeMethods.GetWindowLong(handle, NativeMethods.GwlStyle) & ~(nint)(NativeMethods.WsMinimizeBox | NativeMethods.WsMaximizeBox));
    }

    public NoteViewModel Model { get; }

    private bool HasText => !Model.IsChecklist && !Model.IsGitHub;

    PixelRect INoteWindow.Bounds => !isClosing && NativeMethods.GetWindowRect(handle, out var r) ? new(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top) : default;

    public void Place(PixelRect place, bool onTop)
    {
        Topmost = onTop;
        Pinned.Visibility = onTop ? Visibility.Visible : Visibility.Collapsed;
        // Twice, because arriving on a monitor with another scaling makes Windows change the size.
        for (var i = 0; i < 2; i++)
            NativeMethods.SetWindowPos(handle, 0, place.X, place.Y, place.Width, place.Height, NativeMethods.SwpNoActivate | NativeMethods.SwpNoZOrder);
    }

    public void Show(bool takeFocus)
    {
        ShowActivated = takeFocus;
        Show();
        if (!takeFocus)
        {
            NativeMethods.SetWindowPos(handle, 0, 0, 0, 0, 0, NativeMethods.SwpNoActivate | NativeMethods.SwpNoSize | NativeMethods.SwpNoMove);
            return;
        }

        Activate();
        if (Model.IsChecklist)
            FocusLine(Model.Items.LastOrDefault() ?? Model.AddItem());
        else if (Model.IsGitHub)
            Issues.TakeFocus();
        else
            Words.Focus();
    }

    public void Commit()
    {
        if (!isTextChanged)
            return;
        isTextChanged = false;
        Model.Text = NoteText.FromDocument(Words.Document);
    }

    void INoteWindow.Close()
    {
        isClosing = true;
        Model.Replaced -= OnReplaced;
        Model.PropertyChanged -= OnModelChanged;
        theme.Applied -= ShowLook;
        app.Settings.Changed -= OnSettingChanged;
        Close();
    }

    /// <summary>Alt+F4 hides the note like its own button does.</summary>
    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (isClosing)
            return;
        e.Cancel = true;
        Dispatcher.BeginInvoke(() => app.Hide(Model.Id));
    }

    private void OnReplaced()
    {
        // Leave the caret alone when only something else about the note changed.
        if (!isTextChanged && System.Text.Json.JsonSerializer.Serialize(NoteText.FromDocument(Words.Document)) != System.Text.Json.JsonSerializer.Serialize(Model.Text))
            ShowText();
        ShowLook();
    }

    private void ShowText()
    {
        isLoading = true;
        var caret = Words.Document.ContentStart.GetOffsetToPosition(Words.CaretPosition);
        Words.Document = NoteText.ToDocument(Model.Text);
        Words.CaretPosition = Words.Document.ContentStart.GetPositionAtOffset(caret) ?? Words.Document.ContentEnd;
        isLoading = false;
        ShowFont();
    }

    private void OnModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(NoteViewModel.Colour))
            ShowLook();
    }

    private void OnSettingChanged(string key)
    {
        if (key is "font" or "size")
            ShowFont();
    }

    private void ShowLook()
    {
        var colour = NoteColours.Find(Model.Colour);
        Set("NotePaper", theme.IsDark ? colour.DarkPaper : colour.Paper);
        Set("NoteBar", theme.IsDark ? colour.DarkBar : colour.Bar);
        Set("NoteInk", NoteColours.Ink(theme.IsDark));
        Title = Model.Note.Name;

        void Set(string key, Rgb c)
        {
            var brush = new SolidColorBrush(Color.FromRgb(c.R, c.G, c.B));
            brush.Freeze();
            Resources[key] = brush;
        }
    }

    private void ShowFont()
    {
        FontFamily = new(app.Settings.Get<string>("font"));
        FontSize = app.Settings.Get<double>("size");
        Words.FontFamily = Words.Document.FontFamily = FontFamily;
        Words.FontSize = Words.Document.FontSize = FontSize;
    }

    private void ShowFormats() => Formats.Visibility = IsActive && HasText ? Visibility.Visible : Visibility.Collapsed;

    private void OnShortcut(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.T && Keyboard.Modifiers == ModifierKeys.Control && Words.IsKeyboardFocusWithin)
        {
            Strike();
            e.Handled = true;
        }
        else if (e.Key == Key.N && Keyboard.Modifiers == ModifierKeys.Control)
        {
            app.New(NoteKind.Note);
            e.Handled = true;
        }
    }

    private void Strike()
    {
        var selection = Words.Selection;
        var now = selection.GetPropertyValue(Inline.TextDecorationsProperty) as TextDecorationCollection ?? [];
        var isStruck = now.Any(d => d.Location == TextDecorationLocation.Strikethrough);
        var next = new TextDecorationCollection(now.Where(d => d.Location != TextDecorationLocation.Strikethrough));
        if (!isStruck)
            next.Add(TextDecorations.Strikethrough);
        selection.ApplyPropertyValue(Inline.TextDecorationsProperty, next);
    }

    private void OnDone(object sender, RoutedEventArgs e) => app.Done(Model.Id);
    private void OnSnooze(object sender, RoutedEventArgs e) => app.Snooze(Model.Id);
    private void OnRefreshIssues(object sender, RoutedEventArgs e) => Model.GitHub?.RefreshCommand.Execute(null);
    private void OnOpenRepository(object sender, RoutedEventArgs e) => Model.GitHub?.OpenRepositoryCommand.Execute(null);
    private void OnChangeRepository(object sender, RoutedEventArgs e) => Model.GitHub?.ChangeRepositoryCommand.Execute(null);
    private void OnStrike(object sender, RoutedEventArgs e) => Strike();
    private void OnNew(object sender, RoutedEventArgs e) => app.New(Model.Note.Kind);
    private void OnHide(object sender, RoutedEventArgs e) => app.Hide(Model.Id);
    private void OnBin(object sender, RoutedEventArgs e) => app.Bin(Model.Id);
    private void OnSettings(object sender, RoutedEventArgs e) => openSettings();
    private void OnSignIn(object sender, RoutedEventArgs e) => signIn();
    private void OnToggleOnTop(object sender, RoutedEventArgs e) => app.SetOnTop(Model.Id, !app.IsOnTop(Model.Id));
    private void OnToggleHideDone(object sender, RoutedEventArgs e) => Model.HideDone = !Model.HideDone;

    private void OnMenu(object sender, RoutedEventArgs e)
    {
        var menu = (ContextMenu)Resources["NoteMenu"];
        (menu.PlacementTarget, menu.Placement) = ((UIElement)sender, PlacementMode.Bottom);
        menu.IsOpen = true;
    }

    private void OnMenuOpened(object sender, RoutedEventArgs e)
    {
        var items = ((ContextMenu)sender).Items.OfType<MenuItem>().Where(i => i.Header is string).DistinctBy(i => i.Header).ToDictionary(i => (string)i.Header);
        foreach (var item in ((ContextMenu)sender).Items.OfType<FrameworkElement>())
        {
            if (item is Separator { Tag: "Answer" } or MenuItem { Header: "Done" or "Snooze" })
                item.Visibility = Model.IsWaiting ? Visibility.Visible : Visibility.Collapsed;
        }

        items["Stay on top"].IsChecked = app.IsOnTop(Model.Id);
        items["Hide ticked lines"].IsChecked = Model.HideDone;
        items["Hide ticked lines"].Visibility = Model.IsChecklist ? Visibility.Visible : Visibility.Collapsed;
        foreach (var header in (string[])["Refresh issues", "Open the repository's issues", "Change repository"])
            items[header].Visibility = Model.GitHub is { HasRepository: true } ? Visibility.Visible : Visibility.Collapsed;
        var colours = items["Colour"];
        colours.Items.Clear();
        foreach (var colour in NoteColours.All)
        {
            var bar = theme.IsDark ? colour.DarkBar : colour.Bar;
            var choice = new MenuItem
            {
                Header = colour.Name,
                IsChecked = colour == NoteColours.Find(Model.Colour),
                Icon = new Border { Width = 14, Height = 14, CornerRadius = new(7), BorderThickness = new(1), Background = new SolidColorBrush(Color.FromRgb(bar.R, bar.G, bar.B)) },
            };
            ((Border)choice.Icon).SetResourceReference(Border.BorderBrushProperty, "Muted");
            choice.Click += (_, _) => Model.Colour = colour.Name;
            colours.Items.Add(choice);
        }
    }

    private void OnTimeKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
            ((TextBox)sender).GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
    }

    private static CheckItemViewModel LineOf(object sender) => (CheckItemViewModel)((FrameworkElement)sender).DataContext;

    private void OnAddLine(object sender, RoutedEventArgs e) => FocusLine(Model.AddItem());
    private void OnRemoveLine(object sender, RoutedEventArgs e) => Model.RemoveItem(LineOf(sender));

    private void OnLineKey(object sender, KeyEventArgs e)
    {
        var line = LineOf(sender);
        var index = Model.Items.IndexOf(line);
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        switch (key)
        {
            case Key.Enter:
                FocusLine(Model.AddItem(line));
                break;
            case Key.Back when line.Text.Length == 0 && Model.Items.Count > 1:
                Model.RemoveItem(line);
                FocusLine(Model.Items[Math.Max(0, index - 1)]);
                break;
            case Key.Up or Key.Down when Keyboard.Modifiers == ModifierKeys.Alt:
                Model.MoveItem(line, index + (key == Key.Up ? -1 : 1));
                FocusLine(line);
                break;
            default:
                return;
        }

        e.Handled = true;
    }

    /// <summary>A line holds one line of text, so more of them become lines of their own instead of being dropped.</summary>
    private void OnPasteLines(object sender, DataObjectPastingEventArgs e)
    {
        if (e.OriginalSource is not TextBox box || e.SourceDataObject.GetData(DataFormats.UnicodeText) is not string text)
            return;
        var lines = text.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
        if (lines.Count < 2)
            return;
        e.CancelCommand();
        box.SelectedText = lines[0];
        FocusLine(Model.AddLines(LineOf(box), lines.Skip(1)));
    }

    private void OnDragLine(object sender, DragDeltaEventArgs e)
    {
        var y = Mouse.GetPosition(Lines).Y;
        for (var i = 0; i < Model.Items.Count; i++)
        {
            if (Lines.ItemContainerGenerator.ContainerFromIndex(i) is not FrameworkElement { ActualHeight: > 0 } row)
                continue;
            var top = row.TranslatePoint(default, Lines).Y;
            if (y >= top && y < top + row.ActualHeight)
            {
                Model.MoveItem(LineOf(sender), i);
                return;
            }
        }
    }

    private void FocusLine(CheckItemViewModel line) => Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, () =>
    {
        if (Lines.ItemContainerGenerator.ContainerFromItem(line) is ContentPresenter row
            && row.ContentTemplate.FindName("Line", row) is TextBox box)
        {
            box.Focus();
            box.CaretIndex = box.Text.Length;
        }
    });
}
