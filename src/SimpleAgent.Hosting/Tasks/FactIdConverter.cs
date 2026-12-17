using System.Text.Json;
using System.Text.Json.Serialization;
using SimpleAgent.Models.Tasks;

namespace SimpleAgent.Hosting;

/// <summary>Preserves the scalar fact references in persisted calculation steps.</summary>
internal sealed class FactIdConverter : JsonConverter<FactId>
{
    public override bool HandleNull => true;

    /// <inheritdoc/>
    public override FactId Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        reader.TokenType == JsonTokenType.String && FactId.ParseOrNull(reader.GetString()) is { } id
            ? id : throw new JsonException("Invalid formula operand.");

    /// <inheritdoc/>
    public override void Write(Utf8JsonWriter writer, FactId value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentNullException.ThrowIfNull(value);
        writer.WriteStringValue(value.Value);
    }
}
