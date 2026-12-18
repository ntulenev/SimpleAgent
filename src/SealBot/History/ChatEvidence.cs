using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using SimpleAgent.Models.Documents;

namespace SealBot;

/// <summary>Stores an optional, display-only snapshot independently of chat replay and attachment storage.</summary>
/// <param name="Passages">Original excerpts in reference order.</param>
/// <param name="Report">Activity and attribution shown under the answer.</param>
internal sealed record ChatEvidence(ImmutableArray<KnowledgePassage> Passages, LibraryReport Report)
{
    internal static void Save(SqliteCommand command, long id, ChatEvidence evidence)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(evidence);
        string payload = JsonSerializer.Serialize(evidence);
        command.Parameters.Clear();
        command.CommandText = "INSERT INTO evidence(turn,payload,checksum) VALUES($turn,$data,$hash)";
        command.Parameters.AddWithValue("$turn", id);
        command.Parameters.AddWithValue("$data", payload);
        command.Parameters.AddWithValue("$hash", Digest(payload));
        command.ExecuteNonQuery();
    }

    internal static ChatEvidence? Read(object data, object checksum)
    {
        if (data is not string payload || checksum is not string expected || Digest(payload) != expected)
        {
            return null;
        }
        try
        {
            var value = JsonSerializer.Deserialize<ChatEvidence>(payload);
            if (value is null || value.Passages.IsDefault || value.Report is not { } report
                || report.Labels.IsDefault || report.Citations.IsDefault || report.Steps.IsDefault
                || report.Versions.IsDefault || report.Versions.Any(item => item?.Key is null || item.Digest is null)
                || !report.Versions.IsEmpty && report.Versions.Length != value.Passages.Length
                || report.Parents.IsDefault || !report.Parents.IsEmpty && report.Parents.Length != value.Passages.Length
                || report.Labels.Length != value.Passages.Length
                || value.Passages.Any(item => item?.Text is null || item.Document is null || item.Location is null)
                || report.Citations.Any(item => item?.Verdict is not { Conflicts.IsDefault: false }))
            {
                return null;
            }
            return value;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string Digest(string payload) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(payload)));

    internal const string SCHEMA = """
        CREATE TABLE IF NOT EXISTS evidence(
            turn INTEGER PRIMARY KEY REFERENCES turns(id) ON DELETE CASCADE,
            payload TEXT NOT NULL, checksum TEXT NOT NULL);
        PRAGMA user_version=4;
        """;
}
