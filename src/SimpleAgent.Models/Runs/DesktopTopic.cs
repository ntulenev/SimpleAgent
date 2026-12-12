using System.Text.RegularExpressions;

namespace SimpleAgent.Models.Runs;

/// <summary>Identifies a preferred presentation for a desktop answer.</summary>
public enum DesktopTopic
{
    /// <summary>Leave presentation to the requested or inferred answer format.</summary>
    Default,
    /// <summary>Show a forecast or current conditions with the weather presenter.</summary>
    Weather,
    /// <summary>Show a sporting event or explanation with the athlete.</summary>
    Sports
}

/// <summary>Shares desktop presentation hints between the model request and the local renderer.</summary>
public static class DesktopTopics
{
    /// <summary>Finds explicit topic cues without overriding a request for plain text or code.</summary>
    /// <param name="question">The user's original message, without tool output or attachments.</param>
    public static DesktopTopic Detect(string question)
    {
        if (_explicitFormat.IsMatch(question))
        {
            return DesktopTopic.Default;
        }

        if (_weather.IsMatch(question))
        {
            return DesktopTopic.Weather;
        }

        return _sports.IsMatch(question) ? DesktopTopic.Sports : DesktopTopic.Default;
    }

    private const RegexOptions OPTIONS = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant
        | RegexOptions.NonBacktracking;
    private static readonly Regex _explicitFormat = new(
        @"\b(?:json|yaml|xml|csv|plain text|text only|number only|no widgets?|без (?:виджет(?:а|ов)|карточ(?:ки|ек))|" +
        @"(?:просто|только|обычным) текстом|только (?:число|цифр\w*|код))\b", OPTIONS);
    private static readonly Regex _weather = new(
        @"\b(?:weather|rain(?:ing)?|snow(?:ing)?|forecast for (?:today|tomorrow|this weekend)|" +
        @"погод(?:[аеыу]|ой|к[аеу]|н\p{IsCyrillic}*)|метеопрогноз\w*|" +
        @"дожд[ьяеиёмю]+|снег[ауе]?|градусов (?:сейчас |завтра |сегодня )?в|прогноз (?:в |на )?(?:сегодня|завтра|" +
        @"выходные|неделю))\b", OPTIONS);
    private static readonly Regex _sports = new(
        @"\b(?:sports?|football|soccer|tennis|hockey|basketball|volleyball|baseball|rugby|cricket|boxing|olympics|" +
        @"backyard[ -]?ultra|ultra(?:marathon|trail)|marathon|triathlon|trail running|formula 1|" +
        @"nba|nhl|fifa|uefa|нхл|нба|фифа|уефа|(?:спорт|футбол|теннис|хокке|баскетбол|волейбол|биатлон|офсайд|" +
        @"олимпиад|чемпионат|матч|турнир|забег|триатлон|ультрамарафон|марафон)\p{IsCyrillic}*)\b", OPTIONS);
}
