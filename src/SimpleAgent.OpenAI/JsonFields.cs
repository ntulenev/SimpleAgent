using System.Text.Json;
using SimpleAgent.Models.Turns;

namespace SimpleAgent.OpenAI;

/// <summary>Checks required string fields at the Responses protocol boundary.</summary>
internal static class JsonFields
{
    internal static string Required(this JsonElement element, string property) =>
        element.GetProperty(property).GetString() ?? throw new InvalidDataException($"Missing {property}.");

    internal const string ACTION = "action";
    internal const string ANNOTATIONS = "annotations";
    internal const string ARGUMENTS = "arguments";
    internal const string CACHED_TOKENS = "cached_tokens";
    internal const string CALL_ID = "call_id";
    internal const string CONTENT = "content";
    internal const string FORMAT = "format";
    internal const string ID = "id";
    internal const string INCOMPLETE_DETAILS = "incomplete_details";
    internal const string INPUT = "input";
    internal const string INPUT_TOKENS = "input_tokens";
    internal const string INPUT_TOKENS_DETAILS = "input_tokens_details";
    internal const string INSTRUCTIONS = "instructions";
    internal const string ITEM = "item";
    internal const string ITEM_ID = "item_id";
    internal const string MAX_OUTPUT_TOKENS = "max_output_tokens";
    internal const string MAX_TOOL_CALLS = "max_tool_calls";
    internal const string MODEL = "model";
    internal const string NAME = "name";
    internal const string OUTPUT = "output";
    internal const string OUTPUT_TOKENS = "output_tokens";
    internal const string OUTPUT_TOKENS_DETAILS = "output_tokens_details";
    internal const string PARALLEL_TOOL_CALLS = "parallel_tool_calls";
    internal const string PREVIOUS_RESPONSE_ID = "previous_response_id";
    internal const string QUERIES = "queries";
    internal const string QUERY = "query";
    internal const string REASON = "reason";
    internal const string REASONING = "reasoning";
    internal const string REASONING_TOKENS = "reasoning_tokens";
    internal const string REFUSAL = "refusal";
    internal const string RESPONSE = "response";
    internal const string SCHEMA = "schema";
    internal const string STATUS = "status";
    internal const string STORE = "store";
    internal const string STREAM = "stream";
    internal const string TEXT = "text";
    internal const string TITLE = "title";
    internal const string TOOL_CHOICE = "tool_choice";
    internal const string TOOLS = "tools";
    internal const string TOTAL_TOKENS = "total_tokens";
    internal const string TYPE = "type";
    internal const string URL = "url";
    internal const string USAGE = "usage";
}
