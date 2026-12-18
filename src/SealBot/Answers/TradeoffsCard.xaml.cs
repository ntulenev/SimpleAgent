using System.Windows.Automation;
using System.Windows.Controls;

namespace SealBot.Answers;

/// <summary>Shows the benefits and drawbacks of one option side by side.</summary>
internal partial class TradeoffsCard : UserControl
{
    internal TradeoffsCard(Tradeoffs choice)
    {
        ArgumentNullException.ThrowIfNull(choice);
        InitializeComponent();
        DataContext = choice;
        AutomationProperties.SetName(this, string.Join(Environment.NewLine, choice.Title,
            Column(choice.ProsTitle, choice.Pros), Column(choice.ConsTitle, choice.Cons)));
    }

    private static string Column(string heading, string[] items) =>
        heading + Environment.NewLine + string.Join(Environment.NewLine, items.Select(item => "- " + item));
}
