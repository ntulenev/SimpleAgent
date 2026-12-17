using System.Text.RegularExpressions;

namespace SimpleAgent.Models.Runs;

/// <summary>Shares desktop presentation hints between the model request and the local renderer.</summary>
public static partial class DesktopTopics
{
    /// <summary>Finds explicit topic cues without overriding a request for plain text or code.</summary>
    /// <param name="question">The user's original message, without tool output or attachments.</param>
    public static DesktopTopic Detect(string question)
    {
        ArgumentNullException.ThrowIfNull(question);
        if (ExplicitFormat.IsMatch(question))
        {
            return DesktopTopic.Default;
        }

        if (Weather.IsMatch(question))
        {
            return DesktopTopic.Weather;
        }

        if (News.IsMatch(question))
        {
            return DesktopTopic.News;
        }

        if (Sports.IsMatch(question))
        {
            return DesktopTopic.Sports;
        }

        if (Hours.IsMatch(question) ||
            MatchesPlace(question, WhenPrefix, OpenOrCloseSuffix) ||
            MatchesPlace(question, IsPrefix, OpenSuffix))
        {
            return DesktopTopic.Hours;
        }

        if ((Address.IsMatch(question) || MatchesPlace(question, WherePrefix, LocatedSuffix)) &&
            !DigitalAddress.IsMatch(question))
        {
            return DesktopTopic.Address;
        }

        if (Recipe.IsMatch(question))
        {
            return DesktopTopic.Recipe;
        }

        if (NewYear.IsMatch(question))
        {
            return DesktopTopic.NewYear;
        }

        if (Christmas.IsMatch(question))
        {
            return DesktopTopic.Christmas;
        }

        if (Games.IsMatch(question))
        {
            return DesktopTopic.Games;
        }

        if (Steps.IsMatch(question))
        {
            return DesktopTopic.Steps;
        }

        if (List.IsMatch(question) && !Checklist.IsMatch(question))
        {
            return DesktopTopic.List;
        }

        return DesktopTopic.Default;
    }

    /// <summary>Returns the lowercase fence name used in both model instructions and desktop rendering.</summary>
    /// <param name="topic">The preferred desktop presentation.</param>
    public static string WidgetTag(this DesktopTopic topic) => topic.ToString().ToLowerInvariant();

    private static bool MatchesPlace(string question, Regex prefix, Regex suffix)
    {
        // Only the earliest prefix on each line matters. Retrying every prefix with .+ can rescan the same tail.
        ReadOnlySpan<char> text = question;
        foreach (var range in text.Split(LINE_FEED))
        {
            var line = text[range];
            var matches = prefix.EnumerateMatches(line);
            if (!matches.MoveNext())
            {
                continue;
            }

            var first = matches.Current;
            int placeStart = first.Index + first.Length;
            if (line.Length - placeStart >= MIN_PLACE_LENGTH && suffix.IsMatch(line[(placeStart + MIN_PLACE_LENGTH)..]))
            {
                return true;
            }
        }

        return false;
    }

    [GeneratedRegex(@"\b(?:when|what time) (?:does|do) ", OPTIONS)]
    private static partial Regex WhenPrefix { get; }

    [GeneratedRegex(@"\b(?:is|are) ", OPTIONS)]
    private static partial Regex IsPrefix { get; }

    [GeneratedRegex(@"\bwhere (?:is|are) ", OPTIONS)]
    private static partial Regex WherePrefix { get; }

    [GeneratedRegex(@" (?:open|close)\b", OPTIONS)]
    private static partial Regex OpenOrCloseSuffix { get; }

    [GeneratedRegex(@" open\b", OPTIONS)]
    private static partial Regex OpenSuffix { get; }

    [GeneratedRegex(@" located\b", OPTIONS)]
    private static partial Regex LocatedSuffix { get; }

    [GeneratedRegex(
        @"\b(?:json|yaml|xml|csv|plain text|text only|number only|no widgets?|без (?:виджет(?:а|ов)|карточ(?:ки|ек))|" +
        @"(?:просто|только|обычным) текстом|только (?:число|цифр\w*|код))\b", OPTIONS)]
    private static partial Regex ExplicitFormat { get; }

    [GeneratedRegex(
        @"\b(?:weather|rain(?:ing)?|snow(?:ing)?|forecast for (?:today|tomorrow|this weekend)|" +
        @"погод(?:[аеыу]|ой|к[аеу]|н\p{IsCyrillic}*)|метеопрогноз\w*|" +
        @"дожд[ьяеиёмю]+|снег[ауе]?|градусов (?:сейчас |завтра |сегодня )?в|прогноз (?:в |на )?(?:сегодня|завтра|" +
        @"выходные|неделю))\b", OPTIONS)]
    private static partial Regex Weather { get; }

    [GeneratedRegex(
        @"\b(?:news|headlines|current affairs|новост(?:ь|и|ей|ям|ями|ях|н\w*)|" +
        @"что (?:нового|произошло) в мире)\b", OPTIONS)]
    private static partial Regex News { get; }

    [GeneratedRegex(
        @"\b(?:sports?|football|soccer|tennis|hockey|basketball|volleyball|baseball|rugby|cricket|boxing|olympics|" +
        @"olympic games|" +
        @"backyard[ -]?ultra|ultra(?:marathon|trail)|marathon|triathlon|trail running|formula 1|" +
        @"nba|nhl|fifa|uefa|нхл|нба|фифа|уефа|(?:спорт|футбол|теннис|хокке|баскетбол|волейбол|биатлон|офсайд|" +
        @"олимпиад|олимпийск|чемпионат|матч|турнир|забег|триатлон|ультрамарафон|марафон)\p{IsCyrillic}*)\b", OPTIONS)]
    private static partial Regex Sports { get; }

    [GeneratedRegex(
        @"\b(?:(?:opening|business|working|store|office|holiday) hours|" +
        @"open (?:now|today|tomorrow)|часы работы|(?:график|режим|время) работы|" +
        @"(?:до|со) скольки|когда работ\w*|работает ли|открыт[аоы]? ли|" +
        @"открывается|закрывается|во сколько (?:откр|закр)\w*)\b", OPTIONS)]
    private static partial Regex Hours { get; }

    [GeneratedRegex(
        @"\b(?:address(?:es)?|how (?:do i|to) get to|" +
        @"адрес(?:а|ов|у|ом|е)?|где наход(?:ится|ятся)|как (?:добраться|проехать|пройти) до)\b", OPTIONS)]
    private static partial Regex Address { get; }

    [GeneratedRegex(
        @"\b(?:ip(?:v[46])?|mac|e-?mail|web|url|электронн\w* почт\w*|адрес (?:сайта|страницы|почты))\b", OPTIONS)]
    private static partial Regex DigitalAddress { get; }

    [GeneratedRegex(
        @"\b(?:recipes?|how (?:to|do i) (?:cook|bake)|what (?:can i|to) cook|рецепт(?:ы|а|у|ом|ов)?|" +
        @"(?:что|как) (?:можно )?(?:приготовить|готовить|испечь|сварить|запечь|пожарить))\b", OPTIONS)]
    private static partial Regex Recipe { get; }

    [GeneratedRegex(
        @"\b(?:new year(?:['’]s)?|нов(?:ый|ым|ого|ому|ом) год(?:а|ом|у)?|новогодн\w*)\b", OPTIONS)]
    private static partial Regex NewYear { get; }

    [GeneratedRegex(
        @"\b(?:christmas|xmas|рождеств\w*)\b", OPTIONS)]
    private static partial Regex Christmas { get; }

    [GeneratedRegex(
        @"\b(?:games?|gaming|video ?games?|gameplay|board ?games?|chess|игр(?:[аыуе]|ой|ах|ами)?|" +
        @"играть|поиграть|поиграем|видеоигр\w*|настолк\w*|геймпле\w*|шахмат\w*)\b", OPTIONS)]
    private static partial Regex Games { get; }

    [GeneratedRegex(
        @"\b(?:step[ -]by[ -]step|instructions for|how (?:to|do i) (?:clean|remove|wash|fold|organize|fix)|" +
        @"пошагов\w*|по шагам|инструкци[яию]|" +
        @"как (?:очистить|отмыть|удалить|сложить|собрать|починить|постирать))\b", OPTIONS)]
    private static partial Regex Steps { get; }

    [GeneratedRegex(
        @"\b(?:list(?:s| of)?|shortlist|спис(?:ок|к[аиуе]|ком)|перечисли\w*|подборк[аиу])\b", OPTIONS)]
    private static partial Regex List { get; }

    [GeneratedRegex(
        @"\b(?:checklist|to[ -]?do|shopping|packing|grocer(?:y|ies)|чек[ -]?лист\w*|дел|задач|покупок|" +
        @"продуктов|вещей|взять с собой)\b", OPTIONS)]
    private static partial Regex Checklist { get; }

    private const char LINE_FEED = '\n';
    private const int MIN_PLACE_LENGTH = 1;
    private const RegexOptions OPTIONS = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
}
