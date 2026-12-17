using System.Text.Json;
using System.Text.Json.Serialization;

namespace SimpleAgent.Hosting;

/// <summary>Preserves the approval attempt without exposing it through the public model.</summary>
internal sealed class WorkApprovalConverter : JsonConverter<WorkApproval>
{
    /// <inheritdoc/>
    public override WorkApproval Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var saved = JsonSerializer.Deserialize<SavedApproval>(ref reader, options)
            ?? throw new JsonException("Invalid approval.");
        return new WorkApproval(saved.Id, saved.Tool, saved.Arguments, saved.Granted) { Attempt = saved.Attempt };
    }

    /// <inheritdoc/>
    public override void Write(Utf8JsonWriter writer, WorkApproval value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentNullException.ThrowIfNull(value);
        var saved = new SavedApproval(value.Id, value.Tool, value.Arguments, value.Granted, value.Attempt);
        JsonSerializer.Serialize(writer, saved, options);
    }
}
