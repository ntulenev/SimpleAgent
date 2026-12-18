using System.Windows;

namespace SealBot;

/// <summary>Hosts the local profile and note editor with confirmation for destructive actions.</summary>
internal partial class MemoryWindow : Window
{
    internal MemoryWindow(MemoryViewModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        InitializeComponent();
        model.Confirm = message => MessageBox.Show(this, message, Title, MessageBoxButton.YesNo,
            MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;
        Closed += (_, _) => model.CancelSearch();
        DataContext = model;
    }
}
