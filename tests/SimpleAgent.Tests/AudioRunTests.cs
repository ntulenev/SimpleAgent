using System.Net;
using System.Text;
using NAudio.Wave;
using SimpleAgent.Hosting;
using SimpleAgent.Models.Documents;
using SimpleAgent.Tools;
using Xunit;

namespace SimpleAgent.Tests;

public sealed partial class RunTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OnlyOneAudioRequestIsSentPerTaskEvenAfterAFailureAsync(bool success)
    {
        const string transcript = "Seven boxes at twelve euros and fifty cents each.";
        string first = Complete("audio", Call("bad", "transcribe_audio", """{"path":"other.mp3"}"""),
            Call("first", "transcribe_audio", "{}"), Call("repeat", "transcribe_audio", "{}"));
        string second = Complete("calculate", Call("again", "transcribe_audio", "{}"),
            Call("multiply", "calculator", """{"operation":"multiply","left":7,"right":12.5}"""));
        string answer = Complete("answer", Message("EUR 87.50"));
        var responses = new ScriptedHandler(first, second, answer, first, second, answer);
        var audio = new AudioHandler(responses, success ? HttpStatusCode.OK : HttpStatusCode.TooManyRequests,
            success ? """{"text":"Seven boxes at twelve euros and fifty cents each."}""" : "private provider detail");
        using var session = new Session(audio);
        string file = Path.Combine(AppContext.BaseDirectory, "audio", "order-note.mp3");
        var command = Command.Parse(["ask", "What did the order cost?", "--file", file, "--no-web"]);
        for (int task = 0; task < 2; task++)
        {
            await session.ConsoleSession.RunAsync(command, default);
            Assert.Equal(task + 1, audio.Uploads);
            var initial = responses.Requests[task * 3];
            Assert.Equal(["calculator", "transcribe_audio", "unit_convert", "date_math"], initial.GetProperty("tools").EnumerateArray()
                .Select(tool => tool.GetProperty("name").GetString()));
            Assert.Equal(command.Question, initial.GetProperty("input").GetString());
            var results = responses.Requests[task * 3 + 1].GetProperty("input");
            Assert.Contains("empty arguments", results[0].GetProperty("output").GetString());
            Assert.Equal("first", results[1].GetProperty("call_id").GetString());
            Assert.Contains(success ? transcript : "HTTP 429", results[1].GetProperty("output").GetString());
            Assert.Contains("already been used", results[2].GetProperty("output").GetString());
            var later = responses.Requests[task * 3 + 2].GetProperty("input");
            Assert.Contains("already been used", later[0].GetProperty("output").GetString());
            Assert.Equal("87.5", later[1].GetProperty("output").GetString());
        }

        string trace = session.Output.ToString();
        Assert.Contains("attempt 1/1", trace);
        Assert.Contains("7 × 12.5 = 87.5", trace);
        Assert.Contains("Responses tokens", trace);
        Assert.DoesNotContain("private provider detail", trace);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OverlongNotesAreRejectedBeforeAnyHttpRequestAsync(bool compressed)
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            string path = Path.Combine(dir.FullName, compressed ? "long.mp3" : "long.wav");
            if (compressed)
            {
                byte[] sample = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "audio", "order-note.mp3"));
                await File.WriteAllBytesAsync(path, Enumerable.Repeat(sample, 6).SelectMany(part => part).ToArray());
            }
            else
            {
                WriteWave(path, 30 * 8000 + 1, 2);
            }

            var http = new ScriptedHandler();
            using var session = new Session(http);
            var error = await Assert.ThrowsAsync<InvalidDataException>(() =>
                session.ConsoleSession.RunAsync(Command.Parse(["ask", "Transcribe.", "--file", path]), default));
            Assert.Contains("30 seconds", error.Message);
            Assert.Empty(http.Requests);
        }
        finally
        {
            dir.Delete(true);
        }
    }

    [Fact]
    public async Task ExactlyThirtySecondsOfStereoAudioIsAcceptedAndMixedToMonoAsync()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            string path = Path.Combine(dir.FullName, "boundary.WAV");
            WriteWave(path, 30 * 8000, 2);
            var file = await AttachmentReader.LoadAsync(path, default);
            Assert.False(file.HasText);
            Assert.Equal(TimeSpan.FromSeconds(30), file.Audio!.Duration);
            using var pcm = file.Audio.OpenPcm();
            Assert.Equal(30 * 8000 * 2, pcm.Length);
            Assert.False(pcm.CanWrite);
        }
        finally
        {
            dir.Delete(true);
        }
    }

    [Theory]
    [InlineData("invalid JSON")]
    [InlineData("{}")]
    [InlineData("{\"text\":\" \"}")]
    public async Task InvalidProviderRepliesReturnCorrelatedErrorsWithoutRetryAsync(string responseBody)
    {
        var responses = new ScriptedHandler(Complete("request", Call("a", "transcribe_audio", "{}"),
            Call("b", "transcribe_audio", "{}")), Complete("answer", Message("Unable to transcribe.")));
        var audio = new AudioHandler(responses, HttpStatusCode.OK, responseBody);
        using var session = new Session(audio);
        string file = Path.Combine(AppContext.BaseDirectory, "audio", "order-note.mp3");
        await session.ConsoleSession.RunAsync(Command.Parse(["ask", "What was said?", "--file", file]), default);
        Assert.Equal(1, audio.Uploads);
        var results = responses.Requests[1].GetProperty("input");
        Assert.Equal("a", results[0].GetProperty("call_id").GetString());
        Assert.StartsWith("Tool error:", results[0].GetProperty("output").GetString());
        Assert.Contains("already been used", results[1].GetProperty("output").GetString());
    }

    [Theory]
    [InlineData("note.wav", 0)]
    [InlineData("note.wav", 64)]
    [InlineData("note.mp3", 64)]
    [InlineData("note.mp3", 12582913)]
    public async Task UnreadableAudioFailsBeforeAnyHttpRequestAsync(string name, int bytes)
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            string path = Path.Combine(dir.FullName, name);
            using (var file = File.Create(path))
            {
                file.SetLength(bytes);
            }

            var http = new ScriptedHandler();
            using var session = new Session(http);
            await Assert.ThrowsAsync<InvalidDataException>(() =>
                session.ConsoleSession.RunAsync(Command.Parse(["ask", "Transcribe.", "--file", path]), default));
            Assert.Empty(http.Requests);
        }
        finally
        {
            dir.Delete(true);
        }
    }

    [Fact]
    public void VoiceNoteSnapshotsOnlyCompleteFramesWithinTheLimit()
    {
        byte[] source = [123, 0];
        var note = new VoiceNote(8000, source);
        source[0] = 0;
        using var stream = note.OpenPcm();
        Assert.Equal(123, stream.ReadByte());
        Assert.Throws<InvalidDataException>(() => new VoiceNote(1, source));
        Assert.Throws<InvalidDataException>(() => new VoiceNote(96000, source));
        Assert.Throws<InvalidDataException>(() => new VoiceNote(8000, []));
        Assert.Throws<InvalidDataException>(() => new VoiceNote(8000, [0]));
        Assert.Throws<InvalidDataException>(() => new VoiceNote(8000, new byte[(30 * 8000 + 1) * 2]));
    }

    private static void WriteWave(string path, int frames, int channels)
    {
        using var writer = new WaveFileWriter(path, new WaveFormat(8000, 16, channels));
        writer.Write(new byte[frames * channels * sizeof(short)]);
    }

    private sealed class AudioHandler : DelegatingHandler
    {
        internal AudioHandler(HttpMessageHandler responses, HttpStatusCode status, string body) : base(responses)
        {
            _status = status;
            _body = body;
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            if (request.RequestUri!.AbsolutePath == "/v1/responses")
            {
                return await base.SendAsync(request, token);
            }

            Assert.Equal("https://api.openai.com/v1/audio/transcriptions", request.RequestUri.AbsoluteUri);
            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.Equal("Bearer", request.Headers.Authorization!.Scheme);
            var form = Assert.IsType<MultipartFormDataContent>(request.Content);
            Assert.Equal(2, form.Count());
            var file = form.Single(part => part.Headers.ContentDisposition!.FileName is not null);
            var model = form.Single(part => part.Headers.ContentDisposition!.Name!.Trim('"') == "model");
            Assert.Equal("gpt-transcribe", await model.ReadAsStringAsync(token));
            Assert.Equal("audio/wav", file.Headers.ContentType!.MediaType);
            Assert.Equal("voice-note.wav", file.Headers.ContentDisposition!.FileName!.Trim('"'));
            using var stream = new MemoryStream(await file.ReadAsByteArrayAsync(token));
            using var wave = new WaveFileReader(stream);
            Assert.Equal(1, wave.WaveFormat.Channels);
            Assert.InRange(wave.TotalTime.TotalSeconds, 6, 8);
            Uploads++;
            return new HttpResponseMessage(_status)
            {
                Content = new StringContent(_body, Encoding.UTF8, "application/json")
            };
        }

        internal int Uploads { get; private set; }
        private readonly HttpStatusCode _status;
        private readonly string _body;
    }
}
