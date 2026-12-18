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
        DataContext = model;
    }
}
