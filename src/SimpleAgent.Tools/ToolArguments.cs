using System.Text.Json;

namespace SimpleAgent.Tools;

/// <summary>Rejects repeated fields before any local tool selects a document or interprets a value.</summary>
internal static class ToolArguments
{
    internal static JsonDocument Parse(string payload) => JsonDocument.Parse(payload, _strictJson);

    private static readonly JsonDocumentOptions _strictJson = new() { AllowDuplicateProperties = false };
}
