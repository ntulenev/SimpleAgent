using System.Windows;
using Microsoft.Win32;
using SimpleAgent.Abstractions;
using SimpleAgent.Skills;

namespace SealBot;

/// <summary>Supplies native input selection, export and confirmation dialogs for task management.</summary>
internal partial class TasksWindow : Window
{
    private void BackToChat(object sender, RoutedEventArgs args) => Close();

    private void OpenLibrary(object sender, RoutedEventArgs args)
    {
        if (Owner is MainWindow { DataContext: ConversationViewModel conversation })
        {
            Close();
            conversation.ManageLibrary.Execute(null);
        }
    }

    private void OpenConnections(object sender, RoutedEventArgs args)
    {
        if (Owner is MainWindow { DataContext: ConversationViewModel conversation })
        {
            Close();
            if (!conversation.ConnectionsOpen)
            {
                conversation.ToggleConnections.Execute(null);
            }
        }
    }

    internal TasksWindow(TasksViewModel model, ISkillLoader skills, IAttachmentLoader attachments,
        IDesktopInputLoader inputs)
    {
        ArgumentNullException.ThrowIfNull(inputs);
        ArgumentNullException.ThrowIfNull(attachments);
        ArgumentNullException.ThrowIfNull(skills);
        ArgumentNullException.ThrowIfNull(model);
        InitializeComponent();
        Loaded += async (_, _) => await model.Board.ShowTasksAsync();
        model.PickLibrary = (active, apply) =>
        {
            var editor = new LibraryViewModel(model.Libraries, skills, attachments, inputs, active, apply)
            {
                ForTask = !model.Deep
            };
            new LibraryWindow(editor) { Owner = this }.ShowDialog();
        };
        model.PickFiles = () =>
        {
            var picker = new OpenFileDialog
            {
                Title = "Research files",
                Multiselect = true,
                Filter = "Documents and tables|*.txt;*.md;*.csv;*.json;*.pdf;*.xlsx;*.docx"
            };
            return picker.ShowDialog(this) == true ? picker.FileNames : [];
        };
        model.PickOutput = () =>
        {
            var picker = new SaveFileDialog { Filter = "Markdown|*.md", DefaultExt = ".md", Title = "Export answer" };
            return picker.ShowDialog(this) == true ? picker.FileName : null;
        };
        model.Confirm = message => MessageBox.Show(this, message, Title, MessageBoxButton.YesNo,
            MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;
        DataContext = model;
        Closed += (_, _) =>
        {
            model.Board.CancelRefresh();
            model.PickLibrary = null;
            model.PickFiles = null;
            model.PickOutput = null;
            model.Confirm = null;
            DataContext = null;
        };
    }
}
