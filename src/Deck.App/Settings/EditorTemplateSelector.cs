using System.Windows;
using System.Windows.Controls;

namespace Deck.App.Settings;

/// <summary>Finds the template named "Editor.Type" for a setting.</summary>
public sealed class EditorTemplateSelector : DataTemplateSelector
{
    public override DataTemplate? SelectTemplate(object item, DependencyObject container) =>
        item is SettingEditorViewModel editor
            ? ((FrameworkElement)container).FindResource($"Editor.{editor.Type}") as DataTemplate
            : null;
}
