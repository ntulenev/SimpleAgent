using System.Collections.Immutable;
using System.Globalization;
using SimpleAgent.Models.Documents;
using SimpleAgent.Models.Entities;
using SimpleAgent.Models.Measurements;
using SimpleAgent.Models.Runs;
using SimpleAgent.Models.Tables;
using SimpleAgent.Models.Time;
using SimpleAgent.Models.Turns;

namespace SimpleAgent.Models.Tools;

/// <summary>Validates calls and creates document tool receipts.</summary>
internal static class DocumentResults
{
    internal static ToolExecution FromWebDocument(FunctionCall call, DocumentHandle handle, WebDocument document)
    {
        ToolExecution.RequireTool(call, ToolNames.OPEN_DOCUMENT);
        ArgumentNullException.ThrowIfNull(handle);
        ArgumentNullException.ThrowIfNull(document);
        if (!handle.IsWebDocument)
        {
            throw new ArgumentException("Expected a web document handle.", nameof(handle));
        }

        return new(call, DocumentReceipt.Download(handle, document));
    }

    internal static ToolExecution FromArchiveMember(FunctionCall call, DocumentHandle handle, Attachment file,
        bool inspect)
    {
        ToolExecution.RequireTool(call, ToolNames.ARCHIVE_OPEN);
        ArgumentNullException.ThrowIfNull(handle);
        ArgumentNullException.ThrowIfNull(file);
        if (!handle.IsArchiveMember)
        {
            throw new ArgumentException("Expected a ZIP member handle.", nameof(handle));
        }

        return new(call, DocumentReceipt.Member(handle, file, inspect));
    }

    internal static ToolExecution FromPage(FunctionCall call, WebPageExcerpt page)
    {
        ArgumentNullException.ThrowIfNull(call);
        if (call.Name is not (ToolNames.READ_WEB_PAGE or ToolNames.INTERACT_WEB_PAGE))
        {
            throw new ArgumentException("Expected a web page reader call.", nameof(call));
        }

        ArgumentNullException.ThrowIfNull(page);
        return new(call, DocumentReceipt.Page(page));
    }

    internal static ToolExecution FromArchivedPage(FunctionCall call, ArchivedPage capture)
    {
        ToolExecution.RequireTool(call, ToolNames.READ_ARCHIVED_PAGE);
        ArgumentNullException.ThrowIfNull(capture);
        return new(call, DocumentReceipt.Snapshot(capture));
    }
}
