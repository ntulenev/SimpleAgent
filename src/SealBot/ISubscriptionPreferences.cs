namespace SealBot;

/// <summary>Persists provider selection and model effort independently of subscription state.</summary>
internal interface ISubscriptionPreferences
{
    /// <summary>Gets whether saved model settings could not be read.</summary>
    bool ModelReadFailed { get; }

    /// <summary>Gets the last successfully read or saved model choice.</summary>
    string? Selected { get; }

    /// <summary>Reads the provider preference, or null when no choice has been made.</summary>
    bool? ReadApiMode();

    /// <summary>Atomically stores the explicit provider choice.</summary>
    /// <param name="api">Whether the API provider was selected.</param>
    void SaveApiMode(bool api);

    /// <summary>Returns a supported saved or default effort.</summary>
    /// <param name="id">Selected model.</param>
    /// <param name="supported">Supported efforts.</param>
    /// <param name="standard">Default effort.</param>
    string? Resolve(string id, IReadOnlyList<string> supported, string? standard);

    /// <summary>Persists a model selection and optional effort.</summary>
    /// <param name="id">Selected model.</param>
    /// <param name="level">Selected effort.</param>
    void SaveModel(string id, string? level);
}
