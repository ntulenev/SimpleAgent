using NAudio.Wave;
using NLayer;
using SimpleAgent.Models.Documents;

namespace SimpleAgent.Tools;

/// <summary>Decodes a selected WAV or MP3 locally and bounds the actual audio frames before upload.</summary>
internal static class AudioReader
{
    internal static Attachment Load(FileStream file, string name, bool mp3, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (file.Length is 0 or > MAX_INPUT_BYTES)
        {
            throw new InvalidDataException("Choose a nonempty WAV or MP3 up to 12 MiB.");
        }

        try
        {
            if (mp3)
            {
                using var decoder = new MpegFile(file);
                var note = Decode(decoder.SampleRate, decoder.Channels, decoder.ReadSamples, token);
                return Attachment.FromAudio(name, note);
            }

            using var wave = new WaveFileReader(file);
            var format = wave.WaveFormat;
            if (format.Encoding != WaveFormatEncoding.Pcm || format.BitsPerSample is not (8 or 16 or 24 or 32)
                || format.BlockAlign != format.Channels * format.BitsPerSample / BITS_PER_BYTE
                || format.BlockAlign <= 0 || wave.Length % format.BlockAlign != 0)
            {
                throw new InvalidDataException("Choose a PCM WAV with complete 8, 16, 24 or 32-bit sample frames.");
            }

            if (wave.Length / format.BlockAlign > (long)VoiceNote.MAX_SECONDS * format.SampleRate)
            {
                throw new InvalidDataException(VoiceNote.DURATION_ERROR);
            }

            var provider = wave.ToSampleProvider();
            return Attachment.FromAudio(name, Decode(format.SampleRate, format.Channels, provider.Read, token));
        }
        catch (Exception ex) when (ex is FormatException or InvalidOperationException or EndOfStreamException
            or ArgumentException or NotSupportedException)
        {
            throw new InvalidDataException("Unable to decode the voice note. Choose a valid PCM WAV or MP3.", ex);
        }
    }

    private static VoiceNote Decode(int rate, int channels, Func<Span<float>, int> read, CancellationToken token)
    {
        VoiceNote.ValidateSampleRate(rate);
        if (channels is not (MONO or STEREO))
        {
            throw new InvalidDataException("Choose a mono or stereo voice note.");
        }

        float[] buffer = new float[FRAMES_PER_BLOCK * channels];
        using var pcm = new MemoryStream();
        using var writer = new BinaryWriter(pcm);
        int frames = 0;
        while (true)
        {
            token.ThrowIfCancellationRequested();
            int count = read(buffer);
            if (count == 0)
            {
                break;
            }

            if (count % channels != 0)
            {
                throw new InvalidDataException("The voice note ends in a partial audio frame.");
            }

            frames += count / channels;
            if (frames > rate * VoiceNote.MAX_SECONDS)
            {
                throw new InvalidDataException(VoiceNote.DURATION_ERROR);
            }

            for (int i = 0; i < count; i += channels)
            {
                float mono = channels == MONO ? buffer[i] : (buffer[i] + buffer[i + 1]) / STEREO;
                int sample = (int)MathF.Round(mono * PCM_SCALE);
                writer.Write((short)Math.Clamp(sample, short.MinValue, short.MaxValue));
            }
        }

        return new VoiceNote(rate, pcm.GetBuffer().AsSpan(0, (int)pcm.Length));
    }

    private const int MONO = 1;
    private const int STEREO = 2;
    private const int PCM_SCALE = -short.MinValue;
    private const int BITS_PER_BYTE = 8;
    private const int FRAMES_PER_BLOCK = 4096;
    private const int MAX_INPUT_BYTES = 12 * 1024 * 1024;
}
