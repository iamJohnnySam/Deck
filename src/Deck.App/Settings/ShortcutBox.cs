using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using Deck.Core.Settings;

namespace Deck.App.Settings;

/// <summary>Records a shortcut as it is pressed. Tab still moves on; Delete or Backspace clears an optional one.</summary>
public sealed class ShortcutBox : TextBox
{
    public static readonly DependencyProperty ShortcutProperty = DependencyProperty.Register(
        nameof(Shortcut), typeof(string), typeof(ShortcutBox),
        new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, (d, _) => ((ShortcutBox)d).ShowValue())
        {
            DefaultUpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged,
        });

    public ShortcutBox()
    {
        IsReadOnly = true;
        IsReadOnlyCaretVisible = false;
        ToolTip = "Click here, then press the keys";
        GotKeyboardFocus += (_, _) => Text = "Press the keys...";
        LostKeyboardFocus += (_, _) => ShowValue();
        SetResourceReference(StyleProperty, typeof(TextBox));
        Loaded += (_, _) => ShowValue();
    }

    public string Shortcut
    {
        get => (string)GetValue(ShortcutProperty);
        set => SetValue(ShortcutProperty, value);
    }

    public bool IsOptional { get; set; }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var modifiers = Keyboard.Modifiers;
        if (Keyboard.IsKeyDown(Key.LWin) || Keyboard.IsKeyDown(Key.RWin))
            modifiers |= ModifierKeys.Windows;

        if (modifiers is ModifierKeys.None or ModifierKeys.Shift && key is Key.Tab or Key.Escape)
        {
            base.OnPreviewKeyDown(e);
            return;
        }

        e.Handled = true;
        if (IsOptional && modifiers == ModifierKeys.None && key is Key.Delete or Key.Back)
        {
            Shortcut = "";
            ShowValue();
            return;
        }

        var code = KeyInterop.VirtualKeyFromKey(key);
        var name = Core.Settings.Shortcut.KnownKeys.FirstOrDefault(k => k.Value == code).Key;
        if (name is null)
            return;

        // The WPF and Windows modifier flags have the same values.
        var pressed = new Shortcut((ShortcutModifiers)(int)modifiers, name).ToString();
        if (Core.Settings.Shortcut.TryParse(pressed, out _))
        {
            Shortcut = pressed;
            ShowValue();
        }
    }

    private void ShowValue() => Text = Shortcut.Length > 0 ? Shortcut : "None";
}
