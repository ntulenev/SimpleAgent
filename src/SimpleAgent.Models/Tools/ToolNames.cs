namespace SimpleAgent.Models.Tools;

/// <summary>Identifies the tools advertised for an agent task.</summary>
public static class ToolNames
{
    /// <summary>Searches the approved local index for this chat.</summary>
    public const string LIBRARY_SEARCH = "library_search";
    /// <summary>Opens a verified passage and its immediate neighbors.</summary>
    public const string LIBRARY_READ = "library_read";
    /// <summary>Searches other documents for a phrase seen in a retrieved excerpt.</summary>
    public const string LIBRARY_FOLLOW = "library_follow";
    /// <summary>Checks a verbatim quote against retrieved evidence.</summary>
    public const string LIBRARY_VERIFY = "library_verify";
    /// <summary>Selects the current file from a multi-attachment message.</summary>
    public const string SELECT_ATTACHMENT = "select_attachment";
    /// <summary>Asks the user to resolve ambiguity in the current task.</summary>
    public const string ASK_USER = "ask_user";
    /// <summary>Lists the files indexed in the selected ZIP.</summary>
    public const string ARCHIVE_LIST = "archive_list";
    /// <summary>Opens one selected archive member and returns a reader handle.</summary>
    public const string ARCHIVE_OPEN = "archive_open";
    /// <summary>Searches Wikidata items and follows one relation from a selected item.</summary>
    public const string ENTITY_LOOKUP = "entity_lookup";
    /// <summary>Follows two item-valued properties from one selected Wikidata item.</summary>
    public const string ENTITY_PATH = "entity_path";
    /// <summary>The provider's hosted search tool.</summary>
    public const string WEB = "web_search";
    /// <summary>Reads evidence after changing visible controls on a web page.</summary>
    public const string INTERACT_WEB_PAGE = "interact_web_page";
    /// <summary>Reads an HTML passage from a verified historical capture.</summary>
    public const string READ_ARCHIVED_PAGE = "read_archived_page";
    /// <summary>Finds text and links on a public HTML page.</summary>
    public const string READ_WEB_PAGE = "read_web_page";
    /// <summary>Opens a public PDF or spreadsheet by HTTPS URL.</summary>
    public const string OPEN_DOCUMENT = "open_document";
    /// <summary>The local literal search across opened text and PDF documents.</summary>
    public const string EVIDENCE_FIND = "evidence_find";
    /// <summary>The local measurement unit converter.</summary>
    public const string UNIT_CONVERT = "unit_convert";
    /// <summary>The local time-zone conversion and elapsed-time tool.</summary>
    public const string DATE_MATH = "date_math";
    /// <summary>The local decimal calculator.</summary>
    public const string CALCULATOR = "calculator";
    /// <summary>Transcribes the selected voice note with OpenAI.</summary>
    public const string TRANSCRIBE_AUDIO = "transcribe_audio";
    /// <summary>Recognizes printed text from one scan page or screenshot region.</summary>
    public const string OCR_READ = "ocr_read";
    /// <summary>Supplies a reduced image for visual inspection.</summary>
    public const string INSPECT_IMAGE = "inspect_image";
    /// <summary>Finds a paragraph or table row in a Word attachment.</summary>
    public const string DOCX_FIND = "docx_find";
    /// <summary>Searches the selected PDF for a phrase.</summary>
    public const string PDF_SEARCH = "pdf_search";
    /// <summary>Reads a bounded excerpt from a numbered PDF page.</summary>
    public const string PDF_READ_PAGE = "pdf_read_page";
    /// <summary>Lists queryable JSON array paths, record counts and field names.</summary>
    public const string JSON_LIST = "json_list";
    /// <summary>Lists worksheet names, dimensions and physical first-row headers.</summary>
    public const string TABLE_LIST = "table_list";
    /// <summary>Reads a bounded A1 range.</summary>
    public const string TABLE_READ = "table_read";
    /// <summary>Aggregates filtered rows on one worksheet.</summary>
    public const string TABLE_QUERY = "table_query";
    /// <summary>Matches keys across two table ranges and ranks changes in a numeric column.</summary>
    public const string TABLE_COMPARE = "table_compare";
    /// <summary>Joins rows by key for inspection and grouped aggregation.</summary>
    public const string TABLE_JOIN = "table_join";
    /// <summary>Executes bounded read-only SQL over opened worksheets.</summary>
    public const string DATA_QUERY = "data_query";
    /// <summary>Publishes the requested Markdown report.</summary>
    public const string WRITE_REPORT = "write_report";
    /// <summary>The local attachment reader.</summary>
    public const string READ_FILE = "read_file";
}
