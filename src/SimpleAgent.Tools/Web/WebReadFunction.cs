using System.Text.Json;
using SimpleAgent.Abstractions;
using SimpleAgent.Models.Documents;
using SimpleAgent.Models.Measurements;
using SimpleAgent.Models.Runs;
using SimpleAgent.Models.Tools;
using SimpleAgent.Models.Turns;

namespace SimpleAgent.Tools;

/// <summary>Resolves document and page requests under one run's download limits.</summary>
internal static class WebReadFunction
{
    internal static async Task<ToolExecution> ExecuteAsync(FunctionCall call, AttachmentAllowance allowance,
        IWebPageReader? pages, IWebDocumentReader? documents,
        CancellationToken token)
    {
        if (!allowance.WebDocumentsEnabled)
        {
            return ToolExecution.Failed(call, "Web document access is disabled.");
        }

        try
        {
            using var args = ToolArguments.Parse(call.Arguments);
            if (!Uri.TryCreate(args.RootElement.Required(JsonFields.URL), UriKind.Absolute, out var address) ||
                address.Scheme != Uri.UriSchemeHttps)
            {
                throw new FormatException("Expected an absolute public HTTPS document URL.");
            }

            var url = new UriBuilder(address) { Fragment = string.Empty }.Uri;
            if (call.Name is ToolNames.READ_WEB_PAGE or ToolNames.READ_ARCHIVED_PAGE)
            {
                string find = args.RootElement.Required(JsonFields.FIND);
                if (pages is null)
                {
                    return ToolExecution.Failed(call, "The page reader is unavailable.");
                }

                const string oversized = "This HTML page exceeds the download limit. Changing the fragment or " +
                    "find phrase cannot help. Use web search if available or a different source.";
                if (call.Name == ToolNames.READ_WEB_PAGE && allowance.IsOversizedPage(url))
                {
                    return ToolExecution.Failed(call, oversized);
                }
                if (!allowance.TryReadPage())
                {
                    return ToolExecution.Failed(call,
                        $"The task has used all {AttachmentAllowance.MAX_PAGE_READS} live or archived page reads.");
                }

                if (call.Name == ToolNames.READ_ARCHIVED_PAGE)
                {
                    var period = ArchivePeriod.Parse(args.RootElement.Required(JsonFields.FROM),
                        args.RootElement.Required(JsonFields.TO));
                    var archived = await pages.ReadArchivedPageAsync(url, period, find, token);
                    return ToolExecution.FromArchivedPage(call, archived);
                }

                try
                {
                    var page = await pages.ReadPageAsync(url, find, token);
                    return LocalFunctionDispatcher.CheckText(ToolExecution.FromPage(call,
                        page), args.RootElement, page.Source.Url);
                }
                catch (InvalidDataException ex) when (ex.Data[typeof(HttpContent)] is int)
                {
                    allowance.MarkOversizedPage(url);
                    return ToolExecution.Failed(call, oversized);
                }
            }

            if (documents is null)
            {
                return ToolExecution.Failed(call, "Web document access is disabled.");
            }

            var catalog = allowance.Documents;
            var handle = catalog.FindHandle(url);
            if (handle is null)
            {
                if (catalog.Count >= DocumentCatalog.MAX_DOCUMENTS)
                {
                    throw new InvalidDataException("The task's web document limit has been reached.");
                }

                handle = catalog.Register(url, await documents.ReadAsync(url, token));
            }

            return ToolExecution.FromWebDocument(call, handle, catalog.Resolve(handle));
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or HttpRequestException or TimeoutException
            or FormatException or JsonException or ArgumentException or InvalidOperationException
                or NotSupportedException
            or KeyNotFoundException)
        {
            return ToolExecution.Failed(call, ex.Message);
        }
    }
}
