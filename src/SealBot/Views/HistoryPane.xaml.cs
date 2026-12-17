using System.Windows.Controls;

namespace SealBot;

/// <summary>Shows locally saved conversations for the selected provider.</summary>
internal partial class HistoryPane : UserControl
{
    /// <summary>Loads the history browser and its keyboard bindings.</summary>
    public HistoryPane() => InitializeComponent();
}
