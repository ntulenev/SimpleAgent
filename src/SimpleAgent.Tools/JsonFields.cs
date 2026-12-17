using System.Text.Json;

namespace SimpleAgent.Tools;

/// <summary>Checks required string fields in local tool arguments.</summary>
internal static class JsonFields
{
    internal static string Required(this JsonElement element, string property) =>
        element.GetProperty(property).GetString() ?? throw new InvalidDataException($"Missing {property}.");

    internal const string COLUMN = "column";
    internal const string END_ZONE = "end_zone";
    internal const string ENTITY = "entity";
    internal const string FIND = "find";
    internal const string FROM = "from";
    internal const string KEY_COLUMN = "key_column";
    internal const string KIND = "kind";
    internal const string LABEL = "label";
    internal const string MARKDOWN = "markdown";
    internal const string OP = "op";
    internal const string OPERATION = "operation";
    internal const string PATH = "path";
    internal const string PROPERTY = "property";
    internal const string QUERY = "query";
    internal const string SHEET = "sheet";
    internal const string SQL = "sql";
    internal const string START = "start";
    internal const string START_ZONE = "start_zone";
    internal const string TO = "to";
    internal const string URL = "url";
    internal const string VALUE = "value";
    internal const string VALUE_COLUMN = "value_column";
    internal const string VIA = "via";
}
