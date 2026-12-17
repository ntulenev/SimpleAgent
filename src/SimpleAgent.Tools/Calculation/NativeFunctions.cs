using System.Text.Json;
using Microsoft.Extensions.AI;
using SimpleAgent.Models.Measurements;
using SimpleAgent.Models.Tools;

namespace SimpleAgent.Tools;

/// <summary>Defines the stateless, synchronous functions shared by the schema and execution adapters.</summary>
public static class NativeFunctions
{
    /// <summary>Returns the typed function for an advertised numeric operation.</summary>
    /// <param name="name">The exact registered tool name.</param>
    public static AIFunction Get(string name) => name switch
    {
        ToolNames.CALCULATOR => _calculator,
        ToolNames.UNIT_CONVERT => _convert,
        _ => throw new ArgumentOutOfRangeException(nameof(name))
    };

    internal static ToolExecution Invoke(ToolInput input)
    {
        var function = Get(input.Call.Name);
        var arguments = new AIFunctionArguments();
        foreach (var parameter in function.JsonSchema.GetProperty(PROPERTIES_KEY).EnumerateObject())
        {
            var value = input.Arguments.GetProperty(parameter.Name);
            if (value.ValueKind == JsonValueKind.Null)
            {
                throw new FormatException($"Missing {parameter.Name}.");
            }
            arguments[parameter.Name] = value;
        }

        // Only synchronous delegates with an identity result marshaller belong in this dispatcher.
        var pending = function.InvokeAsync(arguments, input.Token);
        if (!pending.IsCompleted)
        {
            throw new InvalidOperationException("Expected a synchronous numeric function.");
        }
        return pending.GetAwaiter().GetResult() switch
        {
            Calculation result => ToolExecution.FromCalculation(input.Call, result),
            UnitConversion result => ToolExecution.FromConversion(input.Call, result),
            _ => throw new InvalidDataException("Unexpected numeric tool result.")
        };
    }

    private static Calculation Calculate(string operation, decimal left, decimal right) =>
        _operations.TryGetValue(operation, out var value) ? Calculation.Evaluate(value, left, right)
            : throw new FormatException("Use add, subtract, multiply or divide.");

    private static UnitConversion ConvertUnits(decimal value, string from, string to) =>
        UnitConversion.Convert(value, from, to);

    private static AIFunction Create(Delegate method, string name, string description) =>
        AIFunctionFactory.Create(method, new AIFunctionFactoryOptions
        {
            Name = name,
            Description = description,
            SerializerOptions = JsonSerializerOptions.Default,
            MarshalResult = static (result, _, _) => ValueTask.FromResult(result),
            ExcludeResultSchema = true,
            JsonSchemaCreateOptions = new AIJsonSchemaCreateOptions
            {
                TransformOptions = new AIJsonSchemaTransformOptions
                {
                    DisallowAdditionalProperties = true,
                    RequireAllProperties = true
                },
                TransformSchemaNode = (context, node) =>
                {
                    if (context.TypeInfo.Type == typeof(string))
                    {
                        IEnumerable<string> values = name == ToolNames.CALCULATOR
                            ? _operations.Keys : UnitConversion.Symbols;
                        node["enum"] = JsonSerializer.SerializeToNode(values);
                    }
                    return node;
                }
            }
        });

    private static readonly Dictionary<string, ArithmeticOperation> _operations =
        Enum.GetValues<ArithmeticOperation>().ToDictionary(operation => operation.ToString().ToLowerInvariant());
    private static readonly AIFunction _calculator = Create(Calculate, ToolNames.CALCULATOR,
        "Perform one exact decimal arithmetic operation.");
    private static readonly AIFunction _convert = Create(ConvertUnits, ToolNames.UNIT_CONVERT,
        "Convert a measurement between compatible units before comparing quantities. Temperatures are " +
        "absolute, oz is mass, US gal is liquid, and d is a fixed 24 hours. Supply canonical symbols.");

    private const string PROPERTIES_KEY = "properties";
}
