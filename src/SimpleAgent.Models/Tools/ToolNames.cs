namespace SimpleAgent.Models.Tools;

/// <summary>Identifies the tools advertised for an agent task.</summary>
public static class ToolNames
{
    /// <summary>The provider's hosted search tool.</summary>
    public const string WEB = "web_search";
    /// <summary>The local decimal calculator.</summary>
    public const string CALCULATOR = "calculator";
    /// <summary>Supplies a reduced image for visual inspection.</summary>
    public const string INSPECT_IMAGE = "inspect_image";
    /// <summary>Lists worksheet names and dimensions.</summary>
    public const string TABLE_LIST = "table_list";
    /// <summary>Reads a bounded A1 range.</summary>
    public const string TABLE_READ = "table_read";
    /// <summary>Aggregates filtered rows on one worksheet.</summary>
    public const string TABLE_QUERY = "table_query";
    /// <summary>The local attachment reader.</summary>
    public const string READ_FILE = "read_file";
}
