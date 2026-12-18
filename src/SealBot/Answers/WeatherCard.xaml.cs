using System.Windows.Automation;
using System.Windows.Controls;

namespace SealBot.Answers;

/// <summary>Displays the reported conditions and optional forecast alongside the weather presenter.</summary>
internal partial class WeatherCard : UserControl
{
    internal WeatherCard(Weather weather)
    {
        ArgumentNullException.ThrowIfNull(weather);
        InitializeComponent();
        DataContext = weather;
        var periods = new Forecast[] { weather }.Concat(weather.Days ?? []);
        AutomationProperties.SetName(this, weather.Location + Environment.NewLine +
            string.Join(Environment.NewLine, periods.Select(day =>
                $"{day.Period} · {day.Temperature} · {day.Condition}" +
                (day.Details is null ? string.Empty : $" · {day.Details}"))));
    }
}
