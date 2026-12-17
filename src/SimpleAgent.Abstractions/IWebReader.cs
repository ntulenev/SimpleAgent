using SimpleAgent.Abstractions;

namespace SimpleAgent.Tools;

/// <summary>Shares a single download policy for pages and documents.</summary>
public interface IWebReader : IWebDocumentReader, IWebPageReader { }
