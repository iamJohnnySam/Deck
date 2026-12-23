using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;

namespace Deck.App.Settings;

/// <summary>The Browse buttons beside file and folder settings.</summary>
public static class Browse
{
    public static ICommand File { get; } = new RelayCommand<SettingEditorViewModel>(editor =>
    {
        var dialog = new OpenFileDialog { Title = editor!.Label };
        if (dialog.ShowDialog() == true)
            editor.Text = dialog.FileName;
    });

    public static ICommand Folder { get; } = new RelayCommand<SettingEditorViewModel>(editor =>
    {
        var dialog = new OpenFolderDialog { Title = editor!.Label };
        if (dialog.ShowDialog() == true)
            editor.Text = dialog.FolderName;
    });
}
