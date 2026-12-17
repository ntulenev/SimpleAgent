using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.Extensions.Options;
using NAudio.Wave;
using SimpleAgent.Models.Documents;
using SimpleAgent.Models.Tools;
using SimpleAgent.Models.Turns;

namespace SimpleAgent.OpenAI;

/// <summary>Sends one bounded voice note to the OpenAI file transcription endpoint.</summary>
public sealed class TranscriptionClient : SimpleAgent.Abstractions.ITranscriptionClient
{
    /// <summary>Uses the shared HTTP budget, configured credentials and inspector.</summary>
    /// <param name="http">The same HTTP transport used for model turns.</param>
    /// <param name="options">The validated model, key and timeout.</param>
    /// <param name="trace">The sink for observed transcription events.</param>
    public TranscriptionClient(HttpClient http, IOptions<OpenAiOptions> options, IResponseProgress trace)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(trace);
        _http = http;
        _options = options.Value;
        _trace = trace;
    }

    /// <inheritdoc/>
    public async Task<ToolExecution> TranscribeAsync(FunctionCall call, VoiceNote audio, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(audio);
        ArgumentNullException.ThrowIfNull(call);
        token.ThrowIfCancellationRequested();
        if (_options.ChatEndpoint is not null)
        {
            return ToolExecution.Failed(call, "Transcription is unavailable for this provider.");
        }
        using var request = new HttpRequestMessage(HttpMethod.Post, _endpoint);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _options.ApiKey);
        using var form = new MultipartFormDataContent();
        request.Content = form;
        form.Add(new StringContent(_options.TranscriptionModel), "model");
        using var wave = new MemoryStream();
        using var pcm = new RawSourceWaveStream(audio.OpenPcm(), new WaveFormat(audio.SampleRate, PCM_BITS, MONO));
        WaveFileWriter.WriteWavFileToStream(wave, pcm);
        wave.Position = 0;
        var file = new StreamContent(wave);
        file.Headers.ContentType = new MediaTypeHeaderValue("audio/wav");
        form.Add(file, "file", "voice-note.wav");

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(_options.TimeoutSeconds));
        _trace.Detail("OpenAI transcription",
            $"{_options.TranscriptionModel} · {audio.Duration.TotalSeconds:0.###} s · attempt 1/1");
        try
        {
            using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead,
                deadline.Token);
            if (!response.IsSuccessStatusCode)
            {
                return ToolExecution.Failed(call, $"OpenAI transcription returned HTTP {(int)response.StatusCode}.");
            }

            await response.Content.LoadIntoBufferAsync(MAX_RESPONSE_BYTES, deadline.Token);
            using var json = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(deadline.Token));
            if (json.RootElement.ValueKind != JsonValueKind.Object
                || !json.RootElement.TryGetProperty(TEXT_KEY, out var text) || text.ValueKind != JsonValueKind.String)
            {
                return ToolExecution.Failed(call, "The transcription response contained no text.");
            }

            return ToolExecution.FromTranscript(call, text.GetString()!);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            return ToolExecution.Failed(call, "The transcription timed out.");
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or JsonException or InvalidDataException)
        {
            return ToolExecution.Failed(call, "Unable to obtain a valid transcript from OpenAI.");
        }
    }

    private const int MONO = 1;
    private const int PCM_BITS = sizeof(short) * 8;
    private const int MAX_RESPONSE_BYTES = 64 * 1024;
    private static readonly Uri _endpoint = new("https://api.openai.com/v1/audio/transcriptions");
    private readonly HttpClient _http;
    private readonly OpenAiOptions _options;
    private readonly IResponseProgress _trace;

    private const string TEXT_KEY = "text";
}
