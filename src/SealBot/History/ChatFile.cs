using System.Collections.Immutable;
using System.IO;
using System.Security.Cryptography;

namespace SealBot;

/// <summary>Exact input bytes decoded by the attachment loader, without the original path.</summary>
internal sealed class ChatFile
{
    internal ChatFile(string name, byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (!ValidName(name) || bytes.Length > MAX_BYTES)
        {
            throw new InvalidDataException("Invalid attachment name or size.");
        }
        Name = name;
        _bytes = [.. bytes];
        Digest = Convert.ToHexString(SHA256.HashData(_bytes.AsSpan()));
    }

    internal static bool ValidName(string? name) =>
        !string.IsNullOrWhiteSpace(name) && name == Path.GetFileName(name)
        && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 && name is not ("." or "..");

    internal byte[] CopyBytes() => _bytes.ToArray();

    internal string Name { get; }
    internal string Digest { get; }
    internal int Length => _bytes.Length;
    internal const int MAX_BYTES = 32 * 1024 * 1024;
    private readonly ImmutableArray<byte> _bytes;
}
