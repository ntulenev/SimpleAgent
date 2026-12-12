using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using SimpleAgent.Models.Runs;

namespace SealBot.Answers;

/// <summary>Frames a free-form sports or weather reply without inferring data from its text.</summary>
internal partial class TopicCard : UserControl
{
    /// <summary>Keeps the original selectable answer and its source links alongside a local mascot.</summary>
    /// <param name="topic">The topic identified in the question.</param>
    /// <param name="answer">The existing Markdown view.</param>
    internal TopicCard(DesktopTopic topic, RichTextBox answer)
    {
        InitializeComponent();
        Body.Content = answer;
        bool weather = topic == DesktopTopic.Weather;
        var image = new BitmapImage();
        image.BeginInit();
        image.UriSource = weather ? _weather : _athlete;
        image.DecodePixelWidth = PRESENTER_PIXEL_WIDTH;
        image.EndInit();
        Presenter.Source = image;
        AutomationProperties.SetName(Presenter, weather ? "SealBot weather presenter" : "SealBot athlete");
    }

    private const int PRESENTER_PIXEL_WIDTH = 372;
    private static readonly Uri _weather = new("pack://application:,,,/SealBot;component/Assets/WeatherSeal.png");
    private static readonly Uri _athlete = new("pack://application:,,,/SealBot;component/Assets/SportsSeal.png");
}
