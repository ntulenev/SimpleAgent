namespace SimpleAgent.Skills;

/// <summary>Reads a bounded local manifest and validates the selected directory before framework discovery.</summary>
internal static class LocalSkillManifest
{
    internal static string Read(string directory)
    {
        Validate(directory);
        using var stream = File.OpenRead(Path.Combine(directory, MANIFEST));
        using var reader = new StreamReader(stream, new System.Text.UTF8Encoding(false, true));
        var buffer = new char[MAX_BYTES + 1];
        int length = reader.ReadBlock(buffer, 0, buffer.Length);
        if (length is 0 or > MAX_BYTES)
        {
            throw new ArgumentException("Choose a nonempty skill of up to 16 KiB.");
        }
        return new string(buffer, 0, length);
    }

    internal static DirectoryInfo Validate(string directory)
    {
        var root = new DirectoryInfo(directory);
        var file = new FileInfo(Path.Combine(directory, MANIFEST));
        if (!root.Exists || !file.Exists || root.Attributes.HasFlag(FileAttributes.ReparsePoint)
            || file.Attributes.HasFlag(FileAttributes.ReparsePoint) || file.Length is 0 or > MAX_BYTES)
        {
            throw new ArgumentException("Choose a local skill directory with a regular SKILL.md of up to 16 KiB.");
        }
        return root;
    }

    internal const int MAX_BYTES = 16 * 1024;
    private const string MANIFEST = "SKILL.md";
}
