using System.Text.Json;
using SimpleAgent.Abstractions;
using SimpleAgent.Models.Documents;
using SimpleAgent.Models.Runs;
using SimpleAgent.Models.Tools;
using SimpleAgent.Models.Turns;

namespace SimpleAgent.Tools;

/// <summary>Exposes a local ZIP directory and opens selected files for subsequent tool calls.</summary>
internal static class ArchiveFunctions
{
    internal static async Task<ToolExecution> ExecuteAsync(FunctionCall call, ArchiveBundle? archive,
        IArchiveMemberReader? reader, DocumentCatalog catalog, CancellationToken token)
    {
        if (archive is null)
        {
            return ToolExecution.Failed(call, "Archive tools require a local ZIP attachment.");
        }

        try
        {
            using var json = ToolArguments.Parse(call.Arguments);
            var args = json.RootElement;
            if (call.Name == ToolNames.ARCHIVE_LIST)
            {
                if (args.ValueKind != JsonValueKind.Object || args.EnumerateObject().Any())
                {
                    throw new FormatException("archive_list takes an empty arguments object.");
                }

                var entries = archive.Members.Select(member =>
                    $"{member.Path} · {member.Length} bytes · {(member.CanOpen ? "readable" : "unsupported")}");
                return ToolExecution.FromArchiveList(call, string.Join("\n", entries));
            }

            bool inspect = args.TryGetProperty(INSPECT_KEY, out var read) && read.GetBoolean();
            var member = archive.Find(args.Required(JsonFields.PATH));
            var handle = catalog.FindMember(member, archive);
            if (handle is null)
            {
                if (catalog.MemberCount >= DocumentCatalog.MAX_OPEN_MEMBERS)
                {
                    return ToolExecution.Failed(call, "The six-member ZIP limit has been reached.");
                }

                if (reader is null)
                {
                    return ToolExecution.Failed(call, "The ZIP member reader is unavailable.");
                }

                var file = await reader.OpenAsync(archive, member, token);
                handle = catalog.RegisterMember(member, file, archive);
            }

            return ToolExecution.FromArchiveMember(call, handle, catalog.ResolveFile(handle), inspect);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or FormatException or ArgumentException
            or InvalidOperationException or JsonException or KeyNotFoundException or NotSupportedException)
        {
            return ToolExecution.Failed(call, ex.Message);
        }
    }

    private const string INSPECT_KEY = "inspect";
}
