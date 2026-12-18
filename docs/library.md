# Skills and knowledge bases in SealBot

[README](../Readme.md) · [SealBot](sealbot.md) · [Writing a skill](skills.md) · [Memory](memory.md)

A library pairs reference documents with an optional Agent Skill. For example, a travel policy
can supply the rules for reimbursements. The skill can tell the agent how to check effective dates
and compare conflicting policies. You can also save just the documents or just the skill.

| Choose | Best for | How updates work |
| --- | --- | --- |
| Standard library | Up to 12 explicitly selected documents, a skill or a saved task | Apply the library again to load a new snapshot. |
| Local index | Chat with a larger collection, including a folder and its subfolders | SealBot refreshes before each question or preview search. |

Existing libraries use the standard mode until you enable **Local index**.

## Try it with the repository

1. Open **Library** beside the research modes. Choose **New library** and enter `Project guide`.
2. Select **Add files** and choose [memory.md](memory.md) and [skills.md](skills.md) from `docs`.
3. Click **Choose SKILL.md** and open [evidence-audit/SKILL.md](../skills/evidence-audit/SKILL.md).
   Read the preview. Only use skills whose instructions you trust.
4. Select **Save and use**. Confirm that you want to start a new chat. Creating the library
   works offline. Sending the following question uses your configured provider.
5. Ask *Which data does memory keep locally, and can a skill grant permission to run a tool?
   Cite the relevant files.* Open **Trace** to check the file list and passage count.

The active name replaces **Library** beside the composer. Click it to edit or refresh the selection.
**New chat** keeps the library active. **Turn off** starts a fresh chat without it. To delete a saved
selection, turn it off, select it in the list and choose **Remove library**. The source files stay intact.

## Indexed libraries

1. Open **Library**, select **New library** and enter a name. Choose **Add folder** for one local
   folder tree or enable **Local index** and add individual files. You can combine both.
   Selecting a new folder replaces the previous folder. Remove the folder to stop including its tree.
2. Select **Save and use**. Review the indexing and new-chat confirmations. Future files in the
   selected folder are included automatically. Use a dedicated folder without sensitive material.
3. Reopen the library. Enter a query and choose **Search** to inspect the passages before sending
   a chat request. An empty query refreshes the index and shows counts for files, passages, changes
   and removals. Save changes to the selection before searching.
4. Ask a question in chat. Expand **Retrieved library passages** under the answer to read the
   literal text and check its filename, PDF page, Word passage or text offset. These are the
   passages supplied to the model. A match alone does not establish that the answer is correct.
   History retains the source labels. Enable [Keep library evidence](workspace.md#local-storage)
   before sending to retain snippets and checks as well.
5. Choose **Clear index** to discard the saved library's cache. The next search rebuilds it.
   Turn off the library to stop retrieval. Removing it also clears the corresponding cache.

![Search preview for a saved library of three travel documents](sealbot-index.png)

The index supports up to 2,048 distinct files and 256 MiB of source bytes per selection.
The existing reader limits still apply, including 32 KiB for TXT and Markdown and 2 MiB for
PDF and DOCX. Use searchable PDF text. Folder scans skip hidden, system, dot-prefixed and linked
entries. A manually selected link is rejected. Repeated filenames get distinct display labels.
The folder is scanned on demand. No background watcher runs while SealBot is closed.

### Ranking and verification

SealBot checks file hashes and reuses unchanged chunks. It splits text within pages and Word
passages, preferring paragraph and word boundaries, with a maximum of 960 UTF-16 code units.
If decoding fails, SQLite rolls back the scan. Correct the file or remove it from the selection
and try again. SealBot checks matched files against their hashes again before use.

SQLite FTS5 ranks word matches. With the [local embedding settings](memory.md#semantic-recall),
SealBot also searches by cosine similarity. The endpoint receives the query and uncached chunks,
potentially from every file, even with no memory profile. A service failure or 15-second deadline
leaves word search available. Completed vector batches can be reused on a later search.

The two lists contribute reciprocal rank scores. Query word coverage boosts results. SealBot
prefers distinct sources, skips duplicate text and keeps up to eight excerpts within one eighth
of the context window or 2,048 estimated tokens, whichever is smaller. An oversized top match
can be shortened around a query term. One-off attachments remain available. Only matched library
documents are exposed to the document tools, so an unmatched file can require a more specific query.
See the [offline retrieval checks](#offline-evaluation).

## How retrieval works

The following limits apply to **standard libraries**. Both modes use the same skill validation
and treat excerpts as untrusted input.

- Select up to 12 local files with distinct names. Use UTF-8 TXT or Markdown, PDFs with selectable
  text and DOCX files. Use **Attach** for spreadsheets, archives, images and other one-off inputs.
  Attachments come first in the tool list. New attachments replace only the previous one-off files.
- **Save and use** reads a snapshot of each document with the usual [document readers](agent-tools.md).
  Reapply the library to pick up source edits. If a file is missing, remove or replace it before saving.
- For each question, [KnowledgeBase](../src/SimpleAgent.Models/Documents/KnowledgeBase.cs) ranks
  passages by distinct question terms in a short span. It returns at most three matches, one per file,
  up to 480 UTF-16 code units each. A location identifies the text offset, PDF page or Word passage.
  The search is lexical and needs no embedding service. A paraphrase may have no matches.
- The [context provider](../src/SimpleAgent.OpenAI/Context/ResearchContextProvider.cs) puts excerpts
  in user data. The agent can inspect the selected files further with its document tools.
  Excerpts are leads. Check the original source for context before relying on an answer.
- The [skill loader](../src/SimpleAgent.Skills/LocalSkillLoader.cs) checks the selected manifest
  against the preview and uses Microsoft Agent Framework to validate it before inference. A changed
  skill requires a fresh preview and confirmation. A malformed skill stops the question.
  No scripts run and the skill grants no extra tools.

## Agentic retrieval

An indexed SealBot chat can call `library_search` to look beyond the first set of passages.
Each request searches only the approved selection. The host checks the original files before
returning text. The tool uses the file-read policy and the run's ordinary turn and call limits.
Standard libraries, CLI runs and saved tasks do not expose this capability.
[Deep Research](deep-research.md) can rank indexed files once, before planning. After confirmation,
the background task uses only the approved file snapshot from that index.

Initial and subsequent matches have references such as `L1` for the current question.
`library_read` expands a reference into the surrounding chunks in the same file. It accepts
no paths and rejects a file whose content has changed since retrieval.

`library_search` keeps the original query for embeddings and ranking, then supplements lexical
matches with up to six alternatives from small English and Russian word groups. The agent can
try a narrower paraphrase when evidence is weak. No separate rewrite model is required.

`library_follow` searches other approved files for a phrase or filename taken from an existing
excerpt. For example, a travel guide might name the International Allowances policy, which in
turn mentions `exceptions.md`. Each newly discovered passage records its first parent. A name
in a document is a search term, never authorization to open a path or visit a URL.

`library_verify` checks an exact, case-sensitive quote against the passages seen so far.
A missing reference or invented quote is `unsupported`. Different values in single-line fields
such as `Daily limit: 50 EUR` and `Daily limit = 60 EUR` produce `conflict` with the related IDs.
`matched` means the wording occurs in the excerpt. It cannot establish truth, completeness,
applicability or which document supersedes another. The model must qualify unresolved answers.

Each question allows up to eight library tool attempts, including malformed and repeated calls.
Successful tool payloads share 6,144 estimated tokens or one third of the configured context
window, whichever is smaller. Initial excerpts have their own allowance. Repeated searches
ignore case and redundant spaces. A quote may be checked again after new evidence arrives.
Oversized results are withheld and their references are discarded. Ordinary run limits still apply.

For a checkable answer, ask for a short literal quotation followed by its reference, for example
`"Daily limit: 50 EUR" [L1]`. SealBot checks the final answer against the retrieved snapshots,
including evidence found later in the run. The citation log flags unknown references, mismatches,
bare markers (`unquoted`) and possible conflicts. These checks do not validate paraphrases.

## Storage and privacy

The unencrypted catalog at `%LOCALAPPDATA%\SimpleAgent\libraries-v1.json` stores names and absolute
paths. It contains no document bodies, skill text or chat history. SealBot starts with Library off.
An indexed library also writes an **unencrypted** SQLite database under
`%LOCALAPPDATA%\SimpleAgent\libraries-v1\`. The cache includes absolute paths, hashes, extracted
text, locations and any local vectors. Clearing an index leaves the original files intact.

Applying or disabling a library clears the current chat, draft, attachments and named session pointer
after confirmation. Library chats never load or save named response IDs. Separate [memory](memory.md)
and MCP settings stay in effect.

The configured model can receive filenames, matching text, skill instructions and any further tool
results it requests. Clearing a local library cannot erase earlier provider history or exported traces.

## Offline evaluation

Run the [retrieval fixtures](../tests/SealBot.Tests/LibraryEvaluationTests.cs) on Windows from the repository root.

```powershell
dotnet test tests/SealBot.Tests -c Release --filter "FullyQualifiedName~LibraryEvaluationTests" --logger "console;verbosity=detailed"
```

The [six labelled questions](../tests/SealBot.Tests/LibraryEvaluationTests.cs) use a deterministic
embedding double that connects “railway” to “trains”. The offline reference run produced these results.

| Check | Result |
| --- | --- |
| Expected source in word search results | 5 of 6 |
| Expected source in hybrid results | 6 of 6 |
| Expected source ranked first with hybrid search | 6 of 6 |
| Retrieved excerpts matching the original text and location | 8 of 8 |

### Multi-step evaluation

The same command runs three additional scripted cases in English and Russian. Each starts with
a lexical miss and a distractor. Query expansion must locate a guide, then two successive
`library_follow` calls must find the appendix. A final `library_verify` checks the target text.
The tests require all three sources in order, one valid citation and two rejected attributions
per case, with four attempts and at most 512 estimated tool-output tokens. The detailed log
reports the measured cost for each case. This is a fixed tool sequence, so the results measure
execution and verification independently of a model's choices.

A separate [desktop integration test](../tests/SealBot.Tests/SubscriptionTests.cs) captures the
outbound request with a scripted transport. It checks that the matched file and quote are present
and that the unrelated file, its contents and the local directory name are absent. A second
case exercises the complete loop through a scripted subscription provider and checks the final
reference chain, verification result and answer in the transcript.

These checks measure retrieval and source alignment on controlled inputs. They do not measure
the accuracy of a live embedding model or the claims generated by a chat provider.
Other fixtures check PDF and Word locations, short context windows and selection from 1,000 files.
