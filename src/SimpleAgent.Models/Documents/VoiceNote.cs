namespace SimpleAgent.Models.Documents;

/// <summary>An immutable mono PCM recording with a duration derived from its sample frames.</summary>
public sealed class VoiceNote
{
    /// <summary>Snapshots signed, little-endian 16-bit mono samples for one transcription.</summary>
    /// <param name="sampleRate">The number of frames per second.</param>
    /// <param name="pcm">The complete decoded sample frames.</param>
    public VoiceNote(int sampleRate, ReadOnlySpan<byte> pcm)
    {
        ValidateSampleRate(sampleRate);
        if (pcm.Length == 0 || pcm.Length % sizeof(short) != 0)
        {
            throw new InvalidDataException("The voice note must contain complete audio frames.");
        }

        int frames = pcm.Length / sizeof(short);
        if (frames > MAX_SECONDS * sampleRate)
        {
            throw new InvalidDataException(DURATION_ERROR);
        }

        SampleRate = sampleRate;
        Duration = TimeSpan.FromSeconds((double)frames / sampleRate);
        _pcm = pcm.ToArray();
    }

    /// <summary>Validates the sample rate before decoding any frames.</summary>
    /// <param name="sampleRate">The reported number of frames per second.</param>
    public static void ValidateSampleRate(int sampleRate)
    {
        if (sampleRate is < MIN_SAMPLE_RATE or > MAX_SAMPLE_RATE)
        {
            throw new InvalidDataException("Choose audio sampled between 8 and 48 kHz.");
        }
    }

    /// <summary>Opens a read-only view positioned at the first audio frame.</summary>
    public Stream OpenPcm() => new MemoryStream(_pcm, writable: false);

    /// <summary>Gets the number of frames per second.</summary>
    public int SampleRate { get; }
    /// <summary>Gets the duration of the validated samples.</summary>
    public TimeSpan Duration { get; }

    /// <summary>The longest recording accepted for one task.</summary>
    public const int MAX_SECONDS = 30;
    /// <summary>Explains the rejection when decoding exceeds the duration limit.</summary>
    public const string DURATION_ERROR = "Voice notes may be at most 30 seconds. Choose a shorter recording.";
    private const int MIN_SAMPLE_RATE = 8_000;
    private const int MAX_SAMPLE_RATE = 48_000;
    private readonly byte[] _pcm;
}
