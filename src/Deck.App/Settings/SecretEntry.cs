using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Deck.App.Settings;

/// <summary>Sends a typed secret to its editor on Enter or when the box is left, then empties the box.</summary>
public static class SecretEntry
{
    public static readonly DependencyProperty IsEnabledProperty = DependencyProperty.RegisterAttached(
        "IsEnabled", typeof(bool), typeof(SecretEntry), new PropertyMetadata(false, OnChanged));

    public static bool GetIsEnabled(PasswordBox box) => (bool)box.GetValue(IsEnabledProperty);

    public static void SetIsEnabled(PasswordBox box, bool value) => box.SetValue(IsEnabledProperty, value);

    private static void OnChanged(DependencyObject target, DependencyPropertyChangedEventArgs e)
    {
        if (target is not PasswordBox box || !(bool)e.NewValue)
            return;
        box.LostKeyboardFocus += (_, _) => Save(box);
        box.KeyDown += (_, key) =>
        {
            if (key.Key == Key.Enter)
                Save(box);
        };
    }

    private static void Save(PasswordBox box)
    {
        if (box.Password.Length == 0 || box.DataContext is not SettingEditorViewModel editor)
            return;
        editor.Text = box.Password;
        box.Clear();
    }
}
