namespace SimpleAgent.Tools;

/// <summary>A bounded page resource downloaded through the public HTTPS transport.</summary>
/// <param name="Url">The final address after validated redirects.</param>
/// <param name="ContentType">The response media type and optional encoding.</param>
/// <param name="Bytes">The downloaded body.</param>
/// <param name="ContentPolicy">The original response content security policies, if present.</param>
internal sealed record BrowserResource(Uri Url, string ContentType, byte[] Bytes, string ContentPolicy);
