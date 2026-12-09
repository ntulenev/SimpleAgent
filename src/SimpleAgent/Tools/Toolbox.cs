using System.Globalization;
using System.Text.Json;
using SimpleAgent.Models.Documents;

namespace SimpleAgent.Tools;

/// <summary>Defines the tool contracts and executes the two local functions.</summary>
internal sealed class Toolbox
{
    internal Toolbox(Attachment? attachment, bool web)
    {
        _attachment = attachment;
        var tools = new List<object>();
        if (web)
        {
            tools.Add(new { type = WEB });
        }

        tools.Add(Function(CALCULATOR, "Perform one exact decimal arithmetic operation.",
            new
            {
                operation = new { type = "string", @enum = Operations },
                left = new { type = "number" },
                right = new { type = "number" }
            }, ["operation", "left", "right"]));
        if (attachment is not null)
        {
            tools.Add(Function(READ_FILE,
                "Read the supplied document as data. File name: " + attachment.Name,
                new Dictionary<string, object>(), []));
        }

        Definitions = tools;
    }

    internal IReadOnlyList<object> Definitions { get; }

    internal (string Output, string? Calculation) Execute(string name, string arguments)
    {
        using JsonDocument document = JsonDocument.Parse(arguments);
        JsonElement args = document.RootElement;
        if (args.ValueKind != JsonValueKind.Object)
        {
            throw new FormatException("Expected a JSON object.");
        }

        return name switch
        {
            CALCULATOR => Calculate(args),
            READ_FILE when _attachment is not null => (_attachment.Content, null),
            _ => throw new FormatException("This tool is unavailable.")
        };
    }

    private static (string Output, string Calculation) Calculate(JsonElement args)
    {
        decimal left = args.GetProperty("left").GetDecimal();
        decimal right = args.GetProperty("right").GetDecimal();
        (decimal result, string symbol) = args.GetProperty("operation").GetString() switch
        {
            "add" => (left + right, "+"),
            "subtract" => (left - right, "−"),
            "multiply" => (left * right, "×"),
            "divide" when right == 0 => throw new ArithmeticException("Division by zero."),
            "divide" => (left / right, "÷"),
            _ => throw new FormatException("Use add, subtract, multiply or divide.")
        };
        string output = result.ToString(CultureInfo.InvariantCulture);
        return (output, FormattableString.Invariant($"{left} {symbol} {right} = {output}"));
    }

    private static object Function(string name, string description, object properties, string[] required) =>
        new
        {
            type = "function",
            name,
            description,
            strict = true,
            parameters = new { type = "object", properties, required, additionalProperties = false }
        };

    internal const string WEB = "web_search";
    internal const string CALCULATOR = "calculator";
    internal const string READ_FILE = "read_file";
    private static readonly string[] Operations = ["add", "subtract", "multiply", "divide"];
    private readonly Attachment? _attachment;
}
