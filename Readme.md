# SimpleAgent

Use **SealBot**, the Windows desktop chat, or run the same .NET 10 agent from the **SimpleAgent CLI**. Both use the OpenAI Responses API and tools to answer questions about files and the web.

![SealBot with one MCP server connected plots monthly order counts from the attached orders.csv file.](docs/sealbot-csv-chart.png)

Attach [orders.csv](examples/data-query/orders.csv) and ask “Plot monthly order counts from January to July 2024 as a line chart.” The **MCP · 1** indicator shows that [ResearchMcp](#run-the-stdio-example) is connected. The chart uses the attached CSV and works without MCP too.

![SealBot presents a sample Berlin forecast with its weather reporter.](docs/sealbot-weather.png)

The forecast uses sample weather data. For a [file analysis demo in the earlier UI](docs/sealbot-desktop.gif), attach both CSVs in SealBot and ask “Which department covered the most weekend shifts in December 2026?” The **Activity** view shows the agent matching employees across the two files. [Duty roster](examples/malta-duty-dec-2026/duty-roster.csv) · [Employee directory](examples/malta-duty-dec-2026/employees.csv)

## Run the desktop app or CLI

Install the .NET 10 SDK and run either command from the repository root. Set `OPENAI_API_KEY` for live questions in either interface. [API key setup](#ask-a-live-question)

| Interface | Command | What opens |
| --- | --- | --- |
| **SealBot UI** (Windows) | `dotnet run --project src/SealBot` | A WPF chat with file attachments, MCP connections and a live view of each step. |
| **SimpleAgent CLI** | `dotnet run --project src/SimpleAgent -- demo` | An offline terminal demo. Use `ask "your question"` in place of `demo` for a live run. |

## SealBot desktop chat

You can also start the **SealBot** project in Visual Studio.
It uses the same `SimpleAgent__*` settings as the CLI. The window keeps one conversation
in memory. Closing it clears the local chat.

Use the sun or moon button in the title bar to switch between light and dark themes. SealBot remembers the choice.
Enter sends a message and Shift+Enter inserts a line break. Use **Attach** to attach documents. A follow-up
can refer to the last set of attachments. The seal stays beside the composer throughout the conversation.
While SealBot works, green zeros and ones scroll down the visor on both the mascot and its title-bar portrait.
With Windows animations off, the visor shows a still pattern. **Stop** cancels the request.
After a run, select **New chat** beside the seal to clear the conversation and attachments. MCP connections stay open.
When the agent asks for clarification, type your reply in the same box. **Answer** shows the conversation.
**Activity** adds short updates and is selected by default. **Trace** shows a selectable timeline with
elapsed times, request settings, response and tool call IDs, full text tool arguments and results,
checkpoints, errors and cancellation. Each model response shows input, output and total tokens as reported by
the API, including cached input and reasoning-token counts when available. Model turns also show the running
total for the current message. Missing usage is marked as unreported. Switch views during or after a run.
Open **MCP** to select a local JSON configuration and inspect the servers
and tools discovered on its live connections. [MCP configuration examples](#connect-mcp-tools)

### Formatted answers

Start with an [example on the welcome screen](docs/sealbot-welcome.png) or write your own question. Selecting an example fills the composer so you can edit it before sending. You can ask in your own language.

| Try asking | What SealBot can show |
| --- | --- |
| What’s the forecast for Berlin this weekend? | The weather presenter with a location, period, temperature, conditions and up to seven more periods. |
| Summarize our football cup final. Harbor FC beat Northside 3–2 after extra time. It was 1–1 at half-time and 2–2 after 90 minutes. The winning goal came in the 113th minute. | A [sports card](docs/sealbot-sports.png) with SealBot in athletic kit, the score and key moments from this sample match. |
| Convert 72 °F to Celsius. | A calculation card with the result, units and optional working. |
| Show a bar chart of orders by branch. Berlin 42, Dresden 27, Hamburg 20. | A horizontal chart for two to ten nonnegative quantities in the same unit. |
| Compare train and air travel in a table. | A Markdown table, also useful for mixed units or signed data. |
| Arrange breakfast at 9, a team meeting at 10 and a walk at 14 in a timeline. | A [timeline](docs/sealbot-timeline.png) with 1–12 events and optional notes. |
| Make a checklist for a day trip. | A [checklist](docs/sealbot-checklist.png) with up to 15 tasks and a progress indicator. |
| At 20:30 in Berlin on 12 December 2026, what time is it in Tokyo and New York? | [City clocks](docs/sealbot-clocks.png) showing one instant in 2–6 places, including each local date and UTC offset. |
| Plot the monthly balance in euros from January to June. −340, 70, 260, 150, 505, 720. | A [line chart](docs/sealbot-trend.png) with exact values for 2–8 equally spaced periods, including negative values. |
| What are the pros and cons of working from home? | A [side-by-side comparison](docs/sealbot-tradeoffs.png) with up to six points on each side. |

Tick items in the conversation as you finish them. The progress bar and **Copy answer** reflect the current selections. Checkmarks stay in the local conversation until you clear it or close SealBot. They do not send a new request to the model.

The city clocks show the requested instant. SealBot calculates all destinations from the first city's timestamp and the system time-zone rules. When a local hour repeats at the end of daylight saving time, specify the UTC offset to disambiguate it.

SealBot also renders headings, emphasis, lists, quotes, inline and fenced code, and HTTPS links. **Copy answer** keeps Markdown and replaces widgets with readable text. HTML stays inert and remote images are never fetched by the renderer.

When the main task remains unsolved, SealBot can show a [disappointed seal](docs/sealbot-unsolved.png) with the reason and a suggested next step. Partial findings stay in the answer. Execution errors also show this card. A clarification leaves the conversation open for your reply, and pressing **Stop** shows a cancellation message.

Sports cards also cover rules, athletes and fixtures. A card can show up to six supporting facts. The score or key number is optional, so a scheduled match can show its date and venue without a result.

SealBot recognizes common English and Russian sports and weather questions. A race timeline can show just the finish if no other splits are available. When the model replies in prose, SealBot keeps the text and links beside the athlete or weather presenter. Ask for plain text to skip this layout.

The model chooses the format. A combined question can yield only a total or a text summary. Ask explicitly for a chart or table when the format matters. Desktop instructions request fenced JSON blocks tagged `weather`, `sports`, `result`, `bars`, `unsolved`, `timeline`, `checklist`, `clocks`, `trend` or `tradeoffs`. SealBot checks the shape of each block and shows unsupported or incomplete data as code. The widgets display the agent’s results without making additional network requests. The CLI and exact-answer evaluations retain their own formats.

## Agent tools

SimpleAgent is an educational project with examples modeled on GAIA Level 1, from finding the last Sunday train to York to identifying the region with the highest sales in a workbook. The model chooses tools for each step based on the question, the available files and the run options.

| Task | Source | Tools and capabilities |
| --- | --- | --- |
| Calculate and convert | Built into SimpleAgent | `calculator` performs decimal arithmetic. `unit_convert` converts length, mass, volume, area, speed, duration and temperature. `date_math` converts between time zones and measures elapsed time across clock changes. [Night shift example](#measure-a-night-shift-across-a-clock-change) |
| Research the web | Built into SimpleAgent | OpenAI’s `web_search` finds sources. `read_web_page` reads HTML text, tables and links. `interact_web_page` can click or select up to three times per page. `read_archived_page` retrieves dated snapshots. `open_document` opens public HTTPS links to PDF, CSV and XLSX files. [Historical ticket prices](#compare-historical-ticket-prices) |
| Follow relationships | Built into SimpleAgent | `entity_lookup` resolves a name or Wikidata ID and reads a property. `entity_path` follows two linked properties with citations, such as film → director → birthplace. Ambiguous names return choices. [Dune example](#resolve-a-film-title-before-following-its-director) |
| Analyze structured data | Built into SimpleAgent | `table_list`, `table_read` and `table_query` inspect sheets, read ranges and aggregate rows. `table_compare` and `table_join` compare or match records by key. `json_list` finds record arrays, and `data_query` runs read-only SQL across CSV, XLSX and JSON. [Join JSON records to a CSV](#query-json-records-and-join-them-to-a-csv) |
| Find evidence in files | Built into SimpleAgent | `archive_list` and `archive_open` select files inside a ZIP. `read_file`, `pdf_search`, `pdf_read_page` and `docx_find` retrieve text, pages or matching Word paragraphs and rows. `evidence_find` locates a phrase across opened text, Markdown and PDF files. [Trace an ID across documents](#find-evidence-across-opened-documents) |
| Read images and audio | Built into SimpleAgent | `inspect_image` supplies a preview for questions about a chart or image. `ocr_read` extracts printed text from screenshots and scanned PDFs. `transcribe_audio` transcribes one WAV or MP3 note of up to 30 seconds per task. [Calculate a total from a voice note](#calculate-an-order-total-from-a-voice-note) |
| Export a report | Built into SimpleAgent | `write_report` saves Markdown to the destination selected with `--out`. [Report example](#export-and-replay-an-ecb-trip-budget) |
| Analyze coordinates, dates and frequencies | MCP DLL (`ResearchMcp`) | `geo_distance` estimates great-circle distances, `weekday_counts` counts days of the week across a date range, and `rank_frequencies` ranks repeated labels. [stdio example](#run-the-stdio-example) |
| Compare lists and summarize numbers | MCP web server (`ResearchMcp.Http`) | `compare_lists` finds shared and unique labels in two sources. `summarize_numbers` reports the count, minimum, maximum, mean and median. [Streamable HTTP example](#run-the-streamable-http-example) |

**From search to report.** In the trip-budget example, `web_search` found the ECB exchange rate, `calculator` converted euros to yen and `write_report` saved the amount, rate date and source to the Markdown file selected with `--out`. Use `--record` to capture a run and `replay` to inspect it offline. [Console trace and replay command](#export-and-replay-an-ecb-trip-budget)

![Animated terminal recording of the offline demo, from a Mars moons search through a calculator call to the answer of 24 prints.](docs/run-inspector.gif)

## Try the inspector

The live CLI trace shows each model request, the tools it calls and the evidence they return. Each run ends with the answer, cited sources, elapsed time and reported token usage.

Install the .NET 10 SDK and run these commands from the repository root. The first run restores packages from NuGet.

```sh
dotnet run --project src/SimpleAgent -- demo
```

The example asks how many prints a gallery needs for 12 portraits of each Martian moon. The demo replays two bundled Responses event streams, runs the actual decimal calculator and checks its result before releasing the second response. An interactive terminal plays back the search events at a readable pace. The demo works without an API account or network access after restore. [NASA’s Mars moons reference](https://science.nasa.gov/mars/moons/)

## Ask a live question

Set `OPENAI_API_KEY` in the current shell using a project key with Responses API access. Live runs use the configured OpenAI account. [OpenAI developer quickstart](https://developers.openai.com/api/docs/quickstart)

**PowerShell 7**

```powershell
$env:OPENAI_API_KEY = Read-Host "OpenAI API key" -MaskInput
```

**Bash**

```bash
read -rsp 'OpenAI API key: ' OPENAI_API_KEY
echo
export OPENAI_API_KEY
```

### Let the agent ask for clarification

Pass `--clarify` to let the agent ask one focused question if it needs a decision or a source it could not find.
The terminal shows the question and reads one line from stdin. The next model turn receives your reply
and continues the original task with the evidence it already collected.

```powershell
dotnet run --project src/SimpleAgent -- ask --no-web --clarify "I need one net sales figure from the annual report for my form. The 2023 report lists 180 and the 2024 report lists 240. I can tell you which year the form requires."
```

Reply `2024` to select the second report and get `240`. Press Enter to skip, or Ctrl+C to cancel. A skipped reply or
closed stdin is reported to the model as unavailable input. The option applies to `ask` and uses the
same model-turn budget. Recordings show the question and whether a reply was received. The final answer
can include information from your reply.

## Connect MCP tools

Pass a local JSON file with `--mcp-config` on an `ask` run. Keep the file outside the repository. The CLI
accepts absolute paths and paths relative to the current directory. Git ignores files named `mcp.local.json`.
The two sample servers work entirely on the values passed in each tool call.

### Run the stdio example

Build `ResearchMcp` from the repository root.

```powershell
dotnet build src/ResearchMcp
```

Save this configuration as `mcp.local.json` in your private directory. The agent starts the server
and closes it when the run ends. The DLL path here is relative to the directory you run the agent from.

```json
{
  "mcpServers": {
    "research": {
      "command": "dotnet",
      "args": ["src/ResearchMcp/bin/Debug/net10.0/ResearchMcp.dll"],
      "tools": ["geo_distance", "weekday_counts", "rank_frequencies"]
    }
  }
}
```

| Tool | Research task |
| --- | --- |
| `geo_distance` | Estimate the great-circle distance in kilometers after collecting two sets of coordinates. [Spherical distance model](https://geopy.readthedocs.io/en/stable/#calculating-distance) |
| `weekday_counts` | Count occurrences of each weekday over an inclusive date range, including leap days. |
| `rank_frequencies` | Find the most frequent names or labels across observations, with optional case folding and a result limit. |

```powershell
dotnet run --project src/SimpleAgent -- ask "How many Fridays fell between February 28 and March 13, 2024, inclusive?" --mcp-config "$env:USERPROFILE\.simpleagent\mcp.local.json" --no-web
```

### Run the Streamable HTTP example

Start the ASP.NET Core server in a separate terminal. It listens on the loopback interface at
`http://127.0.0.1:5072/mcp`.

```powershell
dotnet run --project src/ResearchMcp.Http
```

Use the following configuration for HTTP. To use both servers in one run, include both
`research` and `research_http` under `mcpServers`.

```json
{
  "mcpServers": {
    "research_http": {
      "url": "http://127.0.0.1:5072/mcp",
      "tools": ["compare_lists", "summarize_numbers"]
    }
  }
}
```

| Tool | Research task |
| --- | --- |
| `compare_lists` | Compare two source lists and report shared labels and labels unique to each source. |
| `summarize_numbers` | Calculate the count, minimum, maximum, mean and median of measurements in the same unit. |

```powershell
dotnet run --project src/SimpleAgent -- ask "Compare York and Leeds with leeds and Hull, ignoring case. Which stops occur only in the second list?" --mcp-config "$env:USERPROFILE\.simpleagent\mcp.local.json" --no-web
```

### Connect another server

Use a `command` and optional `args` for stdio, or a `url` for Streamable HTTP. HTTP supports HTTPS
endpoints and loopback HTTP. Omit the `tools` array to offer all tools that the server reports.

```json
{
  "mcpServers": {
    "orders": {
      "url": "https://mcp.example.com/mcp",
      "headers": { "Authorization": "Bearer ${ORDERS_MCP_TOKEN}" },
      "tools": ["lookup_order"]
    }
  }
}
```

Set the referenced environment variables in the current shell. The agent expands `${NAME}` in
`headers` and `env` and keeps connection settings local. A stdio server receives the SDK's default
environment allowlist plus the variables selected in `env`.

The agent sends text and structured tool results to the model. `--no-web` disables the built-in web
tools. MCP stays available when explicitly configured.

## Tool calls in action

Run these examples from the repository root after setting your API key. The screenshots show excerpts from live runs. The web search and CSV calculator examples were recorded with v0.1.0. Response and call IDs are shortened for readability.

### Resolve a film title before following its director

```powershell
dotnet run --project src/SimpleAgent -- ask "In which city was the director of the 1984 film Dune born? Return only the city name."
```

The first tool call received `Dune (1984 film)`. It used the title and year to select the film and read its director in the same call. The final lookup followed David Lynch’s *place of birth* to **Missoula**. The inspector shows the selected items, both relations and the source of each fact. [Director of Dune](https://www.wikidata.org/wiki/Q114819#P57) · [Birthplace of David Lynch](https://www.wikidata.org/wiki/Q2071#P19)

![Excerpt from the live console showing the 1984 Dune film resolved to Q114819, its director David Lynch, his birthplace Missoula and both Wikidata citations.](docs/entity-resolution.png)

| Same question, same model (`gpt-5.4-mini`) | Answer | Model turns | Reported Responses tokens | Observed tools |
| --- | --- | ---: | ---: | --- |
| Saved v0.30.0 run | Missoula | 2 | 17,859 | entity_lookup ×1 (invalid ID), hosted web_search ×2 |
| Single live run during v0.31.0 development | Missoula | 6 | 34,036 | entity_lookup ×4, entity_path ×1 |

Both runs passed the scorer on this locally authored question. The new run obtained both facts directly from Wikidata and used more tokens. After finding Lynch, the model searched his name and then submitted the display text `David Lynch (Q2071)` twice before using the bare ID. The release accepts that display format when the label and ID match the same candidate. That correction was verified offline. [Question and expected answer](examples/entity-lookup/metadata.jsonl)

**What happens without the year?** An offline console test supplies three Wikidata candidates for *Dune* in a fixed order, with the soundtrack first. For `Dune film`, both tools return the question “Which item did you mean — Dune (2021 film) or Dune (1984 film)?” and make zero property reads. The test uses fixed Wikidata responses and a scripted model reply. It runs without a key.

```powershell
dotnet test SimpleAgent.slnx -c Release --filter FullyQualifiedName~AsksWhichFilmTheUserMeansBeforeReadingAnyClaimsAsync
```

### Follow two Wikidata relations in one call

How many years apart were the chemistry prizes awarded to Marie Curie and her daughter? The question identifies the daughter by her relationship and the prize she received. In this live run the agent searched for Marie, selected `Q7186` and made one `entity_path` call. Wikidata returned both daughters. The inspector groups each person's awards under her own Q-ID and cites the property read.

```powershell
dotnet run --project src/SimpleAgent -- ask "How many years apart were the Nobel Prizes in Chemistry awarded to Marie Curie and her daughter? Return only the number of years."
```

![Live entity_path call showing both daughters, Marie’s chemistry prize in 1911, Irène’s in 1935, Ève’s separate award branch and the calculator result of 24.](docs/entity-path.png)

The arguments in the screenshot select Marie as the root, `child` as the first relation and `award_received` as the property to read on each child. With `include_root=true`, the tool also reads Marie’s own awards. The matching prize ID is `Q44585` on both Marie’s and Irène’s dated statements. The calculator subtracts **1935 − 1911 = 24 years**. Ellipses mark omitted rows. [Marie’s children](https://www.wikidata.org/wiki/Q7186#P40) · [Marie’s awards](https://www.wikidata.org/wiki/Q7186#P166) · [Irène’s awards](https://www.wikidata.org/wiki/Q7504#P166) · [Ève’s awards](https://www.wikidata.org/wiki/Q230068#P166)

**Limits.** Supply a starting Q-ID or a qualified name, two properties from the [existing catalog](#follow-an-entity-through-wikidata), and a boolean `include_root`. The two tools share eight Wikidata search or property-read attempts per task. Resolving a name uses one search attempt. The first hop, the optional separate root comparison and each intermediate item read consume one attempt each. Each property read uses up to two HTTP requests. A whole path shares one 15-second deadline. Up to twelve statements per property are shown, and at most three distinct intermediate items are expanded in their returned order. Repeated destinations are expanded once. A successful empty property is labeled `showing 0 of 0`. `Unread` gives the reason a visible branch could not be checked. The model receives the same evidence and URLs as the console. `--no-web` disables the tool.

#### Comparison with v0.29.0

The final v0.30.0 batch used the same two locally authored questions, web access, `gpt-5.4-mini`, eight-turn limit per task and sixteen-request limit per batch as the saved live v0.29.0 baseline. Neither question names a tool. The official scorer accepted **2/2 on both versions**. [Questions and expected answers](examples/entity-lookup/metadata.jsonl)

| Task | Answer on both versions | Model turns, v0.29.0 → v0.30.0 | Responses tokens, v0.29.0 → v0.30.0 | Observed final v0.30.0 tools |
| --- | --- | ---: | ---: | --- |
| Birthplace of the director of *Dune* (1984) | Missoula | 5 → 2 | 28,835 → 17,859 | entity_lookup ×1 (invalid ID), hosted web_search ×2 |
| Years between the Curie chemistry prizes | 24 | 5 → 4 | 30,942 → 25,183 | entity_lookup ×1, entity_path ×1, calculator ×1 |

The final film run passed a title to a property lookup and recovered through hosted search. Its token count therefore measures that fallback. In an earlier live development run the path tool did traverse **Dune (Q114819) → director (P57) → David Lynch (Q2071) → place of birth (P19) → Missoula (Q189602)** in three turns. An offline console regression exercises that route with the shipped argument schema. During development an earlier Curie run returned 24 without verifying kinship, and a retry returned 8 after selecting Ève. The final interface gives the connecting relation and the requested property separate arguments and supports comparing the root in the same call.

To run the paired evaluation again, activate the [scoring environment](#evaluate-a-gaia-split) and choose unused output paths.

```powershell
$env:SimpleAgent__Model = "gpt-5.4-mini"
$env:SimpleAgent__MaxTurns = "8"
dotnet run --project src/SimpleAgent -- eval gaia --dataset examples/entity-lookup/metadata.jsonl --limit 2 --max-requests 16 --output path-answers.jsonl --report path-report.jsonl
```

### Follow an entity through Wikidata

Which city was the director of the 1984 film *Dune* born in? A search for the title and year finds both the film and its soundtrack. The inspector labels search results `Candidate`. A `Selected` row identifies the item the agent actually queried, and each `Relation` row shows the Wikidata property and the target it returned.

```powershell
dotnet run --project src/SimpleAgent -- ask "In which city was the director of the 1984 film Dune born? Return only the city name."
```

![Excerpts from two live runs showing the Dune film and soundtrack candidates, David Lynch’s place of birth, both Curie chemistry award years and the calculator result.](docs/entity-lookup.png)

In the first run, Wikidata's film description named David Lynch. The agent selected his filmmaker item (`Q2071`) and followed *place of birth* (`P19`) to **Missoula**. It did not issue a separate *director* (`P57`) lookup. In the second run it selected Marie Curie and Irène Joliot-Curie independently and read *award received* (`P166`) on each. The same chemistry prize (`Q44585`) carried different years on their statements. The calculator returned **1935 − 1911 = 24**. The family relationship was not independently checked in that run. Ellipses mark omitted console rows. [Film and filmmaker reference](https://www.oscars.org/governors-awards/2019/david-lynch) · [Curie family prize dates](https://www.nobelprize.org/uploads/sites/2/2025/05/Curie-Curie-1903-Radioaktiv-stralning.pdf#page=1)

Separate direct Wikidata checks confirmed that *director* on the film points to Lynch and *child* on Marie Curie includes Irène. Those checks are outside the model runs and the screenshot. [Film director statement](https://www.wikidata.org/wiki/Q114819#P57) · [Marie Curie’s children](https://www.wikidata.org/wiki/Q7186#P40)

**Tool contract.** Use `entity_lookup(entity="Dune 1984 film", property="search")` for up to six candidates. To follow a relation, supply the property and either a qualified name or the chosen Q-ID, for example `entity_lookup(entity="Q114819", property="director")`. With a name, the reader checks the English label or article title and the supplied type or year against up to six candidates. It follows the relation only for a unique confirmed match. Otherwise the inspector shows a `Clarify` row with the available candidates above it. The available properties are `director`, `place_of_birth`, `child`, `mother`, `father`, `spouse`, `award_received`, `author`, `country`, `occupation` and `instance_of`. Each property read cites the item and property and returns up to twelve non-deprecated item-valued statements. For a dated statement it includes point-in-time years (`P585`) when recorded at year precision or better.

The tool uses the public Wikidata Action API with a separate credential-free client. Each task allows eight lookup attempts, each with a 15-second deadline. A name search accepts up to 100 characters. An unknown item, an invalid property or a service error produces a recoverable tool error. `--no-web` disables the tool. [Wikidata data access](https://www.wikidata.org/wiki/Wikidata:Data_access)

#### Comparison with v0.28.0

Both versions ran the same two locally authored GAIA-style questions with web access enabled, `gpt-5.4-mini`, up to eight model turns per task and sixteen OpenAI requests per batch. The questions name no tools. The official scorer accepted **2/2 answers on each version**. [Two-task dataset](examples/entity-lookup/metadata.jsonl)

| Task | Answer on both versions | v0.28.0 calls | v0.29.0 calls | Model turns, old → new | Responses tokens, old → new |
| --- | --- | --- | --- | ---: | ---: |
| Birthplace of the director of *Dune* (1984) | Missoula | web_search ×1 | entity_lookup ×5 | 1 → 5 | 10,419 → 28,835 |
| Years between the Curie chemistry prizes | 24 | web_search ×2 | entity_lookup ×6, calculator ×1 | 1 → 5 | 10,557 → 30,942 |

In each v0.29.0 run the model tried one property lookup with a name, received a request for a Q-ID and recovered. The new runs expose the selected IDs, properties and dates at the cost of more model turns and reported tokens. To reproduce the comparison, activate the [scoring environment](#evaluate-a-gaia-split) and choose unused output paths. The two-task file from v0.29.0 can also be passed by absolute path to the v0.28.0 checkout.

```powershell
$env:SimpleAgent__Model = "gpt-5.4-mini"
$env:SimpleAgent__MaxTurns = "8"
dotnet run --project src/SimpleAgent -- eval gaia --dataset examples/entity-lookup/metadata.jsonl --limit 2 --max-requests 16 --output entity-answers.jsonl --report entity-report.jsonl
```

### Find evidence across opened documents

How much did parcel PKG-214 exceed its carrier's weight limit? The dispatcher recorded the weight in pounds in a text file. The carrier published its limit in grams in a PDF. Both files also mention another parcel. [Download the sample ZIP](examples/evidence-search/parcel.zip)

```powershell
dotnet run --project src/SimpleAgent -- ask "For parcel PKG-214, open the packing slip and carrier terms. Use evidence_find to quote its weight and limit together, then unit_convert and calculator to find the excess in grams. Round the answer to two decimal places." --file examples/evidence-search/parcel.zip --no-web
```

The screenshot shows excerpts from a live run with that prompt. A literal search for `PKG-214 weight limit` found nothing. Searching for the shared identifier `PKG-214` returned both sources in one call. Line 4 of the packing slip gives **2 lb** and page 1 of the carrier terms gives **900 g**. The converter returned **907.18474 g**. The calculator subtracted the limit, giving **7.18 g** excess after rounding. This run took five model turns and 9,165 reported tokens.

![Live inspector showing the cited packing-slip line and carrier PDF page for PKG-214, the conversion from pounds to grams and the calculator subtraction.](docs/evidence-search.png)

`evidence_find(query)` searches the eligible documents available at the start of the model turn. It can search an attached TXT, Markdown or selectable-text PDF, eligible ZIP members opened with `archive_open`, and PDFs opened with `open_document`. Each result identifies the document and its one-based line or physical page. Search is literal and case-insensitive, collapses whitespace and accepts 1–80 characters after normalization. The inspector reports the total matching locations and returns up to five quotes of up to 180 characters each. Each line or page contributes at most one quote. Each matching file gets a turn before any file contributes a second quote. PDF excerpts share the task's 4,096-character PDF allowance.

#### Comparison with v0.27.0

Both versions ran the same two locally authored GAIA-style questions with `gpt-5.4-mini`, web access disabled, up to eight model turns per task and sixteen requests per batch. The official scorer accepted **2/2 answers on each version**. [Questions and expected answers](examples/evidence-search/metadata.jsonl)

| Task | v0.27.0 answer | Feature answer | Model turns, baseline → feature | Responses tokens, baseline → feature |
| --- | ---: | ---: | ---: | ---: |
| Binding lead time for PO-1842 after the signed amendment | 15 days | 15 days | 5 → 4 | 8,687 → 7,152 |
| Excess weight of PKG-214 over its carrier limit | 7.18 g | 7.18 g | 8 → 6 | 15,917 → 11,671 |

In both ordinary feature runs the model chose `read_file` and `pdf_search` to gather evidence. The shorter runs therefore do not measure a gain from `evidence_find`. After the comparison, the ZIP-open receipt was updated to mention the new search. The separate demonstration above explicitly requested it. [Order and signed amendment](examples/evidence-search/purchase-order.zip) · [Packing slip and carrier terms](examples/evidence-search/parcel.zip)

To repeat the two-task comparison, activate the [scoring environment](#evaluate-a-gaia-split) and choose unused output paths.

```powershell
$env:SimpleAgent__Model = "gpt-5.4-mini"
$env:SimpleAgent__MaxTurns = "8"
dotnet run --project src/SimpleAgent -- eval gaia --dataset examples/evidence-search/metadata.jsonl --limit 2 --max-requests 16 --no-web --output obj/evidence-answers.jsonl --report obj/evidence-report.jsonl
```

### Compare routes in miles and kilometres

```powershell
dotnet run --project src/SimpleAgent -- ask "The Ridge route is 3.2 miles and the Canal route is 5 km. Which route is shorter?" --no-web
```

The agent can call `unit_convert(value=3.2, from="mi", to="km")`. The two reference factors and the result appear in the inspector. Ridge is 5.1499008 km, so the 5 km Canal route is shorter. This example was verified through the console session with scripted model responses and the production tool. Run the same check offline with `dotnet test --filter FullyQualifiedName~ComparesRoutesUsingTheDeclaredUnitTool`. [NIST length conversion factors](https://www.nist.gov/pml/us-surveyfoot/revised-unit-conversion-factors)

```text
Unit rule  1 mi = 1609.344 m
Unit rule  1 km = 1000 m
Converted  3.2 mi → 5.1499008 km
```

| Quantity | Accepted symbols |
| --- | --- |
| Length | `mm`, `cm`, `m`, `km`, `in`, `ft`, `yd`, `mi` |
| Mass | `mg`, `g`, `kg`, `oz`, `lb` |
| Volume | `mL`, `L`, `US gal`, `imp gal` |
| Fixed duration | `s`, `min`, `h`, `d` |
| Area | `ft2`, `m2`, `ha`, `km2` |
| Speed | `m/s`, `km/h`, `mph` |
| Absolute temperature | `K`, `degC`, `degF` |

Symbols are case-sensitive. `US gal` denotes a US liquid gallon, `oz` an avoirdupois ounce of mass, and `d` a fixed 24-hour duration. Calendar intervals with time-zone changes use `date_math`. Temperature conversion applies both the scale and the zero point. For example, 32 °F is 0 °C. Incompatible dimensions, temperatures below absolute zero, unknown units and results outside the .NET decimal range return recoverable tool errors. The converter keeps exact intermediate factors and rounds once to a representable decimal, with midpoint ties going to even. [NIST temperature units](https://www.nist.gov/pml/owm/si-units-temperature)

### Measure a night shift across a clock change

```powershell
dotnet run --project src/SimpleAgent -- ask "According to the duty log, how many hours actually elapsed during the night shift?" --file examples/date-time/shift.txt --no-web
```

The log records 22:30 on March 30 and 04:30 on March 31 in Berlin. The clock advanced during the shift. The start was 21:30 UTC and the end was 02:30 UTC the next day, so the worker completed **5 hours**. The inspector shows the local times, both offsets, the UTC interval and the two durations from the same local `date_math` call.

![Live date_math call for the Berlin night shift showing UTC+01:00 at the start, UTC+02:00 at the end, six wall-clock hours and five elapsed hours.](docs/date-time-night-shift.png)

`date_math` also converts an instant between named zones. It uses the host's .NET time-zone rules for the given dates. Supply ISO local times to the minute or second and an IANA zone for each endpoint. A repeated local time needs an explicit matching offset. A skipped local time, unknown zone or end before the start returns a recoverable tool error. [Time arithmetic with named zones](https://learn.microsoft.com/en-us/dotnet/standard/datetime/use-time-zones-in-arithmetic)

#### Comparison with v0.25.0

Each version ran both [locally authored tasks](examples/date-time/metadata.jsonl) once with the same attachments, `gpt-5.4-mini`, web access disabled, five model turns per task and ten requests per batch. The official GAIA scorer accepted **1/2 on v0.25.0** and **2/2 on v0.26.0** for these examples.

| Task | v0.25.0 answer | v0.26.0 answer | Turns, old → new | Responses tokens, old → new |
| --- | --- | --- | ---: | ---: |
| 09:00 New York meeting on March 18, 2024, in Berlin time | 14:00 | 14:00 | 2 → 3 | 1,932 → 3,502 |
| Berlin night shift across the spring clock change | 6 hours | 5 hours | 3 → 3 | 2,991 → 3,559 |

Both v0.26.0 runs read the attachment and executed `date_math` once. The baseline night-shift run called the arithmetic calculator. To repeat the evaluation with the [scoring environment](#evaluate-a-gaia-split) active, choose fresh output paths.

```powershell
$env:SimpleAgent__Model = "gpt-5.4-mini"
$env:SimpleAgent__MaxTurns = "5"
dotnet run --project src/SimpleAgent -- eval gaia --dataset examples/date-time/metadata.jsonl --limit 2 --max-requests 10 --no-web --output obj/time-answers.jsonl --report obj/time-report.jsonl
```

### Find a source with web search

```sh
dotnet run --project src/SimpleAgent -- ask "Search NASA's Mars moons page. Name the two moons and cite the source in one sentence."
```

The `Web search` rows show the hosted search starting and completing. The answer names **Phobos and Deimos** and cites NASA. The footer reports `0 local calls` because OpenAI hosted the search. [NASA’s Mars moons reference](https://science.nasa.gov/mars/moons/)

![Web search starts and completes, followed by the answer naming Phobos and Deimos and a NASA source URL.](docs/web-search.png)

### Read a CSV and calculate a difference

```sh
dotnet run --project src/SimpleAgent -- ask --file examples/observations.csv --no-web "Read the CSV. Using the calculator, subtract North's accepted count from East's. Return the number only."
```

The `read_file` result shows 24 accepted observations for East and 18 for North. On the next turn, `calculator` receives the `subtract` operation with those two operands and returns **6**. [Sample CSV](examples/observations.csv)

![The file reader returns the station counts. The local calculator then receives subtract, 24 and 18, and returns 6.](docs/csv-calculator.png)

You can also ask a standalone arithmetic question.

```sh
dotnet run --project src/SimpleAgent -- ask --no-web "What is 17.5 percent of 240?"
```

The expected answer is **42**. The `Calculator` row below the answer shows whether the local tool ran. These are original, GAIA Level 1–style exercises in finding evidence and applying a small calculation. An official GAIA benchmark score has not been measured. [GAIA benchmark paper](https://arxiv.org/abs/2311.12983)

### Filter CSV rows and compare Excel regions

From the repository root, ask a single question about the bundled Excel workbook.

```sh
dotnet run --project src/SimpleAgent -- ask --file examples/gaia-tables/orders.xlsx --no-web "On the Orders sheet, which region has the largest total Units for orders with Status Shipped?"
```

After the one-time GAIA setup below, this command runs both original portfolio tasks and writes submission-format predictions. It uses the project API key. [CSV and Excel fixtures](examples/gaia-tables)

```sh
dotnet run --project src/SimpleAgent -- eval gaia --dataset examples/gaia-tables/metadata.jsonl --output table-answers.jsonl --limit 2 --max-requests 10 --no-web
```

Selected lines from a live run with `gpt-5.4-mini` follow. On the dispatch task the model initially guessed the wrong sheet name, listed the available sheets, then repeated the query on `CSV`. The successful query counted three matching rows.

```text
Task 1/2 · sample-csv-dispatch
  8.929s  │   Table  CSV · A1:D7 · 3/6 rows matched · sum Units
  8.929s  │   Result  {"matched":3,"scanned":6,"result":23}

Official GAIA scorer · 2/2 labeled answers correct
```

The following excerpt renders the recorded console output for the Excel task.

![Live Excel trace showing table_list, table_read and table_query and the final answer West.](docs/spreadsheet-trace.png)

The second query grouped shipped orders by region and returned East 20, West 22 and North 12. The two predictions were `23` and `West`. These fixtures exercised the official scorer with nine model requests, 5,115 reported tokens and web search disabled. The score applies only to the two bundled tasks.

### Open selected files from a ZIP

A dispatch team needs to count the shipments that qualify for compensation. The effective date and delay threshold are in a PDF. The shipment records are in a separate CSV inside the same ZIP. Run the example from PowerShell with a live API key:

```powershell
$env:SimpleAgent__MaxTurns = '8'
dotnet run --project src/SimpleAgent -- ask --file examples/archive-reader/dispatch-claims.zip --no-web "Using the compensation policy in the attached dispatch package, how many shipments meet both its effective date and its delay threshold? Give only the count."
```

![Live console trace showing archive_open opening policy/terms.pdf as zip1 and data/dispatch.csv as zip2.](docs/archive-reader.png)

The inspector prints `ZIP entry` when the agent lists a filename and `Opened` when it successfully opens a member. In this run the agent read the PDF and applied both thresholds to the CSV. Shipments S02, S04 and S06 qualified.

#### Comparison with v0.15.0

Both releases received the same two locally authored GAIA Level 2-style tasks, the same ZIP files, the same model (`gpt-5.4-mini`) and an eight-turn limit per task. Hosted web search was disabled. The GAIA scorer checked the final answers against the bundled answer key.

| Task | v0.15.0 | v0.16.0 | Evidence used in v0.16.0 | Model requests | Local calls | Reported tokens |
| --- | --- | --- | --- | ---: | ---: | ---: |
| Which region gained the most net sales over 2023 using the approved release? | Empty prediction | East | The release note identified `releases/ledger-B.xlsx` as approved. Compared with `archive/2023.csv`, East gained 33,400. | 8 | 10 | 10,878 |
| How many shipments meet the policy's date and delay thresholds? | Empty prediction | 3 | `policy/terms.pdf` specified June 1, 2024 and 45 minutes, both inclusive. Three rows in `data/dispatch.csv` met both conditions. | 8 | 9 | 10,715 |

The score went from **0/2 to 2/2** on these examples. v0.15.0 tried to load each ZIP as UTF-8 text and failed before its first model request. The archive run used 16 requests and 21,593 reported tokens in total. To repeat the comparison, keep a checkout of v0.16.0 or later for the fixtures. When running v0.15.0, point `--dataset` at the absolute path to that checkout’s `metadata.jsonl`. Keep the eight-turn setting above and choose a fresh output filename for each run.

```powershell
dotnet run --project src/SimpleAgent -- eval gaia --dataset examples/archive-reader/metadata.jsonl --limit 2 --max-requests 16 --no-web --output archive-answers.jsonl
```

### Join orders to carriers and count late deliveries

A delivery register records when each order arrived. A separate shipment workbook assigns carriers to order IDs. Which carrier delivered the most orders after the June 1 deadline? The two files are in the [delivery package](examples/table-join/deliveries.zip). The records appear in different orders, and each file contains one ID missing from the other.

```powershell
$env:SimpleAgent__MaxTurns = '8'
dotnet run --project src/SimpleAgent -- eval gaia --dataset examples/table-join/metadata.jsonl --limit 1 --max-requests 8 --no-web --output carrier-answers.jsonl
```

The inspector showed `orders.csv` opening as `zip1` and `shipments.xlsx` as `zip2`. The join line identifies the source ranges and the `OrderId` key. Seven orders matched assignments. One order had no assignment and one assignment had no order.

![Recorded console trace showing the OrderId join, seven matched orders, four late deliveries and the answer Kestrel, 3.](docs/table-join.png)

The tool applied `left.DeliveredOn > 2024-06-01` to the joined rows and counted orders by `right.Carrier`. Kestrel had three late deliveries and Larch had one. The scorer accepted **Kestrel, 3** on this original Level 2-style task. The run used eight model requests, ten local calls and 12,796 reported tokens with `gpt-5.4-mini`. Two earlier `table_read` calls requested out-of-range cells. The model corrected the ranges and completed the join.

### Query two worksheets with SQL

Which region lost the most revenue between consecutive calendar months? The agent opens the sales workbook and store directory from the ZIP, maps each store to a region, and totals revenue by region and month. A window function finds the preceding observation. The query checks that it belongs to the preceding calendar month so gaps do not count as declines.

```powershell
$env:SimpleAgent__MaxTurns = "8"
dotnet run --project src/SimpleAgent -- ask "Which region had the largest revenue drop from the immediately preceding calendar month? Sum stores by region. Return the region and the positive dollar amount." --file examples/data-query/regional-sales.zip --no-web
```

The inspector shows the files behind `t1` and `t2`, the executed SQL, its column names and the returned row. In this example, Harbor's total fell from $900 in March to $520 in April.

![Live console excerpt showing the Sales and CSV inputs, the query that checks consecutive months, and the result Harbor | 380.](docs/data-query.png)

#### Comparison with v0.23.0

Each release ran the same two locally authored tasks once with `gpt-5.4-mini`, web access disabled, eight model turns per task and a batch cap of 16 requests. The official GAIA scorer accepted **0/2 on v0.23.0** and **2/2 on v0.24.0**. These measurements cover the two bundled examples.

| Task | v0.23.0 answer | v0.24.0 answer | Model turns, old → new | Responses tokens, old → new |
| --- | --- | --- | ---: | ---: |
| Longest monthly purchase streak in a CSV, counting each customer-month once | Linden, 6 | Maple, 7 | 5 → 3 | 10,553 → 5,580 |
| Largest regional revenue decline across an XLSX and a CSV in a ZIP | Turn limit reached | Harbor, 380 | 8 → 6 | 15,352 → 11,484 |

With the [evaluation environment](#evaluate-a-gaia-split) active, run the same two fixtures with the comparison limits on the current checkout.

```powershell
$env:SimpleAgent__Model = "gpt-5.4-mini"
$env:SimpleAgent__MaxTurns = "8"
dotnet run --project src/SimpleAgent -- eval gaia --dataset examples/data-query/metadata.jsonl --limit 2 --max-requests 16 --no-web --output obj/data-query-answers.jsonl --report obj/data-query-report.jsonl
```

### Query JSON records and join them to a CSV

Which city had the most late deliveries? The ZIP contains a JSON dispatch log and a CSV mapping warehouse codes to cities. Ask the question from the repository root with `OPENAI_API_KEY` set.

```powershell
$env:SimpleAgent__MaxTurns = "8"
dotnet run --project src/SimpleAgent -- ask "Which city had the most late deliveries? A delivery is late only if it arrived after its promised date. Use the warehouse directory. Return the city and the number of late deliveries, separated by a comma." --file examples/json-reader/deliveries.zip --no-web
```

In this run, `json_list` found 67 records at `$/log/deliveries`. The agent passed that path and the warehouse sheet to `data_query`. SQLite matched the warehouse codes, compared delivery dates with promised dates and counted late deliveries by city. York had 12. The two excerpts below come from the same live run.

![Live console excerpts showing the JSON array, its four fields, the join to the CSV warehouse directory, the executed SQL and the result York | 12.](docs/json-reader.png)

For a standalone JSON file, try the [orders fixture](examples/json-reader/orders.json).

```powershell
dotnet run --project src/SimpleAgent -- ask "Which customer spent the most on paid orders in March 2024? Return the customer and their total in whole dollars." --file examples/json-reader/orders.json --no-web
```

#### Comparison with v0.24.0

Each version ran the two [locally authored tasks](examples/json-reader/metadata.jsonl) once with `gpt-5.4-mini`, web access disabled, eight model turns per task and a batch cap of 16 requests. The official GAIA scorer accepted **0/2 on v0.24.0** and **2/2 with the JSON reader** on these examples.

| Task | v0.24.0 answer | JSON reader answer | Model turns, old → new | Responses tokens, old → new |
| --- | --- | --- | ---: | ---: |
| Highest total for paid orders in March | Hazel, 284 | Rowan, 572 | 3 → 5 | 16,624 → 37,239 |
| Most late deliveries by city | Leeds, 2 | York, 12 | 8 → 6 | 14,136 → 11,109 |

On the orders task, the model requested the complete JSON and guessed the array path. It recovered by calling `json_list`, then calculated the correct total in SQL. The release clarifies the tool descriptions and path error after that run. The figures above are the recorded usage before those wording changes. In the ZIP task, the model used the array listing and SQL directly, and the complete dispatch log stayed local.

To score the two examples, activate the [evaluation environment](#evaluate-a-gaia-split) and choose fresh output paths.

```powershell
$env:SimpleAgent__Model = "gpt-5.4-mini"
$env:SimpleAgent__MaxTurns = "8"
dotnet run --project src/SimpleAgent -- eval gaia --dataset examples/json-reader/metadata.jsonl --limit 2 --max-requests 16 --no-web --output obj/json-answers.jsonl --report obj/json-report.jsonl
```

### Read the last cell of a wide table

The rack audit has 12 rows and 27 columns. Its `table_list` entry includes `"range":"A1:AA12"`. The last cell can be read directly with `table_read` and `"range":"AA12"`. When a request extends beyond a sheet, the error includes both addresses, for example `Requested A1:B10. Available range: A1:B9.` The limit of 200 cells per read still applies.

```powershell
$env:SimpleAgent__MaxTurns = '8'
dotnet run --project src/SimpleAgent -- eval gaia --dataset examples/table-range-hints/metadata.jsonl --limit 1 --max-requests 8 --no-web --output rack-answers.jsonl
```

We compared two portfolio tasks with `gpt-5.4-mini`, web search disabled and eight model turns per task. The range error count includes out-of-bounds requests and reads over 200 cells.

| Task | v0.19.0 answer | With range hints | Range errors, old → new | Model turns, old → new |
| --- | --- | --- | ---: | ---: |
| Join orders to carriers and count late deliveries | Kestrel, 3 | Kestrel, 3 | 2 → 0 | 8 → 7 |
| Read the bottom-right tag in the rack audit | Empty after reaching the turn limit | T182011 | 4 → 1 | 8 → 4 |

The official scorer awarded **1/2 and 2/2** on these examples. The carrier baseline uses the previously recorded v0.19.0 run on the identical package. An intermediate build listed the bounds, but answered the rack question from row 7. We then added the bottom-right address to oversized-read errors and repeated the rack task. The carrier run had no oversized reads. Each table entry represents one observation per version.

### Inspect a task checkpoint

Which tag occupies the last column of the last data row? Run the rack audit with the same task and request budget as the live comparison.

```powershell
$env:SimpleAgent__MaxTurns = '8'
dotnet run --project src/SimpleAgent -- eval gaia --dataset examples/table-range-hints/metadata.jsonl --limit 1 --max-requests 8 --no-web --output rack-predictions.jsonl --report rack-metrics.jsonl
```

![Live console excerpt showing the physical cell AA12, its verified value T182011 and six remaining model turns.](docs/task-checkpoints.png)

A checkpoint runs inside the existing local tool call. The inspector shows the condition, source, observed evidence and remaining model requests. Successful checks travel back with the tool output. A mismatch returns a recoverable tool error with the condition to retry. An unresolved mismatch at the final answer fails that task. Each new task starts with a fresh set of checks. Recordings include the same checkpoint events for offline replay.

| Tool | Local check |
| --- | --- |
| `table_read` | With `bottom_right=true`, compares the read range with the physical sheet bounds. A read of row 7 in the rack fixture requests a retry at AA12. A single-cell read at the actual bottom-right corner also records its address and value automatically. |
| `table_query`, `table_join` | For a numeric grouped result, finds the highest aggregate across all groups, identifies ties and records the grouping column, filters and source ranges. A join also identifies the key on each side. |
| `read_file`, `pdf_read_page`, `read_web_page` | An optional `expected_text` checks a case-insensitive literal of up to 100 characters in the returned text. PDF checks use the page body. Static HTML checks exclude appended link destinations. For a required year, an excerpt from the wrong report can prompt a retry at another source. |

The model chooses which source to read and which explicit conditions to request. A verified checkpoint establishes the displayed fact. The final prediction is scored separately.

We ran each portfolio task once with `gpt-5.4-mini`, web disabled and an eight-request cap. For the pre-checkpoint comparison we reused the saved v0.20.0 live runs. The v0.21.0 release added evaluation reporting and retained the model requests and local table operations for these tasks. The figures below identify the version actually measured.

| Task | Accepted prediction in both runs | Model turns, v0.20.0 → v0.22.0 | Responses tokens, v0.20.0 → v0.22.0 | Tool errors, v0.20.0 → v0.22.0 |
| --- | --- | ---: | ---: | ---: |
| Last tag in the rack CSV | T182011 | 4 → 3 | 5,728 → 4,602 | 1 → 0 |
| Most overdue deliveries by carrier in the ZIP | Kestrel, 3 | 7 → 6 | 10,481 → 9,273 | 0 → 0 |

In the ZIP run the checkpoint identified `zip1/CSV!A1:B9 (OrderId)` and `zip2/Shipments!A1:B9 (OrderId)`. After the date and carrier filters, Kestrel had the largest count, **3**. The official scorer accepted both answers on these two examples.

### Compare two annual tables by region

The [sample workbook](examples/data-analysis/regional-units.xlsx) contains shipment counts for FY2023 and FY2024. The rows are in different orders, and each year includes one region absent from the other. From the repository root, ask a question that requires matching the records.

```sh
dotnet run --project src/SimpleAgent -- ask --file examples/data-analysis/regional-units.xlsx --no-web "Which region present in both annual reports had the steepest percentage decline in units shipped from FY2023 to FY2024?"
```

In the recorded run, `table_compare` matched seven regions. Vale shipped 74 units in FY2023 (B7) and 48 in FY2024 (B3). Its 35.1% decline was the steepest, even though Forest lost more units. The trace shows each pair of source cells and the change calculated locally.

![Console showing table_compare joining FY2023 and FY2024 by region and ranking Vale first for a decline from 74 to 48 units.](docs/data-analysis.png)

#### Comparison with v0.14.2

Both versions ran the [same two original GAIA Level 2-style tasks](examples/data-analysis/metadata.jsonl) once, with the same workbook, `gpt-5.4-mini`, web access disabled, six model turns per task and a twelve-request batch cap. The scores below apply to these portfolio examples. Official GAIA validation data was unavailable for this comparison.

| Question | Expected | v0.14.2 answer | v0.15.0 answer | Model requests, old → new | Local calls, old → new | Reported tokens, old → new |
| --- | --- | --- | --- | ---: | ---: | ---: |
| Largest increase in units | Ridge | Delta | Ridge | 4 → 6 | 4 → 5 | 3,554 → 7,001 |
| Steepest percentage decline | Vale, −35.1% | `Vale,-35.1` | `Vale,-35.1` | 4 → 4 | 24 → 4 | 4,852 → 4,681 |

The official scorer awarded **0/2 on v0.14.2** and **1/2 on v0.15.0**. For the first task, v0.15.0 initially guessed a column name, recovered by reading the headers and found Ridge's increase of 119 units. For the second, both predictions contained the right region and rounded value. The expected list element includes a literal percent sign, which both final answers omitted.

After the [GAIA evaluator setup](#evaluate-a-gaia-split), run both tasks and choose a fresh output filename for each version.

```sh
dotnet run --project src/SimpleAgent -- eval gaia --dataset examples/data-analysis/metadata.jsonl --output comparison-answers.jsonl --limit 2 --max-requests 12 --no-web
```

### Read a chart and verify the arithmetic

```sh
dotnet run --project src/SimpleAgent -- ask --file examples/media/orders.png --no-web "How many more online orders shipped in March than in January? Use the calculator for the difference and return only the number."
```

The chart labels online orders as 12 in January and 19 in March. In this live run, `inspect_image` supplied one 400 by 250 pixel JPEG preview (7,837 bytes). The next turn called `calculator` with 19 and 12 and returned **7**. The inspector reported 1,015 tokens across three model requests. [Sample chart](examples/media/orders.png)

![Recorded console trace showing image inspection followed by a local subtraction.](docs/image-inspection.png)

### Find a time in a PDF and cite its page

```sh
dotnet run --project src/SimpleAgent -- ask --file examples/media/dispatch-note.pdf --no-web "Search the dispatch note for 'delivery window', then read the matching page to confirm the start time. Give the time and page number."
```

The two-page dispatch note is 3,132 bytes. In the recorded run, `pdf_search` found the phrase on page 2. The start time was outside the search snippet, so the model called `pdf_read_page` at the reported offset and answered **14:30 local time, page 2**. Three requests used 1,209 reported tokens. [Sample dispatch note](examples/media/dispatch-note.pdf)

![Recorded PDF search and page read from a live console run, followed by the confirmed start time.](docs/pdf-reader.png)

The chart and dispatch note also have an original two-task GAIA-format manifest. After the one-time setup below, use a fresh output filename for each evaluation. [Media task definitions](examples/media/metadata.jsonl)

```sh
dotnet run --project src/SimpleAgent -- eval gaia --dataset examples/media/metadata.jsonl --output media-answers.jsonl --limit 2 --max-requests 6 --no-web
```

### Read a scanned order and a departures board

`ocr_read` reads printed English locally. For the dispatch scan, ask for a physical page. For the departures board, name the tool to request a trace of the recognized text. [Scanned order](examples/ocr/dispatch-scan.pdf) · [Departures screenshot](examples/ocr/departures.png)

```sh
dotnet run --project src/SimpleAgent -- ask --file examples/ocr/dispatch-scan.pdf --no-web "What is the order number on page 2 of the attached dispatch scan? Return only the order number."
dotnet run --project src/SimpleAgent -- ask --file examples/ocr/departures.png --no-web "Use ocr_read to read the departures board locally. What time is the last train to York? Return the 24-hour time."
```

The inspector shows the selected page, crop dimensions and recognized lines. Here the last York service leaves at **21:47** from platform 4. The later **22:12** service goes to Leeds. This live example used one local OCR call, two model requests and 1,227 reported tokens.

![Live OCR run with the full 720 × 405 board, the evidence rows for York and Leeds, and the final answer of 21:47.](docs/ocr-reader.png)

#### Comparison with v0.12.0

Both versions received the same two original GAIA-format tasks and the same files with web access disabled. The PDF contains two raster pages and zero selectable characters. The PNG is a screenshot of a sample station board. The comparison prompts leave tool selection to `gpt-5.4-mini`. [Exact questions and reference answers](examples/ocr/metadata.jsonl)

| Task | v0.12.0 observed result | v0.13.0 observed result |
| --- | --- | --- |
| Read the order number on page 2 | PDF rejected before the first API call | `ocr_read` returned `Order number: NT-48271`. Answer **NT-48271**, 1,120 tokens |
| Find the last train to York | `inspect_image` → **21:47**, 1,021 tokens | `inspect_image` → **21:47**, 1,275 tokens |

The official GAIA scorer marked **1/2** correct on v0.12.0 and **2/2** on v0.13.0 for these fixtures. After refining the tool descriptions, one repeat of the original timetable question also chose the image preview (1,361 tokens). The explicit OCR example pictured above shows the alternate path on the same board. All runs together used 10 model requests and 6,004 reported tokens.

After the GAIA scorer setup below, run the comparison tasks with a fresh output filename.

```sh
dotnet run --project src/SimpleAgent -- eval gaia --dataset examples/ocr/metadata.jsonl --output ocr-predictions.jsonl --limit 2 --max-requests 8 --no-web
```

### Find a paragraph or a labeled row in a Word document

The dispatch brief contains a collection cutoff under **Evening handover** and a crate manifest under **Packing list**. Ask about either section using the local attachment. [Sample Word document](examples/docx/dispatch-brief.docx)

```sh
dotnet run --project src/SimpleAgent -- ask --file examples/docx/dispatch-brief.docx --no-web "In the Packing list table of the attached dispatch brief, how many sealed crates are assigned to Elm Quay? Return only the number."
```

In the recorded run, `docx_find` first returned the packing instructions. A second lookup for `Elm Quay` returned **Table 1, row 3** under **Packing list**, including `Destination = Elm Quay | Sealed crates = 17 | Loading bay = C4`. The answer was **17**.

![Console showing the two Word lookups, the labeled Elm Quay row and the final answer of 17.](docs/docx-reader.png)

After the GAIA setup below, run the two labeled examples as one batch. Use a fresh predictions filename for each run. [Task manifest](examples/docx/metadata.jsonl)

```sh
dotnet run --project src/SimpleAgent -- eval gaia --dataset examples/docx/metadata.jsonl --output docx-answers.jsonl --limit 2 --max-requests 8 --no-web
```

| Task | v0.11.0 | v0.12.0 with `gpt-5.4-mini` | Model requests | Reported tokens |
| --- | --- | --- | ---: | ---: |
| Find the collection cutoff | Attachment rejected before the first request | Paragraph 4 under **Evening handover** gave **18:35**. | 2 | 983 |
| Find Elm Quay's crate count | Attachment rejected before the first request | The labeled row gave **17**. | 3 | 1,570 |

Both versions received the same 37,339-byte file and the same two questions. v0.11.0 applied its 32 KiB text limit and produced two empty predictions. The official scorer scored the original portfolio examples **0/2** on v0.11.0 and **2/2** on v0.12.0. The official Level 1 validation split was unavailable for this comparison.

### Select a Sunday timetable or open a yearly sales workbook

`interact_web_page` operates a visible select, button or tab and reads the resulting page. On the departures board it selected **Sunday**, found two York services and returned the later one at **22:36**, platform **4**. On the sales page it selected **2024**, opened the revealed workbook and read `Annual sales!A1:B5`. **Central** led with **478,250** in net sales, ahead of West at 462,150.

![Live console showing one of three page actions used to select 2024, the resulting XLSX link, the sheet and range read, and the final answer Central.](docs/interactive-web-reader.png)

Replay either recorded run from the repository root. Playback works offline without an API key or browser installation.

```sh
dotnet run --project src/SimpleAgent -- replay examples/interactive-web/sunday-york.jsonl
dotnet run --project src/SimpleAgent -- replay examples/interactive-web/annual-sales.jsonl
```

For live browsing, install the matching Playwright Chromium headless shell once after building. These PowerShell commands also prepare the browser-backed tests. On Linux, add `--with-deps` to install the browser's system dependencies. [Playwright browser installation](https://playwright.dev/dotnet/docs/browsers#install-browsers)

```powershell
dotnet build src/SimpleAgent -c Release
pwsh src/SimpleAgent/bin/Release/net10.0/playwright.ps1 install chromium --only-shell
dotnet test SimpleAgent.slnx -c Release --filter FullyQualifiedName~Interactive
```

To try the same questions with your API key, serve the contents of the sample site from a public HTTPS directory and enter its base URL below. The HTML, scripts, JSON and workbook must share that directory. [Sample site files](examples/interactive-web/site)

```powershell
$site = (Read-Host "Public HTTPS URL of the sample directory").TrimEnd('/')
dotnet run --project src/SimpleAgent -- ask "On $site/departures.html select Sunday. What time is the last train to York?"
dotnet run --project src/SimpleAgent -- ask "On $site/reports.html select 2024 and open that year's workbook. Which region had the highest annual sales?"
```

#### Comparison with v0.13.0

Both versions received identical questions and files. A fixture HTTP handler served the sample pages under the reserved `north-quay.example.org` address shown in the recording. The OpenAI requests were live on `gpt-5.4-mini`. Chromium executed the page scripts, and the spreadsheet reader opened the XLSX bytes. [Questions and reference answers](examples/interactive-web/metadata.jsonl)

| Task | v0.13.0 | v0.14.0 | Model requests, old → new | Reported tokens, old → new |
| --- | --- | --- | ---: | ---: |
| Last Sunday train to York | Static reader returned no Sunday departures. Answer `unavailable` | `Selected Day = Sunday` → `22:36 \| York \| 4` | 2 → 2 | 1,214 → 1,659 |
| Leading region in the 2024 workbook | Static reader found the year selector. Answer `unavailable` | `Selected Year = 2024` → `open_document` → `table_list` → `table_read` → `Central` | 3 → 5 | 1,926 → 14,289 |

The GAIA scorer marked **0/2** correct on v0.13.0 and **2/2** on v0.14.0 for these two original fixtures. Each successful run used **one of three** available page actions.

### Compare historical ticket prices

How much did a standard adult ticket to the Whitney increase between June 19, 2021 and December 4, 2025? The agent read the **Adults** entry in two archived copies of the museum's visitor page. The first listed **$25** and the second **$30**. The local calculator subtracted the two prices and returned **$5**. [June 2021 capture](https://arquivo.pt/noFrame/replay/20210619072739id_/https://whitney.org/visit) · [December 2025 capture](https://arquivo.pt/noFrame/replay/20251204160400id_/https://whitney.org/visit)

![Selected lines from the live Whitney run showing both UTC capture times, adult ticket prices and the local calculator subtracting 25 from 30.](docs/historical-web-reader.png)

Run both [portfolio tasks](examples/historical-web/metadata.jsonl) from the repository root with fresh output filenames.

```powershell
$env:SimpleAgent__Model = 'gpt-5.4-mini'
$env:SimpleAgent__MaxTurns = '5'
dotnet run --project src/SimpleAgent -- eval gaia --dataset examples/historical-web/metadata.jsonl --limit 2 --max-requests 10 --output archive-web-answers.jsonl --report archive-web-metrics.jsonl
```

#### Comparison with v0.22.0

Each release ran both questions once with identical prompts, web access, model and limits. The official scorer accepted **0/2 on v0.22.0** and **2/2 on v0.23.0** for these two locally authored tasks.

| Task | v0.22.0 prediction | v0.23.0 prediction | Model turns, old → new | Responses tokens, old → new |
| --- | --- | --- | ---: | ---: |
| Who held the Andrew W. Mellon Director role in the Smithsonian museum's June 2021 leadership snapshot? | unavailable | Kevin Young | 2 → 2 | 6,884 → 2,514 |
| How many dollars did Whitney adult admission increase between the two snapshots? | Empty prediction | 5 | 2 → 3 | 6,664 → 8,524 |

On the leadership task the baseline tried a page read and hosted search. The new reader returned the name and title together from the June 3 capture. On the ticket task the baseline read the current visitor page twice and ended with unresolved year checks. The new run completed two archive reads and one calculator call. All three live captures came from Arquivo.pt. The offline suite also exercises Internet Archive fallback and rejection of a mismatched replay date. [Smithsonian leadership capture](https://arquivo.pt/noFrame/replay/20210603023041id_/https://nmaahc.si.edu/about/leadership)

### Read an HTML table row or follow a workbook link

Give the agent the page URL and describe the row or link you want. These two examples start with the publication page as the only input.

```sh
dotnet run --project src/SimpleAgent -- ask "On https://www.w3.org/WAI/tutorials/tables/one-header/ read the concert table row for The Obelisks. What date and venue are listed? Return the date and venue."
dotnet run --project src/SimpleAgent -- ask "On https://learn.microsoft.com/en-us/power-bi/create-reports/sample-financial-download find the Financial Sample Excel workbook download link, then open the workbook and read Sheet1!E12. Return the cell value."
```

In the first run, `read_web_page` returned `Date = 24 March | Event = The Obelisks | Venue = West Wing`. In the second, it found the workbook link under “Download it directly”. The trace shows that same URL going into `open_document`, followed by `table_read` on handle `web1`, sheet `Sheet1`, range `E12`. The cell returned `2470`. [W3C concert table](https://www.w3.org/WAI/tutorials/tables/one-header/) · [Microsoft workbook download page](https://learn.microsoft.com/en-us/power-bi/create-reports/sample-financial-download)

![Live console showing the workbook link found in HTML, the document opened after a redirect, and Sheet1!E12 returning 2470.](docs/web-page-reader.png)

#### Comparison with v0.10.0

Each build received each question once, using `gpt-5.4-mini`, web access and a five-turn ceiling. The expected answers were checked against the published HTML row and the saved value in the XLSX file.

| Task | Version | Observed tools and answer | Model turns | Reported tokens |
| --- | --- | --- | ---: | ---: |
| Concert row | v0.10.0 | Hosted web search returned **24 March, West Wing**. | 1 | 7,813 |
| Concert row | v0.11.0 | `read_web_page` returned the labeled row. Answer **24 March, West Wing**. | 2 | 1,050 |
| Workbook cell | v0.10.0 | Hosted web search found a download URL. The model ended the run without opening the workbook or verifying E12. | 1 | 9,085 |
| Workbook cell | v0.11.0 | `read_web_page` → `open_document` → `table_read`. Answer **2470**. | 4 | 7,288 |

Replay either v0.11.0 run offline, including its original tool arguments and results.

```sh
dotnet run --project src/SimpleAgent -- replay examples/web-pages/row.jsonl
dotnet run --project src/SimpleAgent -- replay examples/web-pages/xlsx.jsonl
```

### Read a public PDF or Excel workbook by URL

Paste a direct HTTPS document link into the question. For example, read one physical cell in the pandas test workbook.

```sh
dotnet run --project src/SimpleAgent -- ask "In the workbook at https://raw.githubusercontent.com/pandas-dev/pandas/v2.2.3/pandas/tests/io/data/excel/test1.xlsx what is the value of Sheet1!E3 rounded to four decimal places? Use the workbook as evidence. If you cannot verify it, say so."
```

The trace shows `open_document` returning handle `web1` for the four-sheet workbook. On the next turn, `table_read` requests `E3` on `Sheet1` and returns `{"E3":"0.212549316967"}`. The final answer is **0.2125**. [Workbook used in the run](https://raw.githubusercontent.com/pandas-dev/pandas/v2.2.3/pandas/tests/io/data/excel/test1.xlsx)

![Live console showing the HTTPS workbook download, the read of Sheet1!E3, the exact cell value and the rounded answer.](docs/web-document-reader.png)

The PDF example asks for a table entry and its physical page.

```sh
dotnet run --project src/SimpleAgent -- ask "In the PDF at https://www.w3.org/WAI/WCAG21/working-examples/pdf-table/table.pdf how many ballots were completed in the Mobility row, and on which physical page? Use the document as evidence. If you cannot verify it, say so."
```

#### Comparison with v0.9.0

Both builds received the questions above with web access enabled, no local attachment, the same `gpt-5.4-mini` model and a five-turn ceiling. The PDF is 66,887 bytes and the workbook is 12,074 bytes. The expected answers were checked against the W3C table and the workbook's saved E3 value. [W3C source PDF](https://www.w3.org/WAI/WCAG21/working-examples/pdf-table/table.pdf)

| Task | Version | Observed tools and answer | Model turns | Reported tokens |
| --- | --- | --- | ---: | ---: |
| PDF, Mobility row | v0.9.0 | Hosted web search found **3 completed ballots, page 1**. | 1 | 5,175 |
| PDF, Mobility row | v0.10.0 | `open_document` → `pdf_search` → `pdf_read_page`. The reader rejected page 0, then returned page 1. Answer **3 completed ballots, page 1**. | 5 | 16,401 |
| XLSX, Sheet1!E3 | v0.9.0 | Hosted web search attempted to open the workbook. The model reported that it could not verify the cell. | 1 | 4,914 |
| XLSX, Sheet1!E3 | v0.10.0 | `open_document` → `table_read`. Answer **0.2125**. | 3 | 6,254 |

Replay the two recorded v0.10.0 runs offline without an API key or another download.

```sh
dotnet run --project src/SimpleAgent -- replay examples/web-documents/pdf.jsonl
dotnet run --project src/SimpleAgent -- replay examples/web-documents/xlsx.jsonl
```

### Calculate an order total from a voice note

The bundled MP3 contains a short, locally synthesized English order. The question leaves both the quantity and the price in the recording. [Listen to the voice note](examples/audio/order-note.mp3)

```sh
dotnet run --project src/SimpleAgent -- ask --file examples/audio/order-note.mp3 --no-web "What is the total cost of the order in this voice note? Use the calculator and give the total in euros."
```

In this live run, `transcribe_audio` sent the 6.984-second note to `gpt-transcribe` once. The transcript said “We ordered seven boxes. Each box costs twelve euros and fifty cents.” The next turn called `calculator` with `multiply`, `7` and `12.5`. It returned **€87.50**. Three Responses API turns used 903 reported tokens. Audio transcription was a separate request.

![Live console showing one OpenAI transcription, its text, and the local calculator multiplying 7 by 12.5.](docs/audio-transcription.png)

To watch the same run offline without an API key:

```sh
dotnet run --project src/SimpleAgent -- replay examples/audio/run.jsonl
```

## Evaluate a GAIA split

The `eval gaia` command accepts the official local `metadata.parquet` or legacy `metadata.jsonl`, with attachments beside the manifest under their original `file_name`. Obtain the split through your own authorized account. Keep benchmark files and submissions outside the public repository. [GAIA dataset and access conditions](https://huggingface.co/datasets/gaia-benchmark/GAIA)

Evaluation uses Python 3 on PATH for the upstream scorer and Parquet reader. From the repository root, prepare an environment once. Keep it activated when running the CLI.

```powershell
python -m venv .venv
.\.venv\Scripts\Activate.ps1
python -m pip install numpy pyarrow
python -I src/SimpleAgent/Evaluation/gaia_bridge.py prepare
```

Preparation caches a checksum-verified revision of the official scorer in the user's home directory. Ordinary `ask` and `demo` commands run entirely on .NET. [Official scoring implementation](https://huggingface.co/spaces/gaia-benchmark/leaderboard/blob/9f133d71362e77b3539f1514f31b9c101a545fec/scorer.py)

```powershell
dotnet run --project src/SimpleAgent -- eval gaia --dataset C:\data\GAIA\2023\validation\metadata.parquet --limit 2 --max-requests 8 --output gaia-answers.jsonl
```

Each task starts a fresh model conversation. The default limits are two tasks and eight outbound OpenAI requests for the entire batch. An audio transcription consumes one of those requests. Each Responses API request can consume up to 1,024 output tokens and one hosted tool call. Use `--no-web` for attachment-only tasks. To select particular tasks, repeat `--id ID` and set `--limit` at least as large as the number of IDs. A request cap controls attempts; the monetary cost depends on input, output and hosted tools.

The trace stays in the console. Each completed prediction is flushed to a **new** UTF-8 JSONL file with fields `task_id` and `model_answer`. Choose a fresh output path for each run. By default, the official scorer checks labeled answers locally after the batch. Hidden test answers remain unscored. Reference answers and annotator metadata are kept out of model requests. An unreadable supported attachment or a per-task turn limit produces an empty prediction for that task. Cancellation or an exhausted batch request budget preserves previously written rows.

### Inspect a GAIA evaluation report

Pass `--report` with a fresh JSONL filename to see how each task reached its answer. The submission and report have separate paths. This example evaluates the rack audit with the same eight-turn budget used in the range comparison.

```powershell
$env:SimpleAgent__MaxTurns = '8'
dotnet run --project src/SimpleAgent -- eval gaia --dataset examples/table-range-hints/metadata.jsonl --limit 1 --max-requests 8 --no-web --output predictions.jsonl --report metrics.jsonl
Get-Content metrics.jsonl | ForEach-Object { $_ | ConvertFrom-Json } | Format-Table task_id,status,correct,model_turns,response_tokens,tool_errors
```

With reporting enabled, the official scorer grades each labeled prediction locally. Each task gets a console summary and a flushed JSONL row. The `tools` array records the turn, name, source, status and any local error for each call. It includes hosted web searches reported in completed Responses and local tools that actually started. A tool request still pending on the final allowed turn does not count as an execution. The report uses the same model exchanges as the submission.

| Report field | How to read it |
| --- | --- |
| `status`, `correct` | Execution and scoring are independent. A completed answer can be incorrect. Hidden labels or interrupted tasks have `correct: null`. If local grading fails, `scoring_error` records why. |
| `started_turns`, `model_turns` | Model turns started and responses completed. A request blocked by the shared budget can start a turn without completing one. |
| `response_tokens` | Sum of reported Responses API tokens. A task that fails before its first turn reports zero. Missing usage or an unfinished turn yields `null`. Transcription and hosted tool fees are outside this metric. |
| `tool_errors`, `tools` | Count of failed or incomplete calls and their ordered details. A successful answer can include a recovered tool error. |
| `model_answer`, `error` | The submitted prediction and any task-level failure message. An interrupted task has a null answer in the report and no submission row. |

In an offline transport test, the agent used hosted search, called the calculator with an invalid operation and retried successfully. Its report showed three completed model turns, 21 fixture tokens and one tool error. Enabling the report produced identical request payloads and an identical submission file. A separate CLI check with a missing attachment exercised the official scorer. Its summary distinguishes an input failure from a tool error:

```text
Eval · missing-attachment · failed · incorrect · 0 turns · 0 Responses tokens · 0 tool errors · no tools
```

### Preserve the requested answer format

In evaluation mode the agent follows the question's field order, units, sign and decimal precision in its final response. A percentage change includes the percent symbol unless the question requests otherwise. A count is a bare number. The submission contains the model's answer. The answer key stays with the scorer.

We ran each task once per release with `gpt-5.4-mini`, web search disabled and a cap of eight requests per task. The two portfolio fixtures and the official scorer were identical in both runs.

| Task | v0.17.0 prediction | v0.18.0 prediction | Model requests, old → new | Reported tokens, old → new |
| --- | --- | --- | ---: | ---: |
| Region and steepest signed decline, one decimal place | `Vale,-35.1` | `Vale,-35.1%` | 3 → 3 | 3,503 → 4,072 |
| Number of shipments eligible for compensation | `3` | `3` | 7 → 7 | 9,604 → 8,994 |

The score on these two examples rose from **1/2 to 2/2**. The second release used the existing final model turn. To reproduce the check in PowerShell, activate the GAIA environment above and choose a fresh output filename on each release.

```powershell
$env:SimpleAgent__MaxTurns = '8'
dotnet run --project src/SimpleAgent -- eval gaia --dataset examples/data-analysis/metadata.jsonl --id regional-percent-decline --limit 1 --max-requests 8 --no-web --output decline.jsonl
dotnet run --project src/SimpleAgent -- eval gaia --dataset examples/archive-reader/metadata.jsonl --id archive-delay-claims --limit 1 --max-requests 8 --no-web --output count.jsonl
```

## Export and replay an ECB trip budget

Give `ask` a new Markdown filename with `--out`. This makes the local `write_report` function available to the model. The trace shows the call and a receipt with the filename and UTF-8 byte count. The model supplies the content. The command line selects the destination. Reports are limited to 32 KiB and published atomically in an existing directory. Choose a fresh filename for each run.

```sh
dotnet run --project src/SimpleAgent -- ask --out trip-budget.md --record run.jsonl "I have 375 EUR for a trip to Japan. Look up the latest published EUR/JPY reference rate on the ECB website. Use the local calculator for the conversion, then save a short Markdown report with the rate date, exact amount and ECB source URL. Summarize the result in one sentence."
```

Replay the bundled recording from the repository root, even on a machine without an API key. To replay your own run, replace the example path with `run.jsonl`.

```sh
dotnet run --project src/SimpleAgent -- replay examples/ecb-trip/run.jsonl
```

In the recorded run, hosted web search found the ECB reference rate for **8 December 2026**. The local calculator multiplied 375 by 174.25 and returned **65,343.75 JPY**. Then `write_report` saved the 320-byte Markdown report with the dated rate and source. The live run used one hosted search, two local calls and 25,964 reported tokens across three model requests. [Exported report](examples/ecb-trip/trip-budget.md) · [ECB yen rate history](https://www.ecb.europa.eu/stats/policy_and_exchange_rates/euro_reference_exchange_rates/html/eurofxref-graph-jpy.en.html)

![Offline console replay of the ECB lookup, calculator arguments and result, Markdown export receipt and recorded token total.](docs/ecb-trip-replay.png)

`--record` saves a completed run to a fresh UTF-8 JSONL file, up to 4 MiB. It records the question, model name, timestamps, displayed tool arguments and result previews, final answer, source links and original usage. Tool previews are capped at 180 characters plus the truncation marker. Share the file only if you intend to share that visible content. The recording format omits HTTP headers and image payloads. [Example recording](examples/ecb-trip/run.jsonl)

Playback reads only the recording and renders the events in order. It works offline after the initial restore or publish. Interactive playback shortens long pauses and keeps the original timestamps on screen. Use `--plain` for immediate text output. The footer shows the original run’s totals. Playback makes zero API requests and leaves the exported report untouched.

## Commands and tools

| Command or flag | Behavior |
| --- | --- |
| `demo` | Runs the fixed offline example through the same HTTP response parser, tool dispatcher and terminal renderer as a live task. |
| `ask "question"` | Starts a fresh live session. OpenAI chooses among the tools advertised for this run. |
| `--clarify` | Lets the model ask one question and read the user's reply from stdin during `ask`. |
| `--out file.md` | Enables `write_report` for this live task and selects the output filename. |
| `--record run.jsonl` | Saves the visible trace of a completed live task. |
| `replay run.jsonl [--plain]` | Plays a saved trace offline without a key. |
| `--file path` | Selects one attachment. Text, Markdown and JSON support 32 KiB. CSV, XLSX and ZIP support 4 MiB. DOCX, PNG, JPEG and PDF support 2 MiB. WAV and MP3 voice notes support 12 MiB and up to 30 seconds. |
| `--no-web` | Disables Wikidata lookups, hosted web search, live and archived page reads, and document downloads for the task. |
| `--plain` | Disables color, animation and replay pacing. Redirecting standard output or setting `NO_COLOR` also enables plain mode. |
| `--help` | Prints usage and exits. Running without arguments also shows help. |
| `Ctrl+C` | Cancels the active run and its in-flight request. |

**Web search** runs on OpenAI. Each search-enabled model turn allows up to three hosted calls so the agent can change its query or consult another source. If the provider reports only failed or incomplete searches and returns no answer or local call, the runner retries once when another tool-enabled turn is available. The timeline shows the provider's search events and the retry. The answer preserves inline citations and lists the sources returned by the API. [OpenAI web search](https://developers.openai.com/api/docs/guides/tools-web-search)

**Interactive page reader** opens public HTTPS pages in a fresh browser session for each task. A call can inspect the page or supply an ordered batch of clicks and selections. A successful or failed attempt consumes one of three actions for that page. Reading evidence costs zero actions. Batches that exceed the remaining allowance fail before the first action. Fragment changes and redirect aliases share page state. Query variants of the same final path share its action allowance. The reader retains at most three pages per task and returns up to 2,048 characters of controls, visible passages, matching table rows and link destinations per call.

Chromium runs in an isolated context. The existing public HTTPS client supplies the document and same-origin scripts, stylesheets and read-only fetches. Resource requests are limited to GET, 512 KiB per response, 24 requests and 2 MiB delivered per page. Navigation to other documents, third-party resources, service workers, WebSockets and form submission are blocked. A revealed download goes through the existing document reader with its own limits. The live comparison ran on Windows x64. The browser starts on the first interactive read.

**Historical page reader** accepts `read_archived_page(url, from, to, find)`. Both dates use `YYYY-MM-DD` and include the whole UTC day. Use the same date twice for a single day. Supply the original public HTTPS URL and a visible label. The tool queries the Arquivo.pt CDX index first and tries the Internet Archive Wayback index when the first service cannot supply the evidence. It inspects up to eight index rows per service and requires an exact original URL, an in-period timestamp and a successful HTML capture. The raw replay must return HTTP 200 and a matching `Memento-Datetime`. Unavailable evidence returns a tool error. [Arquivo.pt API](https://arquivo.pt/api) · [Wayback CDX API](https://github.com/internetarchive/wayback/blob/master/wayback-cdx-server/README.md)

Historical and static HTML reads share three attempts per task. Each archive lookup has a 20-second deadline across providers, with up to 15 seconds per service. The index is limited to 32 KiB and the HTML body to 512 KiB. Only the matching excerpt (up to 2,048 characters), original address, capture timestamp and replay citation go back to the model. The console records the UTC capture time and evidence as separate lines.

**HTML page reader** uses `read_web_page(url, find)` to locate a phrase of up to 120 characters. It parses static HTML locally with AngleSharp. The excerpt includes the section heading and the matching passage, row or link. Simple tables with one top header row retain column labels. Tables with merged cells return the row's cell texts in order. Relative links resolve against the final page URL and any HTML base address. JavaScript and external page resources are not loaded.

The reader shares the public HTTPS address checks, redirect policy and deadline of `open_document`. Each task allows three page-read attempts. An uncompressed HTML response can contain up to 512 KiB, and each read returns up to 2,048 characters of evidence. A workbook linked from the excerpt uses the existing document and spreadsheet limits.

**Archive tools** work with one local ZIP. `archive_list` returns the case-sensitive paths, declared sizes and supported types. `archive_open` opens a selected TXT, Markdown, JSON, text PDF, CSV or XLSX in memory. On the next turn, pass its handle (such as `zip1`) to `read_file`, `json_list`, the PDF tools or the table tools. Opening the same member again reuses the handle. The archive can contain up to 32 entries and 8 MiB of expanded data. A task may open six distinct files. Each member also keeps its file type's existing reader limits. Nested archives and encrypted inputs are unsupported.

**Web document reader** fetches public HTTPS PDFs, UTF-8 CSVs and XLSX workbooks in the console process. A direct link ending in `.pdf`, `.csv` or `.xlsx` selects `open_document` on the first turn. The model can also open a document link it finds during research. A download endpoint can identify its format through its media type or suggested filename. The tool returns the final URL, a handle such as `web1` and the page or sheet count. Subsequent PDF and table calls select a handle. The original `--file` attachment is available as `local` when both sources are present.

Downloads use a separate HTTP client with no API credentials, cookies or proxy. The client checks every redirect, resolves the host to public addresses and connects to one of the checked addresses. Each download has a 20-second deadline and a four-redirect limit. A task keeps up to three distinct parsed documents in memory. Reopening a cached URL reuses its snapshot. The PDF limit is 2 MiB and the CSV/XLSX limit is 4 MiB, including for streamed responses of unknown length. All PDF excerpts share the task's 4,096-character allowance. Workbook expansion, cell, range and result limits apply to downloaded sheets. The API receives excerpts and tool results. The GAIA request counter counts calls to OpenAI, including subsequent model turns.

**Calculator** takes an operation (`add`, `subtract`, `multiply`, `divide`) and two .NET decimal operands. Invalid input, overflow and division by zero return a tool error that the model can correct on a subsequent turn.

**File reader** snapshots the user-selected file before the first turn and advertises its basename. The function takes no path argument. Calling it sends the full validated text back to the model. The trace shows up to 180 characters of each argument or result preview. Small UTF-8 CSV files also retain this raw text view.

**Word reader** parses the main body of a local `.docx` before the first model request. `docx_find(query, occurrence)` searches paragraphs, table rows and their nearest preceding heading. It matches literal text without case or whitespace differences. Occurrences start at 1. Each result includes the match count and a paragraph number or table and row numbers. In a regular table the first row supplies column labels if they are nonempty and unique. Merged or irregular rows return their cell values in order. The reader uses saved text and field results. Headers, footers, footnotes, embedded images and legacy `.doc` files are outside its scope. [Open XML SDK](https://github.com/dotnet/Open-XML-SDK)

The package limits are 2 MiB on disk, 16 MiB expanded, 512 ZIP entries and 4,194,304 XML characters per parsed part. The local index allows up to 4,096 passages and 200,000 characters including headings and locations. A query supports up to 120 characters. The API receives at most 1,200 characters per lookup and 4,096 characters of DOCX results across the task.

**PDF tools** extract selectable text locally with PdfPig. Inputs are limited to 2 MiB, 32 physical pages and 200,000 extracted characters. The local parser rejects encrypted documents. Local scans can use OCR. PDFs opened by HTTPS still require selectable text. Search is case-insensitive and treats consecutive whitespace as one space. It returns up to three matching pages, with at most 180 characters of context each. Page reads return up to 1,200 characters and a continuation offset for longer pages. Page numbers start at 1 and offsets start at 0. Across a task the combined PDF results, including headers, can contain up to 4,096 characters. The API receives the requested excerpts. The PDF bytes and embedded images stay on the machine. [PdfPig text extraction](https://github.com/UglyToad/PdfPig#reading-text-from-a-pdf)

**Voice notes** support MP3 and integer PCM WAV, mono or stereo, sampled at 8–48 kHz. The reader decodes locally, measures the sample frames and rejects audio over 30 seconds before contacting OpenAI. Exactly 30 seconds is accepted. When the model calls `transcribe_audio`, the tool uploads only the decoded audio as a mono WAV to `/v1/audio/transcriptions`. Only the transcript is returned to the reasoning model. Once an upload is attempted, every later transcription call in that task returns a tool error, including after a timeout or provider failure. A new task has its own allowance. Trace recordings include the displayed transcript preview. [OpenAI file transcription](https://developers.openai.com/api/docs/guides/speech-to-text)

**Local OCR** reads one physical PDF page or an original-resolution PNG or JPEG with Tesseract. Use page 1 for an image. An optional crop takes integer percentages measured from the top left of the upright picture (`left`, `top`, `width`, `height`). PDFium renders only the selected page at up to 2,000 pixels per side. The existing PDF and image input limits apply. Each task allows two recognition attempts and each result includes up to 12 lines and 1,200 characters of recognized text, plus its source header. A clipped excerpt is labeled in the trace. The OCR call sends only that text to the model. The separate `inspect_image` tool can still supply one preview when selected.

NuGet restore supplies the English language data and native OCR packages. The release was exercised on Windows x64 with the Visual C++ runtime. For Linux and macOS, install the matching native dependencies described by the wrapper before running OCR. [TesseractOCR runtime setup](https://github.com/Sicos1977/TesseractOCR/blob/cda2ff66d7f1df87f7dfd391cbc6a131dc603447/README.md#linux-native-libraries) · [English language data](https://www.nuget.org/packages/Tesseract.Data.English/4.0.0)

**Image inspection** validates PNG and JPEG locally before the first API call. The input limits are 2 MiB, 4 million pixels and 4,096 pixels per side. The reader applies image orientation, fits the first frame within 512 by 512 pixels and exports a metadata-free JPEG of at most 96 KiB. Only an actual `inspect_image` call submits those pixels, once per task, with `detail: low`. The console logs the preview dimensions and encoded size. Later model turns can still incur context charges. [OpenAI image inputs](https://developers.openai.com/api/docs/guides/images-vision)

**Spreadsheet tools** run locally on a snapshot of the selected file. `table_list` reports sheet names, dimensions, the physical A1 range and a `headers` array with the values from physical row 1 in column order. The bundled dispatch CSV produces this listing. [Sample CSV](examples/gaia-tables/dispatch.csv)

```json
[{"sheet":"CSV","rows":7,"columns":4,"range":"A1:D7","headers":["Region","Status","Units","Note"]}]
```

Blank and repeated values keep their positions. Each sheet can return up to 200 headers within the shared 16,000-character result limit. If the array is shorter than `columns`, use `table_read` for the remaining cells. When sheet metadata alone fills the budget, the listing can omit `headers` and, if necessary, the range to keep the sheet names and dimensions visible. Empty sheets have a null range. For a sheet with a title in row 1, use `table_read` to locate the header row before choosing a query range.

`table_read` returns an A1 rectangle of up to 200 cells. `table_query` uses the first row of a selected rectangle as headers, combines column filters with AND and optionally groups an aggregate by one column. Supported operations are count, sum, min, max and average. Headers are matched case-insensitively. Numeric aggregates ignore empty cells and report nonnumeric values. Results include the scanned and matched row counts.

**Table joins** use `table_join` for an inner join of two header-based ranges in local, downloaded or archived sheets. Supply the document, sheet, range, key header and up to eight columns to keep on each side. The output includes `key` plus qualified headers such as `left.DeliveredOn` and `right.Carrier`. Keys match as case-sensitive text after trimming. Repeated left keys retain every matching row in file order. A duplicate right key or a nonempty record with a missing key produces a tool error. The trace reports matched rows, unmatched left records and unused right records.

A null `query` previews up to ten matching rows and reports whether more exist. A query applies the same filters and aggregates as `table_query` to all matching rows. The intermediate table is limited to 50,000 cells including headers. Results use the existing 16,000-character limit.

A CSV has one sheet named `CSV`. XLSX uses its saved cell values, including cached formula results, and date cells are exposed in ISO format. Workbook limits are 64 sheets, 500,000 cells and 32 MiB of expanded XLSX data. Each table output is capped at 16,000 characters. A smaller range or more selective filter can reduce it.

**JSON record arrays** are available for standalone UTF-8 `.json` files and opened JSON members of a ZIP, up to 32 KiB each. `json_list` reports the exact array path, record count, field count and field names. It includes nonempty arrays of objects with at least one field, located at the root or below object properties. The root is `$`. Paths are case-sensitive and use `/` between keys. A literal `~` in a key becomes `~0` and a literal `/` becomes `~1`. Pass the listed path as `sheet` to `data_query`, use the source's document handle and select `range: null` for the whole array.

Each object contributes one row. The header includes fields from all records in first-seen order. Strings keep their decoded values, numbers and booleans keep their JSON spelling, and nested arrays or objects inside a record remain JSON text in that cell. SQL treats a missing field, JSON null and an empty string as NULL. The index allows 16 arrays, depth 32, paths of up to 128 characters, 64 fields per array and 20,000 cells across all arrays including headers. JSON keys must be unique within an object, and SQL column names must be printable, trimmed and distinct ignoring case. The 16,000-character listing budget can shorten the field list. `field_count` gives its full size.

`read_file` can still return the original text for scalar metadata, an unsupported layout or a parse diagnostic. This sends the full text to the model. The JSON listing and SQL tools return only metadata and query results.

**Worksheet SQL** uses `data_query(sources, sql)` with one to three sheet ranges from local attachments, opened downloads or opened ZIP members. In source order, the ranges become `t1`, `t2` and `t3` in a fresh in-memory SQLite database. A null range selects the whole sheet. The first selected row supplies trimmed, unique column names. Input cells use TEXT to preserve identifiers such as `0001`. Empty cells become SQL NULL. Use `CAST` for numeric ordering or comparisons.

Queries support joins, ordinary common table expressions, aggregates, date functions and window functions. SQLite authorizes reads of the selected tables and a limited set of functions. Each call accepts a single read-only statement of up to 4,096 characters, 20,000 input cells total and 64 columns per source or result. The query has a two-second execution budget and a two-million-instruction cap checked every 1,000 SQLite instructions. The model receives column names, up to 25 rows and a truncation flag. Results above the shared 16,000-character JSON limit return a recoverable error. Use fewer columns or aggregate further. [SQLite authorizer](https://www.sqlite.org/c3ref/set_authorizer.html) · [SQLite progress handler](https://www.sqlite.org/c3ref/progress_handler.html)

**Comparing tables** uses `table_compare` with two inputs. Each selects a document handle (`local` or an opened web spreadsheet), a sheet, a header-based A1 range or the whole sheet, a key column and a numeric value column. The tool matches trimmed, case-sensitive keys and returns the first 1–10 rows sorted by signed change, with ordinal key order for ties. Choose absolute units (`right - left`) or percentage change (`100 × (right - left) / left`) and ascending or descending order. The result reports unmatched keys as counts, skips zero baselines in percentage rankings and includes the original cell addresses. Duplicate keys, missing keys in populated rows and nonnumeric matched values produce recoverable tool errors. The same 16,000-character table result limit applies.

## Reading the timeline

`Available tools` lists the tools enabled at the start of the task. After a successful download, the model receives the PDF or table functions for the parsed format. For a supplied page or supported document link, the initial turn offers the local readers. Hosted search is also omitted from the turn immediately after a successful page read or document open. Below `Model answer`, each `Calculator` row shows an operation the local calculator actually executed, such as `4 × 2 = 8`, or a failed attempt. `Calculator  Not called` means the model returned its answer without invoking the local calculator, even if its answer contains an equation.

The left column measures seconds from the start of the trace. A diamond opens a model turn or local function. Indented rows show the observed events, arguments and results. Model rows carry response IDs and request durations. Function rows carry call IDs so a result can be matched to the request that produced it. The terminal keeps completed rows visible while a spinner marks the active request. With `--clarify`, the trace stays static so you can type a reply.

One task can span several model turns. On each turn the client posts to `https://api.openai.com/v1/responses` with streaming enabled. It reads server-sent events until a terminal event arrives. For a completed response containing local function calls, it executes each call and posts the outputs together with their original `call_id` values and `previous_response_id`. When the response contains an answer and no pending calls, the run ends. [Function calling](https://developers.openai.com/api/docs/guides/function-calling) · [Streaming events](https://developers.openai.com/api/docs/guides/streaming-responses)

Live requests set `store: true` so OpenAI can continue the previous response. The question, any invoked file contents and subsequent tool outputs become part of the API session. The utility writes its trace to standard output. Redirect it to keep a local transcript. [OpenAI conversation state and storage](https://developers.openai.com/api/docs/guides/conversation-state)

## Configuration and limits

| Environment variable | Default | Meaning |
| --- | --- | --- |
| `OPENAI_API_KEY` | Required for `ask` | OpenAI project key. The demo uses an in-memory replay transport. |
| `SimpleAgent__Model` | `gpt-5.4-mini` | Responses model ID. Live runs need function calling, image input for pictures and hosted web search when enabled. |
| `SimpleAgent__TranscriptionModel` | `gpt-transcribe` | Audio model for a voice note. Uses the same project key. |
| `SimpleAgent__MaxTurns` | `6` | Maximum model requests per task, from 1 to 20. The last request is reserved for the answer. |
| `SimpleAgent__TimeoutSeconds` | `120` | Deadline for each Responses or transcription request, including the response body, from 1 to 600 seconds. |

The model sees how many turns remain, including the current request, and can answer early. On the final turn it receives the preceding tool results and answers with all tools disabled. With `SimpleAgent__MaxTurns=1`, it answers the original question directly. The GAIA batch request cap is separate.

Each Responses API request allows up to 1,024 output tokens. Earlier turns allow one hosted tool call per request. The footer sums Responses API token usage. Audio transcription is billed separately. Hosted tool fees can apply separately. [Default model capabilities](https://developers.openai.com/api/docs/models/gpt-5.4-mini) · [OpenAI API pricing](https://developers.openai.com/api/docs/pricing)

| Exit code | Meaning |
| --- | --- |
| `0` | Answer delivered, demo completed or help displayed. |
| `1` | Run failure, such as a timeout, unreadable file, interrupted stream, API error or exhausted turn limit. |
| `2` | Invalid arguments or settings, including a missing key. |
| `130` | User cancellation. |

An HTTP 401 points to the key. An HTTP 429 points to quota or rate limits. A truncated stream or incomplete response fails the run. The agent does not automatically resubmit failed requests.

## Build and verification

In Visual Studio 2026 with the .NET 10 SDK installed, open `SimpleAgent.slnx`, let the initial NuGet restore finish, then choose **Build → Rebuild Solution**. This restores the compiler API for the repository analyzer along with the application dependencies. For a fresh checkout built with `devenv.com /Rebuild`, run `dotnet restore SimpleAgent.slnx` first. Visual Studio's MSBuild also supports restore and rebuild together with `MSBuild.exe SimpleAgent.slnx -restore -t:Rebuild -p:Configuration=Release`. [NuGet package restore](https://learn.microsoft.com/en-us/nuget/consume-packages/package-restore)

```sh
dotnet build SimpleAgent.slnx -c Release
dotnet test SimpleAgent.slnx -c Release --no-build
pwsh -NoProfile -File build/verify-rules.ps1
dotnet publish src/SimpleAgent -c Release -o ./bin/publish
dotnet ./bin/publish/SimpleAgent.dll demo
```

In a Visual Studio Developer PowerShell, run `./build/verify-rules.ps1 -MSBuildPath (Get-Command MSBuild.exe).Source` to exercise the same compiler checks with Visual Studio's MSBuild.

The published application is framework-dependent and runs with the .NET 10 runtime. The test suite uses an in-memory HTTP transport. It covers streamed responses, continuation IDs, multiple function calls, tool recovery, cancellation, limits, attachment validation, arithmetic, API failures and the offline replay.

### Test coverage

Install the Chromium headless shell as shown in the interactive page example, then run the offline suite with the same Coverlet settings used for the release. The test runner prints the path to its Cobertura XML report.

```sh
dotnet test SimpleAgent.slnx -c Release --settings tests/coverage.runsettings --results-directory ./obj/coverage
```

| Runtime code | Tests passed | Lines covered | Branches covered |
| --- | ---: | ---: | ---: |
| v0.1.3 baseline | 21 | 298 / 391 (76.2%) | 192 / 260 (73.8%) |
| v0.2.0 | 56 | 564 / 578 (97.6%) | 285 / 303 (94.1%) |
| v0.4.0 | 85 | 902 / 976 (92.4%) | 592 / 666 (88.9%) |
| v0.6.0 | 101 | 1,079 / 1,165 (92.6%) | 787 / 892 (88.2%) |
| v0.8.0 | 115 | 1,241 / 1,334 (93.0%) | 906 / 1,024 (88.5%) |
| v0.9.0 | 128 | 1,380 / 1,485 (92.9%) | 996 / 1,131 (88.1%) |
| v0.10.0 | 166 | 1,584 / 1,706 (92.8%) | 1,198 / 1,353 (88.5%) |
| v0.11.0 | 183 | 1,727 / 1,851 (93.3%) | 1,399 / 1,591 (87.9%) |
| v0.12.0 | 194 | 1,872 / 2,001 (93.6%) | 1,590 / 1,817 (87.5%) |
| v0.13.0 | 199 | 2,032 / 2,173 (93.5%) | 1,705 / 1,954 (87.3%) |
| v0.14.0 | 205 | 2,267 / 2,435 (93.1%) | 1,837 / 2,113 (86.9%) |
| v0.14.2 | 214 | 2,357 / 2,527 (93.3%) | 1,827 / 2,095 (87.2%) |
| v0.15.0 | 219 | 2,487 / 2,661 (93.5%) | 1,883 / 2,159 (87.2%) |
| v0.16.0 | 229 | 2,646 / 2,843 (93.1%) | 2,056 / 2,371 (86.7%) |
| v0.17.0 | 232 | 2,665 / 2,862 (93.1%) | 2,067 / 2,381 (86.8%) |
| v0.19.0 | 239 | 2,783 / 2,980 (93.4%) | 2,105 / 2,421 (86.9%) |
| v0.20.0 | 240 | 2,795 / 2,992 (93.4%) | 2,112 / 2,429 (86.9%) |
| v0.21.0 | 246 | 2,906 / 3,103 (93.7%) | 2,176 / 2,495 (87.2%) |
| v0.22.0 | 254 | 3,021 / 3,222 (93.8%) | 2,264 / 2,585 (87.6%) |
| v0.23.0 | 264 | 3,158 / 3,371 (93.7%) | 2,349 / 2,686 (87.5%) |
| v0.24.0 | 284 | 3,335 / 3,550 (93.9%) | 2,455 / 2,798 (87.7%) |
| v0.25.0 | 299 | 3,462 / 3,678 (94.1%) | 2,574 / 2,926 (88.0%) |
| v0.26.0 | 313 | 3,551 / 3,771 (94.2%) | 2,620 / 2,974 (88.1%) |
| v0.27.0 | 334 | 3,638 / 3,859 (94.3%) | 2,662 / 3,020 (88.1%) |
| v0.28.0 | 343 | 3,728 / 3,945 (94.5%) | 2,726 / 3,080 (88.5%) |
| v0.29.0 | 354 | 3,923 / 4,145 (94.6%) | 2,830 / 3,193 (88.6%) |
| v0.30.0 | 365 | 4,020 / 4,247 (94.7%) | 2,899 / 3,275 (88.5%) |
| v0.31.0 | 374 | 4,135 / 4,363 (94.8%) | 3,027 / 3,407 (88.8%) |

| v0.4.0 layer | Lines | Branches |
| --- | ---: | ---: |
| Models | 98.7% | 91.0% |
| Logic | 100% | 100% |
| OpenAI adapter | 99.1% | 98.0% |
| Console host | 83.7% | 82.1% |

The measurement covers the shipped .NET runtime assemblies. The Python GAIA bridge was checked separately with JSONL and Parquet inputs. The contracts assembly contains only interfaces. The build-time Roslyn analyzer is exercised separately by `build/verify-rules.ps1`. The offline suite checks inter-layer dependencies, invalid model turns, tool result correlation, exact decimal arithmetic, duplicate citations, missing usage, per-turn deadlines, cancellation, interactive replay and CLI setup errors. Remaining gaps include process-level cancellation handling and replay error cleanup.

Two live smoke tasks were verified for v0.1.0 using `gpt-5.4-mini`.

| Task | Observed tool path | Answer | Model turns | Reported tokens |
| --- | --- | --- | ---: | ---: |
| Compare East and North in the sample CSV | File reader → calculator | 6 | 3 | 706 |
| Look up the names of Mars’s moons | One hosted web search | Phobos and Deimos, with a NASA citation | 1 | 8,873 |

### Architecture

| Project | Owns | Project dependencies |
| --- | --- | --- |
| `SimpleAgent.Models` | Immutable tasks, responses, tool calls, executions, citations and document snapshots. | None |
| `SimpleAgent.Abstractions` | Model client, local tool dispatcher and run lifecycle observer contracts. | Models |
| `SimpleAgent.Logic` | The turn budget, tool dispatch, cancellation, usage accumulation and final run result. | Models, Abstractions |
| `SimpleAgent.OpenAI` | HTTP and SSE, OpenAI tool schemas, JSON argument decoding and response mapping. | Models, Abstractions |
| `SimpleAgent` | CLI, GAIA evaluation, dependency injection, spreadsheet, image, audio, Word and PDF decoding, attachment I/O, terminal renderer and offline transport. | Models, Abstractions, Logic, OpenAI |

The original run loop also constructed OpenAI request data, opened files and wrote terminal rows. The loop now accepts an `AgentTask` and returns a `RunResult`. The console subscribes to observed model and tool events. The OpenAI adapter translates those calls into the wire format and reports hosted search progress. The offline demo supplies an HTTP handler to this same adapter.

Domain files are grouped under `Runs`, `Turns`, `Tools`, `Tables` and `Documents`. Each type enforces the rules it owns at construction.

- A model turn contains a visible answer or pending calls with unique IDs. `ResponseId` and `ToolCallId` are distinct types.
- A continuation requires exactly one output per original call. A recoverable tool error counts as an output. The runner stops at the turn limit before executing calls whose outputs it could never submit.
- A calculator success carries the decimal result and the equation produced by that same operation. The terminal reads the actual execution history when it displays calculator usage.
- The attachment factory checks the original byte count, strict UTF-8 decoding and embedded NULs. Both the model and the local tool use the same immutable snapshot.
- A model turn sees the document handles available when it starts. A download becomes readable on the next turn. Once downloads are present, PDF and table reads require an explicit handle such as `local` or `web1`.
- The final answer and the completed tool turns form one history. The result derives its turn count, citations, ordered local executions and token total from that history. Missing usage on any turn makes the total unknown.

The Generic Host binds both `RunOptions` and `OpenAiOptions` from the existing environment keys in `Hosting/Composition.cs` and validates them on startup. The run loop receives only its turn budget. The OpenAI adapter receives its credentials, model ID and deadline.

Shared MSBuild imports enable XML documentation and attach error-level Roslyn checks. The documentation checks cover handwritten types of every visibility and public methods, including those on internal types. They check summaries or inherited contracts, parameter names, indentation, line length and multiline XML tag layout. Test projects opt out of documentation after MSBuild evaluates `IsTestProject`.

Additional diagnostics check raw configuration access, logger dependencies and guards, method and field order, and unnamed behavioral literals. Private fields use `_camelCase` and constants use `UPPER_SNAKE_CASE`. Naming violations fail the build. The analyzer bootstraps itself so its own source receives the checks. The PowerShell verification script compiles temporary ordinary and test projects to exercise the actual build rules.

## Release history

**v0.38.1** improves automatic sports and weather cards and displays single-event race timelines in SealBot.

**v0.38.0** adds a [sports card](docs/sealbot-sports.png) for scores, schedules, rules and athlete profiles in SealBot.

**v0.37.1** adds a [CSV chart example](docs/sealbot-csv-chart.png) to the README with the source file and the exact prompt.

**v0.37.0** adds timelines, interactive checklists, city clocks, line charts and pros and cons to desktop answers. [Try the five formats](#formatted-answers)

**v0.36.0** refreshes SealBot's light and dark themes, conversation layout and composer. Desktop answers support Markdown, forecasts with the seal presenter, calculations, unit conversions, comparison charts, unresolved task cards and copying. [Formatted answers](#formatted-answers)

**v0.35.0** lets the agent try another web query or source, retry a failed hosted search, and ask for a missing source before continuing with the user's reply. [Clarification example](#let-the-agent-ask-for-clarification)

**v0.34.0** introduces SealBot for Windows. The desktop chat can join data across attachments, connect to MCP servers and show a timed trace with token usage. Both interfaces reserve the final model turn for the answer. [SealBot desktop chat](#sealbot-desktop-chat)

**v0.33.0** lets the agent ask one clarification question and continue the same task with the user's reply. [Clarification example](#let-the-agent-ask-for-clarification)

**v0.32.0** adds optional MCP tools over stdio and Streamable HTTP, with two research servers and five example tools. [MCP configuration and examples](#connect-mcp-tools)

**v0.31.1** documents the agent’s tools by task, with examples of how they work together. [Agent tools](#agent-tools)

**v0.31.0** lets both Wikidata tools resolve qualified names and ask for clarification when multiple candidates fit. [Live film lookup, baseline and offline ambiguity example](#resolve-a-film-title-before-following-its-director)

**v0.30.0** adds bounded, branching two-hop Wikidata reads with per-property citations and an optional comparison against the starting item. [Live family award trace and two-task comparison](#follow-two-wikidata-relations-in-one-call)

**v0.29.0** adds Wikidata entity search and relation traversal, with item IDs, dated statements and property citations in the live inspector. [Entity lookup example and two-task comparison](#follow-an-entity-through-wikidata)

**v0.28.0** adds local literal search across opened TXT, Markdown and PDF documents. The inspector shows each matching quote with its filename and line or page. [Parcel example and two-task comparison](#find-evidence-across-opened-documents)

**v0.27.0** adds local unit conversions in seven dimensions, with reference factors and the converted quantity in the trace. [Route example and unit catalog](#compare-routes-in-miles-and-kilometres)

**v0.26.0** adds named-zone conversions and elapsed-time calculations with local and UTC evidence. [Night shift example and live comparison](#measure-a-night-shift-across-a-clock-change)

**v0.25.0** adds local discovery of JSON record arrays and SQL queries across JSON, CSV and XLSX. [Live JSON and CSV join, console screenshot and comparison](#query-json-records-and-join-them-to-a-csv)

**v0.24.0** adds local read-only SQL over opened CSV and Excel ranges. The console records which tables the agent selected, the SQL it executed and the rows it received. [Example, screenshot and two-task comparison](#query-two-worksheets-with-sql)

**v0.23.0** adds date-bounded historical HTML reads with verified capture times and replay citations. [Live ticket comparison and console screenshot](#compare-historical-ticket-prices)

**v0.22.0** verifies physical spreadsheet reads, grouped maxima and required text while a task is running. The inspector records sources, observed values and recoverable mismatches. [Checkpoint example and comparison](#inspect-a-task-checkpoint)

**v0.21.0** adds an optional per-task GAIA report with local scores, tool errors, model turns and reported usage. [CLI example and field reference](#inspect-a-gaia-evaluation-report)

**v0.20.0** adds worksheet bounds to listings and range errors. [Two-task comparison](#read-the-last-cell-of-a-wide-table)

**v0.19.0** adds local joins across worksheets and documents, including grouped counts over the joined rows. [Delivery example and console trace](#join-orders-to-carriers-and-count-late-deliveries)

**v0.18.0** preserves requested units and numeric formatting in GAIA predictions. [Paired evaluation](#preserve-the-requested-answer-format)

**v0.17.0** adds first-row column headers to `table_list` for local, downloaded and archived spreadsheets. [Spreadsheet tools and example output](#commands-and-tools)

**v0.16.0** adds ZIP member listing and selective opening. The run inspector identifies the paths used to answer each question. [Example and measured results](#open-selected-files-from-a-zip)

**v0.15.0** adds local comparisons across spreadsheet ranges, worksheets and opened documents. The inspector shows the join counts, ranked changes and source cells. [Example and measured results](#compare-two-annual-tables-by-region)

**v0.14.2** validates document handles against the tools offered for each model turn. When a local spreadsheet and a downloaded workbook are both available, the model must identify which one to read. The OpenAI tool definitions and table queries share the same aggregate and filter names. The build also checks field naming and logger forwarding. [Tagged source](https://github.com/ntulenev/SimpleAgent/tree/v0.14.2)

**v0.14.0** adds a stateful interactive web reader with a three-action page allowance, visible evidence and workbook handoff. [Tagged source](https://github.com/ntulenev/SimpleAgent/tree/v0.14.0)

**v0.13.0** adds local English OCR for scanned PDF pages and image regions, with line-by-line evidence in the inspector. [Tagged source](https://github.com/ntulenev/SimpleAgent/tree/v0.13.0)

**v0.12.0** adds local DOCX lookup with heading and table-row evidence, a Word fixture, and a two-task comparison with v0.11.0. [Tagged source](https://github.com/ntulenev/SimpleAgent/tree/v0.12.0)

**v0.11.0** adds bounded static HTML reading, labeled table rows, resolved download links and a live comparison with v0.10.0. [Tagged source](https://github.com/ntulenev/SimpleAgent/tree/v0.11.0)

**v0.10.0** adds public HTTPS document reading for PDF, CSV and XLSX, with a comparison against v0.9.0 and two replayable live runs. [Tagged source](https://github.com/ntulenev/SimpleAgent/tree/v0.10.0)

**v0.9.0** adds WAV and MP3 voice notes, a 30-second limit and one transcription attempt per task. Includes a spoken order, its live calculator trace and an offline replay. [Tagged source](https://github.com/ntulenev/SimpleAgent/tree/v0.9.0)

**v0.8.0** adds JSONL trace recording and offline playback. Includes a recorded ECB conversion, the exported Markdown and a console screenshot. [Tagged source](https://github.com/ntulenev/SimpleAgent/tree/v0.8.0)

**v0.7.0** adds local Markdown report export with `ask --out file.md`. [Tagged source](https://github.com/ntulenev/SimpleAgent/tree/v0.7.0)

**v0.6.0** adds local PDF phrase search and page reads with a shared per-task text budget. Includes a two-page sample, its live trace and a two-task media manifest. [Tagged source](https://github.com/ntulenev/SimpleAgent/tree/v0.6.0)

**v0.5.0** adds bounded image inspection, a sample chart and its live calculator trace. [Tagged source](https://github.com/ntulenev/SimpleAgent/tree/v0.5.0)

**v0.4.0** adds local Excel and CSV worksheet discovery, range reads and filtered or grouped aggregates. [Tagged source](https://github.com/ntulenev/SimpleAgent/tree/v0.4.0)

**v0.3.0** adds bounded GAIA evaluation, official scoring and JSONL submissions. [Tagged source](https://github.com/ntulenev/SimpleAgent/tree/v0.3.0)

**v0.2.0** separates the domain, application loop, OpenAI adapter and console host. Run statistics and calculator evidence derive from completed turns. The release includes the offline coverage configuration and preserves the existing CLI commands and environment keys. [Tagged source](https://github.com/ntulenev/SimpleAgent/tree/v0.2.0)

**v0.1.3** adds illustrated command examples for hosted web search, CSV reading and local arithmetic. [Tagged source](https://github.com/ntulenev/SimpleAgent/tree/v0.1.3)

**v0.1.2** shows the local calculator's actual operations alongside the model answer. [Tagged source](https://github.com/ntulenev/SimpleAgent/tree/v0.1.2)

**v0.1.1** fixes the Visual Studio build of the shared analyzer. Both the IDE and the .NET CLI resolve the same Roslyn API from NuGet. [Tagged source](https://github.com/ntulenev/SimpleAgent/tree/v0.1.1)

**v0.1.0** introduces the live run inspector, OpenAI web search, local arithmetic, text attachments and the offline portfolio demo. The implementation branch is `feature/observable-console-agent`. Releases use a merge commit on `main` and an annotated SemVer tag on that commit. [Tagged source](https://github.com/ntulenev/SimpleAgent/tree/v0.1.0)
