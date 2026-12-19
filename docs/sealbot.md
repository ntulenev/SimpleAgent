# SealBot for Windows

[README](../Readme.md) · [Getting started](getting-started.md) · [Tool guide](agent-tools.md)

## SealBot desktop chat

Follow the [setup guide](getting-started.md) or start the **SealBot** project in Visual Studio.
It uses the same `SimpleAgent__*` settings as the CLI. Press **Ctrl+H** or select **Local history**
beside the composer to [reopen a saved chat](#local-chat-history). Use **Temporary chat** before
sending anything you do not want saved in local history.

Open the checklist in the title bar for the [**Agent dashboard**](autonomous-tasks.md#agent-dashboard).
Use the [research workspace](autonomous-tasks.md#research-workspace) to inspect sources, answer questions,
review pending steps and export a completed report.

Choose [**Library**](library.md) beside the research modes to save a set of documents,
review a skill or use both together. The button shows the active library name. For larger collections,
choose **Add folder** or enable **Local index**. [Preview search results](library.md#indexed-libraries)
and inspect the retrieved passages below a live answer. Standard tasks use standard libraries.
For [specialist teams](agent-teams.md), choose **Deep Research → Use a specialist team** in
the task dashboard. Check assignments in **Team**, then approve the plan. The same panel
shows usage, tool names, results and review decisions as the task progresses.

[Deep Research](deep-research.md) can freeze selected matches from an indexed library.

With [agentic retrieval](library.md#agentic-retrieval), expand **Library activity** after a tool call
to see the search steps. The summary shows attempts and estimated tool tokens. A label such as
**L2 via L1 · cited** identifies a reference in the answer and how SealBot found it. Expand the
passage to compare its wording. Review unsupported, unquoted or conflicting markers before relying
on them. To retain the details, enable [Keep library evidence](workspace.md) for this chat before sending.

### What should carry over?

| Goal | Use | What changes |
| --- | --- | --- |
| Come back to a project tomorrow | [Local history](#local-chat-history) | Reopen the transcript and any attachments you chose to keep. Pin a chat to find it faster. |
| Preserve an exact requirement during a long discussion | [Context](#compact-and-pin) | Pin the question and answer so they stay in the local reference when older messages are shortened. |
| Reuse a preference in independent chats | [Manage memory](memory.md#sealbot) beside MCP | Activate a profile and approve individual notes. Changing profiles starts a new chat. |

For example, send “I prefer trains” with a profile active. If **Review memory** appears, open it,
check the proposed category and text, then save and confirm. **Dismiss** drops the suggestion.
Use **Find related** in the memory editor to inspect likely matches and select one to see its source.
[Temporary chats](#local-chat-history) skip suggestions, but can still recall an active profile.
Turn memory off before starting a chat that should use no saved notes.
[See an example profile and the four categories](memory.md#sealbot).

### Research modes

Choose [Single, Auto, Workflow or Team](routing.md) beside Attach before sending a question.
The mode stays selected until you change it. Activity reports the decision for each question.
When a review changes the answer, SealBot includes the displayed answer in the next message
as assistant history. The reviewer has a separate session. The local transcript saves the final
answer. A named provider pointer alone cannot recover a pending correction after closing the app.

Use the sun or moon button in the title bar to switch between light and dark themes. SealBot remembers the choice.
Enter sends a message and Shift+Enter inserts a line break. Use **Attach** to attach documents. A follow-up
can refer to the last set of attachments. The seal stays beside the composer throughout the conversation.
While SealBot works, green zeros and ones scroll down the visor on both the mascot and its title-bar portrait.
With Windows animations off, the visor shows a still pattern. **Stop** cancels the request.
After a run, select **New chat** beside the seal to clear the conversation and attachments. MCP connections stay open.
If you have unsent text or selected files, SealBot asks before discarding them.
When the agent asks for clarification, type your reply in the same box. **Answer** shows the conversation.
**Activity** adds short updates and is selected by default. **Trace** shows a selectable timeline with
elapsed times, request settings, response and tool call IDs, full text tool arguments and results,
checkpoints, errors and cancellation. Each model response shows input, output and total tokens as reported by
the API, including cached input and reasoning-token counts when available. Model turns also show the running
total for the current message. Missing usage is marked as unreported. Switch views during or after a run.
The [virtualized transcript](transcript-virtualization.md) follows new messages at the bottom.
Scroll up to read earlier messages without jumping to the latest reply. Return to the bottom to resume
following. Scrolling away and back preserves text selections in questions and answers and checked tasks.

Open **MCP** to select a local JSON configuration and inspect the servers
and tools discovered on its live connections. [MCP configuration examples](mcp.md#connect-mcp-tools)

### Formatted answers

Start with an [example on the welcome screen](sealbot-welcome.png) or write your own question. Selecting an example fills the composer so you can edit it before sending. You can ask in your own language.

| Try asking | What SealBot can show |
| --- | --- |
| What’s the forecast for Berlin this weekend? | The weather presenter with a location, period, temperature, conditions and up to seven more periods. |
| Summarize our football cup final. Harbor FC beat Northside 3–2 after extra time. It was 1–1 at half-time and 2–2 after 90 minutes. The winning goal came in the 113th minute. | A [sports card](sealbot-sports.png) with SealBot in athletic kit, the score and key moments from this sample match. |
| Suggest three board games for two players. | Up to eight games with a reason to play each one and optional player counts, platforms or durations. |
| What are today's local news headlines in Berlin? | Up to six dated stories with publisher credits and source links below the card. |
| Write a New Year greeting or suggest Christmas traditions. | A festive message with a different seal for each occasion and optional ideas. |
| Make a list of five books on astronomy. | A numbered list of up to 15 entries. Shopping and to-do lists use interactive checkboxes. |
| Find the address of the city library in Tallinn. | A list of up to eight named places with street addresses and optional directions. |
| What are the address and Christmas opening hours of the city museum in Tallinn? | A schedule per branch with an optional address, local hours, breaks and holiday closures. |
| Give me a pancake recipe for two. | Ingredients and quantities followed by numbered steps, with optional servings and cooking time. |
| How do I fold a letter step by step? | A guide with up to 12 numbered steps. |
| Convert 72 °F to Celsius. | A calculation card with the result, units and optional working. |
| Show a bar chart of orders by branch. Berlin 42, Dresden 27, Hamburg 20. | A horizontal chart for two to ten nonnegative quantities in the same unit. |
| Compare train and air travel in a table. | A Markdown table, also useful for mixed units or signed data. |
| Arrange breakfast at 9, a team meeting at 10 and a walk at 14 in a timeline. | A [timeline](sealbot-timeline.png) with 1–12 events and optional notes. |
| Make a checklist for a day trip. | A [checklist](sealbot-checklist.png) with up to 15 tasks and a progress indicator. |
| At 20:30 in Berlin on 12 December 2026, what time is it in Tokyo and New York? | [City clocks](sealbot-clocks.png) showing one instant in 2–6 places, including each local date and UTC offset. |
| Plot the monthly balance in euros from January to June. −340, 70, 260, 150, 505, 720. | A [line chart](sealbot-trend.png) with exact values for 2–8 equally spaced periods, including negative values. |
| What are the pros and cons of working from home? | A [side-by-side comparison](sealbot-tradeoffs.png) with up to six points on each side. |

Tick items in the conversation as you finish them. The progress bar and **Copy answer** reflect the current selections. Checkmarks stay in the local conversation until you clear it or close SealBot. They do not send a new request to the model.

The city clocks show the requested instant. SealBot calculates all destinations from the first city's timestamp and the system time-zone rules. When a local hour repeats at the end of daylight saving time, specify the UTC offset to disambiguate it.

SealBot also renders headings, emphasis, lists, quotes, inline and fenced code, and HTTPS links. **Copy answer** keeps Markdown and replaces widgets with readable text. HTML stays inert and remote images are never fetched by the renderer.

When the main task remains unsolved, SealBot can show a [disappointed seal](sealbot-unsolved.png) with the reason and a suggested next step. Partial findings stay in the answer. Execution errors also show this card. A clarification leaves the conversation open for your reply, and pressing **Stop** shows a cancellation message.

Sports cards also cover rules, athletes and fixtures. A card can show up to six supporting facts. The score or key number is optional, so a scheduled match can show its date and venue without a result.

[Preview nine everyday cards in the light theme](sealbot-everyday.png) or [the dark theme](sealbot-everyday-dark.png). These examples use sample data. For news, addresses and opening hours, the desktop prompt asks the model to check sources or use supplied information. Include the branch, city and date when asking about a holiday schedule.

SealBot recognizes common English and Russian questions about the illustrated topics above. A race timeline can show just the finish if no other splits are available. When the model replies in prose, SealBot keeps the text and links beside the matching SealBot illustration. Ask for plain text to skip this layout.

The model chooses the format. A combined question can yield only a total or a text summary. Ask explicitly for a chart or table when the format matters. Desktop instructions request fenced JSON blocks tagged `weather`, `sports`, `games`, `news`, `newyear`, `christmas`, `list`, `address`, `hours`, `recipe`, `steps`, `result`, `bars`, `unsolved`, `timeline`, `checklist`, `clocks`, `trend` or `tradeoffs`. SealBot checks the shape of each block and shows unsupported or incomplete data as code. The widgets display the agent’s results without making additional network requests. The CLI and exact-answer evaluations retain their own formats.

## Context meter

Above the composer, **Context** estimates the last research request including reserved output.
Hover for the input estimate and evictions. A bar and percentage appear only for a configured window.
**Visible only** excludes history held by the provider. Images can also add cost. Check Trace for
reported usage. See [context budgets](context.md).

## Context inspector and restart

Open **Context** and choose **Preview next request**. The inspector shows the draft and the local
reference SealBot would inject, or indicates continuation of a provider thread. It runs offline.
The preview excludes provider-held history, tool definitions, instructions, memory recall, library
passages and attachment contents. The compacted reference is data and cannot grant permissions.

![The context inspector shows a pinned exchange and a local preview using sample orders.](sealbot-context.png)

History schema 3 adds a per-chat record of pinned positions and the compaction boundary. Older databases
upgrade on first use. Opening a chat rebuilds the reference from the original visible text with the
current local rules. No duplicate summary or provider thread identifier is stored. Branches retain only
positions in their prefix. Copies to another provider omit pins. Temporary chats keep selections only
in memory. A stale revision cannot overwrite a newer selection.

## Compact and pin

Choose **Context** beside **New chat** and select **Compact now** or send `/compact` on its own.
The command runs locally and leaves selected attachments in place. During a clarification, the same
text is a reply. Compaction replaces the continuation with visible data and keeps the full transcript.

Select an exchange and choose **Pin / unpin** to keep its question and answer verbatim. Context pins
are independent of pinning a chat in History. Pinned pairs share a 4,000-character allowance after JSON
encoding. An oversized selection leaves the previous context intact. Changing pins rebuilds the reference.
While a pin is active, each follow-up starts from a fresh reference containing those pairs, even with
threshold-based compaction disabled. Tool state held only by the previous provider session is lost.

## Automatic compaction

SealBot can start a fresh provider continuation before a follow-up at 80% of the estimated local
budget. The transcript stays intact. See [settings and limits](context.md#automatic-compaction-in-sealbot)
to adjust the threshold or disable automatic compaction.

## Structured summaries

Long chats keep an excerpt of the goal. English and Russian keywords help select lines about
constraints, decisions, reported facts and open items, with the original turn number and speaker.
The most recent matching lines take priority. These are excerpts of statements, which can be wrong
or outdated. Implicit requirements and details inside long lines can be missed. The local process
uses no extra provider calls. Summaries cannot grant permissions or replay earlier tool actions.

## Local chat history

SealBot automatically saves completed exchanges on this Windows profile. Open **Local history**
or the clock icon in the title bar. The panel docks on wide windows and overlays the left side
of narrower ones. **Ctrl+H** toggles the panel. If you have an unsent message or selected files,
SealBot asks before discarding them when you open another chat from history.

![Local chat history with an illustrative conversation about the sample orders](sealbot-history.png)

1. Choose **New chat** for an independent conversation. The first question becomes its title.
2. Enter words in the search box and press **Enter**. Search matches titles and word prefixes
   in questions and final answers. Clear the query and press **Enter** to show the full list.
3. Select a chat and choose **Open**, press **Enter** in the list or double-click the row.
   Opening the transcript is local. When you send your next message, SealBot starts a fresh
   provider conversation. By default it restores up to 12 recent exchanges and can summarize
   earlier messages within a 12,000-character allowance. [Pinned or compacted chats](#compact-and-pin)
   rebuild their saved selection instead. The full transcript remains available.
4. Use **Rename**, **Pin** or **Archive** to organize chats. Find archived chats under **Archived chats**.
   If a chat changed in another window, reopen it before editing its details or continuing.
   **Restore** returns a chat to the recent list. Sending a new question in an archived chat also restores it.
5. **Export** writes questions, answers, models and citations to a new Markdown file. Choose an unused
   filename. **Delete** removes the local conversation after confirmation. Other copies, provider threads,
   backups and exported files are independent.

History belongs to the provider endpoint or signed-in ChatGPT account. Models within that scope
share the list. API key rotation does not change the endpoint's history. Each exchange records its model.
**Copy to…** requires confirmation and creates a separate local copy for the other provider.
Switch providers and open that copy to continue. Only sending a message shares the recent context.
The destination must be available, including a signed-in account for ChatGPT.

### Branch from a saved answer

Choose **Branch** beside an answer to start an independent conversation up to and including that
answer. Later messages are excluded. SealBot restores the files and research settings from that point.
Your first successful follow-up saves the new branch in history. Leaving before sending creates
no duplicate. Once saved, either conversation can be deleted without removing files used by the other.
Branching is unavailable in temporary chats and when saving is off.

Choose **Edit question** beside any saved answer to put the original question in the composer.
The conversation now ends immediately before that question. SealBot reuses the saved files and mode
from the selected question. You can attach replacements or change mode before sending. Editing
alone makes no provider request. Reopen the original in history to abandon an unsent edit.

Choose **Regenerate** to ask the currently selected model the same question again. Confirm the
new request, which can use tools and consume tokens. Only earlier messages and the selected
question's retained files and mode are reused. The old answer and later messages stay in the
original chat. If a required library cannot be reloaded or you decline it, SealBot leaves the
question as a draft for review. **Stop** cancels generation without changing the original.

### What gets stored

When you send new attachments, choose **Yes** to save copies with the chat or **No** to use them
only in this session. Try attaching [orders.csv](../examples/data-query/orders.csv), ask for a total,
save the files and reopen the conversation after restarting. Ask for a monthly breakdown without
attaching the CSV again. The latest set replaces the previous selection for follow-ups. The research
mode is restored too. If the chat used a library, confirm before reloading its current documents.
Missing libraries, changed selections or changed skill instructions leave the library off.
Memory and tool connections keep their current settings. Old tool calls are never replayed.

The SQLite file `%LOCALAPPDATA%\SealBot\history-v1.sqlite` is local, searchable and **unencrypted**.
It holds questions, displayed answers (including Team corrections), citations, models, mode, library
name and fingerprint, and any approved attachment names and bytes. It excludes credentials, raw tool
logs, approval decisions and provider session IDs. Messages and files can contain sensitive data.
The first open upgrades the database in place to schema 6. Chats from before schema 2 have no
saved files or mode. [Research workspace](workspace.md) adds opt-in evidence snapshots, project
membership, project memory and notebook entries. Ordinary chat copies and Markdown exports omit
attachment data, library settings and snapshots. Project reports include saved evidence.
If an attachment or its saved settings fail verification, the transcript still opens and can be exported or copied.
Regenerate leaves the question in the composer for review when the selected turn has damaged inputs.
The entire affected file selection is skipped. Saving an intact copy of the same file repairs
its stored bytes for all chats in the same account. Regenerate leaves a draft so you can reattach trusted copies.

Files are limited to 32 MiB per selection for retention and 512 MiB of unique files per provider scope.
Overlarge selections are used for the session only. If storage fills up, the answer remains visible
but saving can fail. Select **Remove saved attachments…** to free space without removing the conversation.
Deleting a chat also releases its files. Identical bytes are shared within the same account or endpoint
until the last reference is removed. SQLite can reuse this space without shrinking the database.

**Temporary chat** starts a blank conversation without adding history. **Turn saving off** starts
a blank chat and remembers the preference across restarts. Saved chats remain available. **Enable saving**
starts a new chat without importing previous temporary messages. These controls apply to SealBot's
local transcript. Provider retention policies and separately configured memory still apply.

[Named sessions](running-tasks.md#named-sessions) remain available for sharing a provider pointer with
the CLI. Restored and temporary chats bypass that pointer. To return to an earlier saved exchange after
restarting, open the desired conversation explicitly in History.

## Try the sample files

![SealBot plots monthly order counts from the attached orders.csv file.](sealbot-csv-chart.png)

Attach [orders.csv](../examples/data-query/orders.csv) and ask “Plot monthly order counts from January to July 2024 as a line chart.” The chart uses the attached CSV. No [MCP server](mcp.md#run-the-stdio-example) is required.

![SealBot presents a sample Berlin forecast with its weather reporter.](sealbot-weather.png)

Both screenshots use scripted replies. The chart uses the monthly counts from the sample CSV. The forecast uses sample weather data.

## Compare two CSV files

Attach the [duty roster](../examples/malta-duty-dec-2026/duty-roster.csv) and
[employee directory](../examples/malta-duty-dec-2026/employees.csv). Ask “Compare weekend shifts
by department in December 2026.” The **Activity** view shows the query. Switch to **Answer** to see
the chart. Customer Support covered four weekend shifts, Analytics two and Infrastructure two.

![SealBot joins the roster with the employee directory and compares weekend shifts.](sealbot-desktop.gif)

The recording uses scripted model replies and the current Windows client. The agent runs the SQL
query locally against both CSV files. A live model may choose a different query or presentation.

## ChatGPT via Codex

Install the native [Codex CLI](https://developers.openai.com/codex/cli/) on your PATH
and use a ChatGPT account with Codex access. Open the provider menu beside the SealBot logo,
choose **ChatGPT**, then **Sign in with ChatGPT**. Finish signing in in your browser.
On first launch, SealBot selects an existing login in its dedicated profile if available.
Switching providers clears the current conversation and attachments.

![SealBot with ChatGPT model, reasoning effort and remaining Codex limits](sealbot-chatgpt.jpg)

The header shows the selected model and its supported reasoning levels. Changes apply to the
next message. SealBot remembers the provider, model and reasoning effort for each model.
It uses the server default if a selection is no longer available. The percentages show remaining
Codex usage per window. Hover for reset times or click to refresh. A dash means no data is available.

Both providers run the same SimpleAgent workflows. Attach files, use a library or memory profile,
connect MCP servers and choose Single, Auto, Workflow or Team under the usual tool policies.
Background tasks use the provider, model and reasoning effort selected when you start or resume them.
SimpleAgent sends the active instructions, allowed function schemas, conversation and relevant tool
results to Codex. The agent validates and executes requested functions. Codex handles hosted search
when enabled. Audio and image support depends on the selected model and installed Codex CLI.

Each model turn, review and voice transcription uses your Codex allowance. There is no automatic
fallback to API billing. Codex controls its own output limits and may report usage differently.
SealBot and the CLI share a login under local application data (`SimpleAgent/Codex`).
Signing out affects both. Default Codex threads are ephemeral. If the login changes outside SealBot,
the next send blocks before forwarding the conversation or attachments. SealBot clears the active chat
and shows a warning. Check the account and enter the next message yourself. Named research sessions
and checkpoints use persistent Codex threads and separate local identifiers from API sessions.
To continue one, use the same provider and ChatGPT account. A named Codex session starts a fresh
conversation when its saved thread has no verified owner or belongs to a different account. A
checkpoint requires the [same account and model](durable-execution.md#scope-and-storage).
Persistent threads may retain messages and tool results in the dedicated Codex profile.

```powershell
dotnet run --project src/SimpleAgent -- chatgpt "Count the orders for Maple" --file examples/data-query/orders.csv --workflow
dotnet run --project src/SimpleAgent -- chatgpt "Check 327 times 614" --team --no-web
```
