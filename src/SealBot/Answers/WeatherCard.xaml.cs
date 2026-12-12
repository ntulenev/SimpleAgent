using System.Windows.Automation;
using System.Windows.Controls;

namespace SealBot.Answers;

/// <summary>Displays the reported conditions and optional forecast alongside the weather presenter.</summary>
internal partial class WeatherCard : UserControl
{
    internal WeatherCard(Weather weather)
    {
        InitializeComponent();
        DataContext = weather;
        var periods = new Forecast[] { weather }.Concat(weather.Days ?? []);
        AutomationProperties.SetName(this, weather.Location + Environment.NewLine +
            string.Join(Environment.NewLine, periods.Select(day =>
                $"{day.Period} · {day.Temperature} · {day.Condition}" +
                (day.Details is null ? string.Empty : $" · {day.Details}"))));
    }
}

/// <summary>One reported period with an explicit temperature and its unit.</summary>
internal class Forecast
{
    internal bool IsComplete => AnswerWidget.IsLabel(Period) && AnswerWidget.IsLabel(Condition)
        && AnswerWidget.IsLabel(Temperature) && Temperature.Any(char.IsDigit)
        && Temperature.TrimEnd()[^1] is 'C' or 'F' or 'c' or 'f' or 'С' or 'с'
        && (Details is null || AnswerWidget.IsSingleLine(Details, MAX_DETAILS_LENGTH));

    /// <summary>Gets the local date or time represented by this reading.</summary>
    public required string Period { get; init; }
    /// <summary>Gets the temperature or range with its unit.</summary>
    public required string Temperature { get; init; }
    /// <summary>Gets the localized description of conditions.</summary>
    public required string Condition { get; init; }
    /// <summary>Gets supporting observations such as wind or precipitation.</summary>
    public string? Details { get; init; }

    private const int MAX_DETAILS_LENGTH = 240;
}

/// <summary>Weather for a named location with optional details and later periods.</summary>
internal sealed class Weather : Forecast
{
    internal bool IsValid => IsComplete && AnswerWidget.IsLabel(Location)
        && (Days is null || Days.Length <= MAX_DAYS && Days.All(day => day is { IsComplete: true }));

    /// <summary>Gets the location used to obtain this forecast.</summary>
    public required string Location { get; init; }
    /// <summary>Gets additional periods in forecast order.</summary>
    public Forecast[]? Days { get; init; }

    private const int MAX_DAYS = 7;
}
