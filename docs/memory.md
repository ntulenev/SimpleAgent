# Long-term memory

[README](../Readme.md) · [Storage](../src/SimpleAgent.Hosting/Memory/MemoryStore.cs) · [Tests](../tests/SimpleAgent.Tests/Integration/MemoryTests.cs)

Use a profile for knowledge, preferences, decisions and experience you want to carry across independent research tasks.
SealBot and the CLI share the notes you save. A model cannot add, edit or delete them.
Memory starts off by default. You can manage notes without a chat provider or API key.
The local database is unencrypted. Matching notes may be sent to the configured chat provider.

| Category | Example | When to use it |
| --- | --- | --- |
| `fact` | I live in Amsterdam. | Record a piece of background information. |
| `preference` | I prefer trains for trips under four hours. | Reuse a personal preference across requests. |
| `decision` | Start the Berlin trip at Hauptbahnhof. | Preserve an agreed choice. |
| `episode` | Museum visits worked best before noon. | Keep an observation from a previous experience. |

All four categories use the same ranking rules. A saved decision supplies context and grants no permissions.

## SealBot

Open the books icon beside **MCP**. Enter a profile name such as `travel` and select **Use profile**.
Choose a category, enter the text and choose **Add note**.
Select a note to see its source and UTC timestamps. Existing notes retain their IDs and show
an unknown source if they predate source tracking. Editing records the latest change. Deletion also removes the source.
Source metadata stays local and is excluded from recall.
Search filters the list as you type. Select **Find related** for the same top four matches the
agent would recall. Typing again restores the literal filter. Select a note to view its source,
edit its text or delete it.

![Inspecting the source of a travel note alongside all four memory categories](sealbot-memory.png)

**Turn off** stops recall and keeps your notes on disk. Switching profiles or turning memory off
asks for confirmation, then clears the current chat, draft, attachments and named session pointer.
The selection lasts until you exit SealBot. To start with a profile, set `SimpleAgent__MemoryProfile`
before launching the app. Without a profile, recall never opens the database.

**Temporary chat** skips local transcript storage and new suggestions. An active profile can still
supply notes for the current question. To skip recall too, turn memory off before starting the chat.

### Suggestions

With an active profile, SealBot checks your own message after a successful turn. A short statement
such as “I prefer trains” or “We decided to use SQLite” can trigger **Review memory**.
The local English and Russian rules ignore temporary chats, questions, exact duplicates, common
secret markers and multi-sentence input. They never extract from replies, attachments or tools.
These rules can miss statements and sensitive data. Check the text and category before confirming.
**Dismiss**, starting another turn or closing the editor discards the proposal. No suggestion is
saved as a note until you approve it. Chat history has its own retention settings.

Approved notes include the chat ID and exchange number when available, or an unsaved-chat label.
Deleting a chat leaves independently approved notes and their references intact. Forget them separately.

### Possible contradictions

The editors reject duplicate text and flag competing values for the same key (`City: Paris`
and `City: Madrid`) or common statements such as “I live in …”. These heuristics can miss
paraphrases or flag compatible preferences. SealBot shows the most recent match. Choose **No**
to cancel and edit the existing note, or **Yes** to keep both. Suggestions still require approval.
The CLI stops with a note ID. Inspect it with `show ID`, then use `edit ID TEXT` to replace it
or repeat the add or edit with `--keep-both`. Neither editor silently overwrites conflicting notes.
A change to the profile during review invalidates the write. Reopen the editor and try again.

## CLI

Create a sample profile and inspect it locally. Use a fresh name if you already have a
`travel` profile. The literal search for `train` finds the preference. The ranked query `Berlin trains`
finds both notes with the default word matching.

```powershell
dotnet run --project src/SimpleAgent -- memory travel add preference "I prefer trains for trips under four hours."
dotnet run --project src/SimpleAgent -- memory travel add decision "Start the Berlin trip at Hauptbahnhof."
dotnet run --project src/SimpleAgent -- memory travel list
dotnet run --project src/SimpleAgent -- memory travel search train
dotnet run --project src/SimpleAgent -- memory travel find "Berlin trains"
```

With a [chat provider](providers.md) configured, ask a question that shares words with both notes.
Check the **Memory** entry in the trace for the number of matches.

```powershell
dotnet run --project src/SimpleAgent -- ask --memory travel --no-web "Plan a Berlin trip using trains."
```

To inspect or change a note, substitute its actual ID from `list` for `42` below.
Run `forget` only when you want to delete that note.

```powershell
dotnet run --project src/SimpleAgent -- memory travel show 42
dotnet run --project src/SimpleAgent -- memory travel edit 42 "Start the Berlin trip at Ostbahnhof."
dotnet run --project src/SimpleAgent -- memory travel forget 42
```

See the [command reference](cli-reference.md#memory-commands) for conflict handling and flag combinations.
The CLI ignores `SimpleAgent__MemoryProfile` and requires an explicit `--memory` for recall.
Demo, planning, replay and GAIA do not use research memory. Working state stays in the current run.
[Named conversations](running-tasks.md#named-sessions) and planning sessions have separate storage.
Use [Agent Skills](skills.md) for reusable procedures. Saved notes carry context and grant no tools.

## Semantic recall

By default recall uses word matches only. For a question about a railway journey to match a note
about trains, you can add a local OpenAI-compatible embeddings service. Start the service separately,
then set both values in the shell that launches the app. Substitute your server's URL and model name.

```powershell
$env:SimpleAgent__MemoryEmbeddingEndpoint = "http://127.0.0.1:11434/v1/"
$env:SimpleAgent__MemoryEmbeddingModel = "your-local-embedding-model"
$env:SimpleAgent__MemoryMinSimilarity = "0.65"
dotnet run --project src/SealBot
```

The base URL must end in `/` and use HTTP or HTTPS on loopback. The embedding client disables
redirects and proxies and uses a placeholder key. Only use a local service you trust. It receives
the question and any uncached notes in the selected profile, including notes that may not match.
The agent caches note vectors in the same SQLite file, keyed by note, endpoint and model.
Editing or deleting a note removes its vector. Query vectors are never persisted by the agent.

[SemanticIndex](../src/SimpleAgent.Hosting/Memory/SemanticIndex.cs) uses
`IEmbeddingGenerator<string, Embedding<float>>` from Microsoft.Extensions.AI and computes cosine
similarity in process. The profile limit keeps the scan bounded. A score at or above the configured
threshold adds its similarity to the word score. A service outage or the 15-second deadline falls
back to word matches. Cancelling the research task also cancels recall. Unset the two service
settings to return to word matches only.

## Selection and privacy

Profile names are case-sensitive and use 1–64 ASCII letters, digits, underscores or hyphens. Each profile
holds up to 1,000 notes of at most 512 characters. Search matches literal substrings without regard to case.
Recall ranks notes by distinct shared words of at least three letters or digits, with newer entries first
on ties. Up to four matching notes accompany the first user question as untrusted JSON data.
Typing in the note editor and `memory PROFILE search` always use literal text. **Find related**
and `memory PROFILE find QUERY` combine word matches with optional local embeddings. Without
a configured embedding service they only rank shared words. Use the resulting ID with `show ID`.
Neither explicit search sends a prompt to the chat provider.

The SQLite database is unencrypted under the current user's local application data directory at
`SimpleAgent/memory/notes-v1.sqlite`. Profiles organize notes within one OS account. They are not access
controls. Avoid secrets in command arguments or notes. A selected note is sent to the configured provider
and may remain in conversation history, recordings or backups after local deletion. Start a fresh conversation
to stop carrying earlier notes forward.
