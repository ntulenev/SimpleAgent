using System.Text.Encodings.Web;
using System.Text.Json;

namespace SimpleAgent.Hosting;

/// <summary>Сохраняет символы исходного языка в JSON для модели.</summary>
internal static class PromptJson
{
    // Только для текста модели внутри JSON, без вставки в HTML.
    internal static readonly JsonSerializerOptions Options = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };
}
