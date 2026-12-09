using Microsoft.Extensions.Configuration.Memory;
using Microsoft.Extensions.DependencyInjection;
using SimpleAgent.Abstractions;
using SimpleAgent.Hosting;
using SimpleAgent.Storage;
using SimpleAgent.Terminal;
using Xunit;

namespace SimpleAgent.Tests;

public sealed class TraceRecordingTests
{
    [Fact]
    public async Task ReplayStartsWithNoKeyModelOrToolsAndValidatesBeforeRenderingAsync()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            string file = Path.Combine(directory.FullName, "recording.jsonl");
            var recording = new TraceRecording(new OutputFile(file, ".jsonl"));
            recording.Append(new TraceEntry(TraceKind.Start, 0, "fixture model", "Question?"));
            recording.Append(new TraceEntry(TraceKind.Answer, 30, "", "Answer."));
            Assert.False(File.Exists(file));
            recording.Append(new TraceEntry(TraceKind.Completed, 31, "", "1 model turn"));
            var settings = new MemoryConfigurationSource
            {
                InitialData = new Dictionary<string, string?> { ["SimpleAgent:MaxTurns"] = "invalid-live-setting" }
            };
            int code = await Program.RunAsync(["replay", file, "--plain"], command =>
            {
                var host = Composition.Build(command, settings);
                Assert.Null(host.Services.GetService<HttpClient>());
                Assert.Null(host.Services.GetService<IModelClient>());
                Assert.Null(host.Services.GetService<ILocalTools>());
                return host;
            });
            Assert.Equal(0, code);

            var rows = File.ReadAllLines(file);
            foreach (string[] invalid in new[] { rows[..^1], rows.Append(rows[^1]).ToArray(),
                new[] { rows[0], rows[2], rows[3] }, new[] { rows[0].Replace("1", "99"), rows[1], rows[2], rows[3] },
                new[] { rows[0], rows[1], rows[2], rows[3].Replace("31", "20") } })
            {
                File.WriteAllLines(file, invalid);
                Assert.Throws<InvalidDataException>(() => TraceRecording.Read(file));
            }

            File.WriteAllText(file, "{}");
            Assert.Equal(1, await Program.RunAsync(["replay", file], command => Composition.Build(command, settings)));
        }
        finally
        {
            directory.Delete(true);
        }
    }

    [Theory]
    [InlineData("replay")]
    [InlineData("replay", "--plain")]
    [InlineData("replay", "a", "b")]
    [InlineData("replay", "a", "--record", "copy.jsonl")]
    [InlineData("demo", "--record", "demo.jsonl")]
    [InlineData("ask", "test", "--record", "log.md")]
    public void InvalidRecordingOptionsAreRejected(params string[] args) =>
        Assert.Throws<ArgumentException>(() => Command.Parse(args));
}
