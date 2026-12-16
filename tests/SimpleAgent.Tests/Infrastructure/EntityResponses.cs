using System.Net;
using System.Text;
using System.Text.Json;
using SimpleAgent.Hosting;
using SimpleAgent.Models.Entities;
using SimpleAgent.Models.Runs;
using SimpleAgent.Models.Tools;
using SimpleAgent.Tools;
using Xunit;
using static SimpleAgent.Tests.DocumentResponses;
using static SimpleAgent.Tests.ResponseFrames;

namespace SimpleAgent.Tests;

internal static class EntityResponses
{
    internal static object Lookup(string call, string entity, string property) =>
        Call(call, ToolNames.ENTITY_LOOKUP, JsonSerializer.Serialize(new { entity, property }));

    internal static HttpResponseMessage JsonBody(string json) =>
        Body(Encoding.UTF8.GetBytes(json), "application/json");

    internal static string Claims(string property, string[] ids) => JsonSerializer.Serialize(new
    {
        claims = new Dictionary<string, object>
        {
            [property] = ids.Select(id => new
            {
                rank = "normal",
                mainsnak = new { datavalue = new { type = "wikibase-entityid", value = new { id } } }
            })
        }
    });
}
