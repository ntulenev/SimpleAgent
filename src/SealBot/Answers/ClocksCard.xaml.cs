using System.Globalization;
using System.Windows.Automation;
using System.Windows.Controls;
using SimpleAgent.Models.Time;

namespace SealBot.Answers;

/// <summary>Shows one resolved instant in several time zones, including local calendar changes.</summary>
internal partial class ClocksCard : UserControl
{
    private ClocksCard(string title, CityTime[] times)
    {
        InitializeComponent();
        Heading.Text = title;
        Cities.ItemsSource = times;
        AutomationProperties.SetName(this, title + Environment.NewLine + string.Join(Environment.NewLine,
            times.Select(item => $"{item.Label} · {item.Date} {item.Time} · {item.Offset} ({item.Zone})")));
    }

    internal static ClocksCard? Create(Clocks clocks)
    {
        try
        {
            var instant = ZonedMoment.Resolve(clocks.Local, clocks.Cities[0].Zone);
            var times = clocks.Cities.Select(city => new CityTime(city.Label, city.Zone,
                instant.InZone(city.Zone).Value)).ToArray();
            return new ClocksCard(clocks.Title, times);
        }
        catch (FormatException)
        {
            // Missing or ambiguous source times must not be silently shifted.
            return null;
        }
    }
}

/// <summary>Local calendar date and clock reading for a single city.</summary>
/// <param name="Label">City name in the language of the answer.</param>
/// <param name="Zone">Time zone used to resolve the offset.</param>
/// <param name="Value">The common instant expressed in this zone.</param>
internal sealed record CityTime(string Label, string Zone, DateTimeOffset Value)
{
    /// <summary>Gets the sortable local date, including its year.</summary>
    public string Date => Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    /// <summary>Gets the local clock reading without dropping nonzero seconds.</summary>
    public string Time => Value.ToString(Value.Second == 0 ? "HH:mm" : "HH:mm:ss", CultureInfo.InvariantCulture);
    /// <summary>Gets the UTC offset in effect on the specified date.</summary>
    public string Offset => Value.ToString("'UTC'zzz", CultureInfo.InvariantCulture);
}

/// <summary>A named location requested for a clock comparison.</summary>
/// <param name="Label">Name shown to the user.</param>
/// <param name="Zone">System time-zone identifier.</param>
internal sealed record City(string Label, string Zone);

/// <summary>Local time in the first city and the locations to compare.</summary>
/// <param name="Title">Name of the shared event or conversion.</param>
/// <param name="Local">Source timestamp in ISO format.</param>
/// <param name="Cities">Source city followed by the destinations.</param>
internal sealed record Clocks(string Title, string Local, City[] Cities)
{
    internal bool IsValid => AnswerWidget.IsLabel(Title) && AnswerWidget.IsLabel(Local)
        && Cities is { Length: >= MIN_CITIES and <= MAX_CITIES }
        && Cities.All(city => city is not null && AnswerWidget.IsLabel(city.Label) && AnswerWidget.IsLabel(city.Zone));

    private const int MIN_CITIES = 2;
    private const int MAX_CITIES = 6;
}
