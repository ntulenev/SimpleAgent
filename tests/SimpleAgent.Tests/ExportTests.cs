using SimpleAgent.Hosting;
using SimpleAgent.Storage;
using SimpleAgent.Tools;
using Xunit;

namespace SimpleAgent.Tests;

public sealed class ExportTests
{
    [Fact]
    public void PublicationPreservesExistingFilesAndCleansUpPartialWrites()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            string path = Path.Combine(directory.FullName, "report.md");
            var output = new OutputFile(path, ".md");
            var writer = new MarkdownReportWriter(output);
            Assert.Throws<InvalidDataException>(() => writer.Write(" "));
            Assert.Throws<InvalidDataException>(() => writer.Write(new string('€', 12000)));
            Assert.Throws<IOException>(() => output.Write(stream =>
            {
                stream.WriteByte(42);
                throw new IOException("fixture");
            }));
            Assert.Empty(directory.GetFiles());
            File.WriteAllText(path, "Earlier report");
            Assert.Throws<InvalidDataException>(() => writer.Write("New report"));
            Assert.Equal("Earlier report", File.ReadAllText(path));
            Assert.Single(directory.GetFiles());
        }
        finally
        {
            directory.Delete(true);
        }
    }

    [Theory]
    [InlineData("ask", "task", "--out")]
    [InlineData("ask", "task", "--out", "report.txt")]
    [InlineData("demo", "--out", "report.md")]
    public void RejectsInvalidExportFlags(params string[] args) =>
        Assert.Throws<ArgumentException>(() => Command.Parse(args));
}
