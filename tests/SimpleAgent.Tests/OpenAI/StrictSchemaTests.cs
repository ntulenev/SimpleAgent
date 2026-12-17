using System.Text.Json;
using Microsoft.Extensions.AI;
using SimpleAgent.Models.Documents;
using SimpleAgent.Models.Runs;
using SimpleAgent.Models.Tools;
using SimpleAgent.OpenAI;
using Xunit;

namespace SimpleAgent.Tests;

public sealed class StrictSchemaTests
{
    [Fact]
    public void RequiredFieldsMatchEverySerializedObjectIncludingNestedAndDynamicFields()
    {
        var text = new PdfTextDocument(["first", "second"]);
        var scan = Attachment.FromScannedPdf("scan.pdf", OcrSource.FromPdf([1], text.PageCount), text);
        var task = new AgentTask("Read", false, scan);
        string[] names =
        [
            ToolNames.SELECT_ATTACHMENT,
            ToolNames.ASK_USER,
            ToolNames.TABLE_LIST,
            ToolNames.TABLE_READ,
            ToolNames.TABLE_QUERY,
            ToolNames.PDF_SEARCH,
            ToolNames.PDF_READ_PAGE,
            ToolNames.JSON_LIST,
            ToolNames.DATA_QUERY,
            ToolNames.TABLE_JOIN,
            ToolNames.TABLE_COMPARE,
            ToolNames.ARCHIVE_LIST,
            ToolNames.ARCHIVE_OPEN,
            ToolNames.ENTITY_LOOKUP,
            ToolNames.ENTITY_PATH,
            ToolNames.INTERACT_WEB_PAGE,
            ToolNames.READ_ARCHIVED_PAGE,
            ToolNames.READ_WEB_PAGE,
            ToolNames.OPEN_DOCUMENT,
            ToolNames.DOCX_FIND,
            ToolNames.OCR_READ,
            ToolNames.TRANSCRIBE_AUDIO,
            ToolNames.INSPECT_IMAGE,
            ToolNames.WRITE_REPORT,
            ToolNames.EVIDENCE_FIND,
            ToolNames.DATE_MATH,
            ToolNames.READ_FILE,
        ];
        var definitions = ToolSchemaMapper.Declarations(task, names).Cast<AIFunctionDeclaration>().ToArray();
        Assert.Equal(names, definitions.Select(definition => definition.Name));
        foreach (var definition in definitions)
        {
            Check(definition.JsonSchema);
        }
    }

    [Theory]
    [InlineData(ToolNames.OPEN_DOCUMENT, "url")]
    [InlineData(ToolNames.READ_WEB_PAGE, "url", "find", "expected_text")]
    [InlineData(ToolNames.ENTITY_LOOKUP, "entity", "property")]
    [InlineData(ToolNames.ENTITY_PATH, "entity", "via", "property", "include_root")]
    [InlineData(ToolNames.TABLE_READ, "sheet", "range", "bottom_right")]
    [InlineData(ToolNames.PDF_SEARCH, "query")]
    [InlineData(ToolNames.JSON_LIST, "document")]
    public void StrictFieldsPreserveHandlerArguments(string name, params string[] expected)
    {
        var task = new AgentTask("Read", false, null);
        var definition = Assert.IsAssignableFrom<AIFunctionDeclaration>(
            Assert.Single(ToolSchemaMapper.Declarations(task, [name])));
        var required = definition.JsonSchema.GetProperty("required");
        Assert.Equal(expected, required.EnumerateArray().Select(key => key.GetString()));
    }

    private static void Check(JsonElement schema)
    {
        if (schema.TryGetProperty("items", out var items))
        {
            Check(items);
        }
        if (!schema.TryGetProperty("properties", out var properties))
        {
            return;
        }
        var keys = properties.EnumerateObject().Select(field => field.Name).ToArray();
        Assert.Equal(keys.Distinct(), schema.GetProperty("required").EnumerateArray().Select(key => key.GetString()));
        Assert.False(schema.GetProperty("additionalProperties").GetBoolean());
        foreach (var field in properties.EnumerateObject())
        {
            Check(field.Value);
        }
    }
}
