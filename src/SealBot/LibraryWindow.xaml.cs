using System.Windows;
using Microsoft.Win32;

namespace SealBot;

/// <summary>Provides native selection and confirmation dialogs for the bound library editor.</summary>
internal partial class LibraryWindow : Window
{
    internal LibraryWindow(LibraryViewModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        InitializeComponent();
        model.SelectFiles = () =>
        {
            var dialog = new OpenFileDialog
            {
                Title = "Add knowledge documents",
                Filter = "Searchable documents|*.txt;*.md;*.pdf;*.docx",
                Multiselect = true
            };
            return dialog.ShowDialog(this) == true ? dialog.FileNames : [];
        };
        model.SelectFolder = () =>
        {
            var dialog = new OpenFolderDialog { Title = "Index a folder and its subfolders" };
            return dialog.ShowDialog(this) == true ? dialog.FolderName : null;
        };
        model.SelectSkill = () =>
        {
            var dialog = new OpenFileDialog { Title = "Select a trusted skill", Filter = "Agent skill|SKILL.md" };
            return dialog.ShowDialog(this) == true ? dialog.FileName : null;
        };
        model.Confirm = message => MessageBox.Show(this, message, Title, MessageBoxButton.YesNo,
            MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;
        model.CloseRequested += Close;
        Loaded += async (_, _) => await model.InitializeAsync();
        Closed += (_, _) => model.Cancel();
        DataContext = model;
    }
}
