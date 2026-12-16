using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace AutonomousPilot;

/// <summary>Protects a recorded pilot round against duplicate execution after process interruption.</summary>
internal static class RoundJournal
{
    internal static FileStream Open(string root, bool resume, string suite, string[] modes, Case[] cases)
    {
        string path = Path.Combine(root, JOURNAL);
        var lease = File.Open(path, resume ? FileMode.Open : FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
        try
        {
            var identity = JsonSerializer.SerializeToUtf8Bytes(new
            {
                suite,
                modes,
                build = typeof(RoundJournal).Module.ModuleVersionId,
                agent = typeof(SimpleAgent.Hosting.AgentHost).Module.ModuleVersionId,
                manifest = Hash(Path.Combine(root, "round.json")),
                files = cases.Select(sample => new
                {
                    sample.Id,
                    west = Hash(Path.Combine(root, sample.Id, sample.WestName)),
                    east = Hash(Path.Combine(root, sample.Id, sample.EastName))
                })
            });
            if (resume)
            {
                byte[] saved = new byte[identity.Length];
                lease.ReadExactly(saved);
                if (lease.Length != identity.Length || !saved.SequenceEqual(identity))
                {
                    throw new InvalidDataException("Restore the original pilot build, suite and inputs.");
                }
            }
            else
            {
                lease.Write(identity);
                lease.Flush(flushToDisk: true);
            }
            return lease;
        }
        catch
        {
            lease.Dispose();
            throw;
        }
    }

    internal static string? Restore(string store, string id, string mode)
    {
        if (!Directory.Exists(store))
        {
            return null;
        }
        string path = Path.Combine(store, SCORE);
        if (!File.Exists(path))
        {
            // The process could have sent a POST just before it stopped. Never resend this slot.
            return JsonSerializer.Serialize(new
            {
                Id = id,
                Mode = mode,
                Status = "Interrupted",
                MissingUsage = true,
                Calls = (int?)null,
                Correct = false,
                Located = false,
                CalculatorVerified = (bool?)null
            });
        }
        string row = File.ReadAllText(path);
        using var json = JsonDocument.Parse(row);
        if (json.RootElement.GetProperty("Id").GetString() != id
            || json.RootElement.GetProperty("Mode").GetString() != mode)
        {
            throw new InvalidDataException("Saved attempt belongs to a different case or strategy.");
        }
        return row;
    }

    internal static void Save(string store, string row)
    {
        string path = Path.Combine(store, SCORE);
        string temporary = path + ".tmp";
        using (var stream = File.Open(temporary, FileMode.CreateNew))
        {
            stream.Write(Encoding.UTF8.GetBytes(row));
            stream.Flush(flushToDisk: true);
        }
        File.Move(temporary, path);
    }

    private static string Hash(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));

    private const string JOURNAL = "record.lock";
    private const string SCORE = "score.json";
}
