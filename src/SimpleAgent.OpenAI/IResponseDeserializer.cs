using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.ServerSentEvents;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;
using SimpleAgent.Abstractions;
using SimpleAgent.Models.Runs;
using SimpleAgent.Models.Tools;
using SimpleAgent.Models.Turns;

namespace SimpleAgent.OpenAI;

/// <summary>Decodes a completed provider event independently of the streaming transport.</summary>
internal interface IResponseDeserializer
{
    /// <summary>Validates a response and its pending calls.</summary>
    /// <param name="response">The completed response object.</param>
    /// <param name="searches">Reconciled hosted search statuses for this turn.</param>
    ModelTurn Parse(JsonElement response, IReadOnlyList<string> searches);
}
