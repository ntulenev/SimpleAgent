using System.Security.Cryptography;
using System.Text;

namespace SealBot;

/// <summary>Identifies a source and its exact bytes without retaining its local path in chat evidence.</summary>
/// <param name="Key">Digest of the original path for comparison within an approved selection.</param>
/// <param name="Digest">SHA-256 of the bytes verified during retrieval.</param>
internal sealed record SourceVersion(string Key, string Digest)
{
    internal static string Identify(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(path)));
    }
}
