using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using SimpleAgent.Models.Runs;

namespace SealBot.Answers;

/// <summary>Frames a free-form reply without inferring data from its text.</summary>
internal partial class TopicCard : UserControl
{
    /// <summary>Keeps the original selectable answer and its source links alongside a local mascot.</summary>
    /// <param name="topic">The topic identified in the question.</param>
    /// <param name="answer">The existing Markdown view.</param>
    internal TopicCard(DesktopTopic topic, FlowDocumentScrollViewer answer)
    {
        ArgumentNullException.ThrowIfNull(answer);
        InitializeComponent();
        Body.Content = answer;
        SetPortrait(Presenter, topic);
    }

    internal static void SetPortrait(Image presenter, DesktopTopic topic)
    {
        var image = new BitmapImage();
        image.BeginInit();
        image.UriSource = new Uri($"pack://application:,,,/SealBot;component/Assets/{topic}Seal.png");
        image.DecodePixelWidth = PRESENTER_PIXEL_WIDTH;
        image.EndInit();
        image.Freeze();
        presenter.Source = image;
        AutomationProperties.SetName(presenter, topic switch
        {
            DesktopTopic.Weather => "SealBot weather presenter",
            DesktopTopic.Sports => "SealBot athlete",
            _ => $"SealBot {topic}"
        });
    }

    private const int PRESENTER_PIXEL_WIDTH = 372;
}
