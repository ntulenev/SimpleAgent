using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using SimpleAgent.Abstractions;
using SimpleAgent.Hosting;
using SimpleAgent.Tools;
using Xunit;

namespace SimpleAgent.Tests;

[Trait("Category", "Documents")]
public sealed class FormatSelectionTests(ReaderFixture readers) : IClassFixture<ReaderFixture>
{
    [Fact]
    public async Task SuppliedHandlersPrecedeBuiltInsWithoutChangingTheStandaloneDispatcherAsync()
    {
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { DisableDefaults = true });
        AgentHost.Register(builder, true, false, null, () => throw new InvalidOperationException());
        builder.Services.AddSingleton<IAttachmentFormat>(new TextFormat());
        using var host = builder.Build();
        var loader = host.Services.GetRequiredService<IAttachmentLoader>();
        using var content = new MemoryStream("plain text"u8.ToArray());
        var file = await loader.ReadAsync(content, "example.zip", true, default);
        Assert.Equal("example.zip", file.Name);
        content.Position = 0;
        var decoder = host.Services.GetRequiredService<IDownloadDecoder>();
        Assert.Equal("example.pdf", (await decoder.DecodeAsync(content, "example.pdf", default)).Name);
        content.Position = 0;
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            AttachmentLoaderFactory.Default.ReadAsync(content, "example.zip", true, default));
    }

    [Fact]
    public void FirstRecognizedFormatWinsBeforeTheTextFallback()
    {
        IAttachmentFormat pdf = new PdfReader();
        using var services = new ServiceCollection()
            .AddSingleton<IAttachmentFormat>(new TextFormat())
            .BuildServiceProvider();
        var text = services.GetRequiredService<IAttachmentFormat>();
        IAttachmentFormat[] formats = [new ImageReader(), pdf, text];
        Assert.Same(pdf, AttachmentReader.Select(formats, ".pdf"));
        Assert.Same(text, AttachmentReader.Select(formats, ".log"));
    }

    [Fact]
    public async Task BrokenRecognizedDocumentsCannotFallBackToTextAsync()
    {
        using var content = new MemoryStream("plain text"u8.ToArray());
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            AttachmentReader.ReadAsync(content, "bad.PDF", true, default));
    }

    [Fact]
    public void DownloadLimitsRequireAFileName()
    {
        var decoder = readers.Downloads;
        Assert.Equal("name", Assert.Throws<ArgumentNullException>(() => decoder.Limit(null!)).ParamName);
        Assert.True(decoder.Limit("valid.pdf") > 0);
    }

    [Theory]
    [InlineData("local.zip")]
    [InlineData("private.docx")]
    [InlineData("unknown.txt")]
    public void DownloadPolicyRejectsLocalOnlyFormats(string name) =>
        Assert.Throws<InvalidDataException>(() => readers.Downloads.Limit(name));
}
