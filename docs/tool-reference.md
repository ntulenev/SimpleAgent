# Built-in tool reference

[README](../Readme.md) · [Getting started](getting-started.md) · [Tool guide](agent-tools.md) · [CLI reference](cli-reference.md)

- [Web search](#web-search)
- [Interactive page reader](#interactive-page-reader)
- [Historical page reader](#historical-page-reader)
- [HTML page reader](#html-page-reader)
- [Archive tools](#archive-tools)
- [Web document reader](#web-document-reader)
- [Calculator](#calculator)
- [Indexed library](#indexed-library)
- [File reader](#file-reader)
- [Word reader](#word-reader)
- [PDF tools](#pdf-tools)
- [Voice notes](#voice-notes)
- [Local OCR](#local-ocr)
- [Image inspection](#image-inspection)
- [Spreadsheet tools](#spreadsheet-tools)
- [Table joins](#table-joins)
- [JSON record arrays](#json-record-arrays)
- [Worksheet SQL](#worksheet-sql)
- [Comparing tables](#comparing-tables)

## Web search

**Web search** runs on OpenAI. Each search-enabled model turn allows up to three hosted calls so the agent can change its query or consult another source. If the provider reports only failed or incomplete searches and returns no answer or local call, the runner retries once when another tool-enabled turn is available. The timeline shows the provider's search events and the retry. The answer preserves inline citations and lists the sources returned by the API. [OpenAI web search](https://developers.openai.com/api/docs/guides/tools-web-search)

## Interactive page reader

**Interactive page reader** opens public HTTPS pages in a fresh browser session for each task. A call can inspect the page or supply an ordered batch of clicks and selections. A successful or failed attempt consumes one of three actions for that page. Reading evidence costs zero actions. Batches that exceed the remaining allowance fail before the first action. Fragment changes and redirect aliases share page state. Query variants of the same final path share its action allowance. The reader retains at most three pages per task and returns up to 2,048 characters of controls, visible passages, matching table rows and link destinations per call.

Chromium runs in an isolated context. The existing public HTTPS client supplies the document and same-origin scripts, stylesheets and read-only fetches. Resource requests are limited to GET, 512 KiB per response, 24 requests and 2 MiB delivered per page. Navigation to other documents, third-party resources, service workers, WebSockets and form submission are blocked. A revealed download goes through the existing document reader with its own limits. The live comparison ran on Windows x64. The browser starts on the first interactive read.

## Historical page reader

**Historical page reader** accepts `read_archived_page(url, from, to, find)`. Both dates use `YYYY-MM-DD` and include the whole UTC day. Use the same date twice for a single day. Supply the original public HTTPS URL and a visible label. The tool queries the Arquivo.pt CDX index first and tries the Internet Archive Wayback index when the first service cannot supply the evidence. It inspects up to eight index rows per service and requires an exact original URL, an in-period timestamp and a successful HTML capture. The raw replay must return HTTP 200 and a matching `Memento-Datetime`. Unavailable evidence returns a tool error. [Arquivo.pt API](https://arquivo.pt/api) · [Wayback CDX API](https://github.com/internetarchive/wayback/blob/master/wayback-cdx-server/README.md)

Historical and static HTML reads share three attempts per task. Each archive lookup has a 20-second deadline across providers, with up to 15 seconds per service. The index is limited to 32 KiB and the HTML body to 512 KiB. Only the matching excerpt (up to 2,048 characters), original address, capture timestamp and replay citation go back to the model. The console records the UTC capture time and evidence as separate lines.

## HTML page reader

**HTML page reader** uses `read_web_page(url, find)` to locate a phrase of up to 120 characters. It parses static HTML locally with AngleSharp. The excerpt includes the section heading and the matching passage, row or link. Simple tables with one top header row retain column labels. Tables with merged cells return the row's cell texts in order. Relative links resolve against the final page URL and any HTML base address. JavaScript and external page resources are not loaded.

The reader shares the public HTTPS address checks, redirect policy and deadline of `open_document`. Each task allows three page-read attempts. An uncompressed HTML response can contain up to 512 KiB, and each read returns up to 2,048 characters of evidence. A workbook linked from the excerpt uses the existing document and spreadsheet limits.

## Archive tools

**Multiple text attachments** use stable document handles in `read_file` when the active
file has a text view. For example, send `{"document":"file1","expected_text":null}`
and `{"document":"file2","expected_text":null}` in the same turn. Both calls keep their own
source names. A batch without explicit handles fails. A single legacy read can still use
the active file. `select_attachment` changes that file for the next turn.

**Archive tools** work with one local ZIP. `archive_list` returns the case-sensitive paths, declared sizes and supported types. `archive_open` opens a selected TXT, Markdown, JSON, text PDF, CSV or XLSX in memory. With `inspect=true`, the tool also sends the complete selected TXT, Markdown, JSON or CSV to the model if the decoded text fits in 512 UTF-16 code units. Larger members and other formats return only a receipt. On the next turn, pass its handle (such as `zip1`) to `read_file`, `json_list`, the PDF tools or the table tools. Opening the same member again reuses the handle. The archive can contain up to 32 entries and 8 MiB of expanded data. A task may open six distinct files. Each member also keeps its file type's existing reader limits. Nested archives and encrypted inputs are unsupported.

When there are more unopened files than available slots, the agent requests one function call at a time while the remaining turns exceed the number of free slots plus two. This leaves room for processing and the answer. As the budget tightens, the model can batch independent calls again.

## Web document reader

**Web document reader** fetches public HTTPS PDFs, UTF-8 CSVs and XLSX workbooks in the console process. A direct link ending in `.pdf`, `.csv` or `.xlsx` selects `open_document` on the first turn. The model can also open a document link it finds during research. A download endpoint can identify its format through its media type or suggested filename. The tool returns the final URL, a handle such as `web1` and the page or sheet count. Subsequent PDF and table calls select a handle. The original `--file` attachment is available as `local` when both sources are present.

Downloads use a separate HTTP client with no API credentials, cookies or proxy. The client checks every redirect, resolves the host to public addresses and connects to one of the checked addresses. Each download has a 20-second deadline and a four-redirect limit. A task keeps up to three distinct parsed documents in memory. Reopening a cached URL reuses its snapshot. The PDF limit is 2 MiB and the CSV/XLSX limit is 4 MiB, including for streamed responses of unknown length. All PDF excerpts share the task's 4,096-character allowance. Workbook expansion, cell, range and result limits apply to downloaded sheets. The API receives excerpts and tool results. The GAIA request counter counts calls to OpenAI, including subsequent model turns.

## Calculator

**Calculator** takes an operation (`add`, `subtract`, `multiply`, `divide`) and two .NET decimal operands. Invalid input, overflow and division by zero return a tool error that the model can correct on a subsequent turn.

## Indexed library

Available only in SealBot with an [indexed library](library.md#agentic-retrieval). The four tools
use file-read permissions. Every reference belongs to the current question. Each string must be
nonempty, single-line and at most 256 characters after trimming.

| Tool | Example arguments | Result |
| --- | --- | --- |
| `library_search` | `{"query":"refund"}` | Ranked excerpts with local identifiers |
| `library_read` | `{"reference":"L1"}` | The selected chunk and its neighbors |
| `library_follow` | `{"reference":"L1","query":"exceptions.md"}` | Other files matching a quoted phrase or name |
| `library_verify` | `{"reference":"L2","quote":"Rail cap: 70 EUR"}` | Text match status and possible conflicts |

## File reader

**File reader** snapshots the user-selected file before the first turn and advertises its basename. The function takes no path argument. Calling it sends the full validated text back to the model. The trace shows up to 180 characters of each argument or result preview. Small UTF-8 CSV files also retain this raw text view.

## Word reader

**Word reader** parses the main body of a local `.docx` before the first model request. `docx_find(query, occurrence)` searches paragraphs, table rows and their nearest preceding heading. It matches literal text without case or whitespace differences. Occurrences start at 1. Each result includes the match count and a paragraph number or table and row numbers. In a regular table the first row supplies column labels if they are nonempty and unique. Merged or irregular rows return their cell values in order. The reader uses saved text and field results. Headers, footers, footnotes, embedded images and legacy `.doc` files are outside its scope. [Open XML SDK](https://github.com/dotnet/Open-XML-SDK)

The package limits are 2 MiB on disk, 16 MiB expanded, 512 ZIP entries and 4,194,304 XML characters per parsed part. The local index allows up to 4,096 passages and 200,000 characters including headings and locations. A query supports up to 120 characters. The API receives at most 1,200 characters per lookup and 4,096 characters of DOCX results across the task.

## PDF tools

**PDF tools** extract selectable text locally with PdfPig. Inputs are limited to 2 MiB, 32 physical pages and 200,000 extracted characters. The local parser rejects encrypted documents. Local scans can use OCR. PDFs opened by HTTPS still require selectable text. Search is case-insensitive and treats consecutive whitespace as one space. It returns up to three matching pages, with at most 180 characters of context each. Page reads return up to 1,200 characters and a continuation offset for longer pages. Page numbers start at 1 and offsets start at 0. Across a task the combined PDF results, including headers, can contain up to 4,096 characters. The API receives the requested excerpts. The PDF bytes and embedded images stay on the machine. [PdfPig text extraction](https://github.com/UglyToad/PdfPig#reading-text-from-a-pdf)

## Voice notes

**Voice notes** support MP3 and integer PCM WAV, mono or stereo, sampled at 8–48 kHz. The reader decodes locally, measures the sample frames and rejects audio over 30 seconds before contacting OpenAI. Exactly 30 seconds is accepted. When the model calls `transcribe_audio`, the tool uploads only the decoded audio as a mono WAV to `/v1/audio/transcriptions`. Only the transcript is returned to the reasoning model. Once an upload is attempted, every later transcription call in that task returns a tool error, including after a timeout or provider failure. A new task has its own allowance. Trace recordings include the displayed transcript preview. [OpenAI file transcription](https://developers.openai.com/api/docs/guides/speech-to-text)

## Local OCR

**Local OCR** reads one physical PDF page or an original-resolution PNG or JPEG with Tesseract. Use page 1 for an image. An optional crop takes integer percentages measured from the top left of the upright picture (`left`, `top`, `width`, `height`). PDFium renders only the selected page at up to 2,000 pixels per side. The existing PDF and image input limits apply. Each task allows two recognition attempts and each result includes up to 12 lines and 1,200 characters of recognized text, plus its source header. A clipped excerpt is labeled in the trace. The OCR call sends only that text to the model. The separate `inspect_image` tool can still supply one preview when selected.

NuGet restore supplies the English language data and native OCR packages. The release was exercised on Windows x64 with the Visual C++ runtime. For Linux and macOS, install the matching native dependencies described by the wrapper before running OCR. [TesseractOCR runtime setup](https://github.com/Sicos1977/TesseractOCR/blob/cda2ff66d7f1df87f7dfd391cbc6a131dc603447/README.md#linux-native-libraries) · [English language data](https://www.nuget.org/packages/Tesseract.Data.English/4.0.0)

## Image inspection

**Image inspection** validates PNG and JPEG locally before the first API call. The input limits are 2 MiB, 4 million pixels and 4,096 pixels per side. The reader applies image orientation, fits the first frame within 512 by 512 pixels and exports a metadata-free JPEG of at most 96 KiB. Only an actual `inspect_image` call submits those pixels, once per task, with `detail: low`. The console logs the preview dimensions and encoded size. Later model turns can still incur context charges. [OpenAI image inputs](https://developers.openai.com/api/docs/guides/images-vision)

## Spreadsheet tools

**Spreadsheet tools** run locally on a snapshot of the selected file. `table_list` reports sheet names, dimensions, the physical A1 range and a `headers` array with the values from physical row 1 in column order. The bundled dispatch CSV produces this listing. [Sample CSV](../examples/gaia-tables/dispatch.csv)

```json
[{"sheet":"CSV","rows":7,"columns":4,"range":"A1:D7","headers":["Region","Status","Units","Note"]}]
```

Blank and repeated values keep their positions. Each sheet can return up to 200 headers within the shared 16,000-character result limit. If the array is shorter than `columns`, use `table_read` for the remaining cells. When sheet metadata alone fills the budget, the listing can omit `headers` and, if necessary, the range to keep the sheet names and dimensions visible. Empty sheets have a null range. For a sheet with a title in row 1, use `table_read` to locate the header row before choosing a query range.

`table_read` returns an A1 rectangle of up to 200 cells. `table_query` uses the first row of a selected rectangle as headers, combines column filters with AND and optionally groups an aggregate by one column. Supported operations are count, sum, min, max and average. Headers are matched case-insensitively. Numeric aggregates ignore empty cells and report nonnumeric values. Results include the scanned and matched row counts.

## Table joins

**Table joins** use `table_join` for an inner join of two header-based ranges in local, downloaded or archived sheets. Supply the document, sheet, range, key header and up to eight columns to keep on each side. The output includes `key` plus qualified headers such as `left.DeliveredOn` and `right.Carrier`. Keys match as case-sensitive text after trimming. Repeated left keys retain every matching row in file order. A duplicate right key or a nonempty record with a missing key produces a tool error. The trace reports matched rows, unmatched left records and unused right records.

A null `query` previews up to ten matching rows and reports whether more exist. A query applies the same filters and aggregates as `table_query` to all matching rows. The intermediate table is limited to 50,000 cells including headers. Results use the existing 16,000-character limit.

A CSV has one sheet named `CSV`. XLSX uses its saved cell values, including cached formula results, and date cells are exposed in ISO format. Workbook limits are 64 sheets, 500,000 cells and 32 MiB of expanded XLSX data. Each table output is capped at 16,000 characters. A smaller range or more selective filter can reduce it.

## JSON record arrays

**JSON record arrays** are available for standalone UTF-8 `.json` files and opened JSON members of a ZIP, up to 32 KiB each. `json_list` reports the exact array path, record count, field count and field names. It includes nonempty arrays of objects with at least one field, located at the root or below object properties. The root is `$`. Paths are case-sensitive and use `/` between keys. A literal `~` in a key becomes `~0` and a literal `/` becomes `~1`. Pass the listed path as `sheet` to `data_query`, use the source's document handle and select `range: null` for the whole array.

Each object contributes one row. The header includes fields from all records in first-seen order. Strings keep their decoded values, numbers and booleans keep their JSON spelling, and nested arrays or objects inside a record remain JSON text in that cell. SQL treats a missing field, JSON null and an empty string as NULL. The index allows 16 arrays, depth 32, paths of up to 128 characters, 64 fields per array and 20,000 cells across all arrays including headers. JSON keys must be unique within an object, and SQL column names must be printable, trimmed and distinct ignoring case. The 16,000-character listing budget can shorten the field list. `field_count` gives its full size.

`read_file` can still return the original text for scalar metadata, an unsupported layout or a parse diagnostic. This sends the full text to the model. The JSON listing and SQL tools return only metadata and query results.

## Worksheet SQL

**Worksheet SQL** uses `data_query(sources, sql)` with one to three sheet ranges from local attachments, opened downloads or opened ZIP members. In source order, the ranges become `t1`, `t2` and `t3` in a fresh in-memory SQLite database. A null range selects the whole sheet. The first selected row supplies trimmed, unique column names. Input cells use TEXT to preserve identifiers such as `0001`. Empty cells become SQL NULL. Use `CAST` for numeric ordering or comparisons.

Queries support joins, ordinary common table expressions, aggregates, date functions and window functions. SQLite authorizes reads of the selected tables and a limited set of functions. Each call accepts a single read-only statement of up to 4,096 characters, 20,000 input cells total and 64 columns per source or result. The query has a two-second execution budget and a two-million-instruction cap checked every 1,000 SQLite instructions. The model receives column names, up to 25 rows and a truncation flag. Results above the shared 16,000-character JSON limit return a recoverable error. Use fewer columns or aggregate further. [SQLite authorizer](https://www.sqlite.org/c3ref/set_authorizer.html) · [SQLite progress handler](https://www.sqlite.org/c3ref/progress_handler.html)

## Comparing tables

**Comparing tables** uses `table_compare` with two inputs. Each selects a document handle (`local` or an opened web spreadsheet), a sheet, a header-based A1 range or the whole sheet, a key column and a numeric value column. The tool matches trimmed, case-sensitive keys and returns the first 1–10 rows sorted by signed change, with ordinal key order for ties. Choose absolute units (`right - left`) or percentage change (`100 × (right - left) / left`) and ascending or descending order. The result reports unmatched keys as counts, skips zero baselines in percentage rankings and includes the original cell addresses. Duplicate keys, missing keys in populated rows and nonnumeric matched values produce recoverable tool errors. The same 16,000-character table result limit applies.
