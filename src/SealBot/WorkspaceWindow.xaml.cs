using System.Windows;

namespace SealBot;

/// <summary>Hosts account-scoped projects and asks before deleting saved work.</summary>
internal partial class WorkspaceWindow : Window
{
    internal WorkspaceWindow(WorkspaceViewModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        InitializeComponent();
        model.Confirm = message => MessageBox.Show(this, message, Title, MessageBoxButton.YesNo,
            MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;
        Closing += (_, args) => args.Cancel = model.Busy;
        model.ExportPath = ExportPath;
        model.CloseRequested += Close;
        DataContext = model;
    }

    private string? ExportPath()
    {
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Export research to a new file",
            DefaultExt = ".md",
            Filter = "Markdown|*.md|Word document|*.docx|PDF document|*.pdf",
            FileName = "Research"
        };
        return dialog.ShowDialog(this) == true ? dialog.FileName : null;
    }
}
