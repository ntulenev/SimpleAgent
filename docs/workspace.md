# Research workspace

[SealBot](sealbot.md) · [Agentic retrieval](library.md#agentic-retrieval)

## Source versions

On reopening a conversation, approve reloading the library to recheck original files. Each
snapshot records SHA-256 fingerprints of the path and file contents. SealBot reads only selected
files for the comparison, never a path taken from a saved citation. Labels distinguish unchanged,
changed, unavailable and unchecked sources. Older snapshots have no version and stay unchecked.
The historical excerpt is never replaced with current text. Ask again for an updated answer.

## Projects

Select a conversation in **Local history**, then open **Research workspace**. Enter a name,
choose **Create**, then **Add chat**. Repeat for related conversations. **Preview** shows the
transcript and its source list. A project groups conversations with their saved document evidence
and retained attachments by reference. Unlinking or deleting a project preserves the originals.
Deleting a chat removes its links. Projects are private to the history owner. Schema 5 adds project
and membership tables. Concurrent edits require reopening the workspace.

## Project memory

In **Project memory**, save up to 2,000 characters of project-specific reference text. Save an
empty field to clear it. This memory stays separate from profile notes and notebook entries.
Schema 6 stores these details alongside the project. Deleting the project removes them.

To share it, open a linked chat, choose **Use on next question** and close the workspace.
Review the exact text at send time. Only the approved text is added as reference data for that
question. A changed project requires a fresh review. Temporary chats and unrelated chats cannot
use it. The provider may retain the shared text in conversation context. Clearing local memory
does not retract previously sent text.

## Evidence graph

Choose **Evidence → Load evidence links**. Select a link to inspect the line containing the claim,
the quotation check, parent reference, conflicting IDs, source location, excerpt and available
file digest. A reference such as L1 belongs to one answer in one conversation. Unknown markers
have no source. Uncited excerpts appear as retrieved. A match verifies wording only.
This view uses saved snapshots and does not reload documents or contact a provider.

## Notebook

Open **Notebook**, choose **Note**, **Finding** or **Question**, type your text and select **Add**.
Findings stay at the top. Select an entry to update or remove it. Select a question and choose
**Resolve / reopen** to track outstanding work. Each project holds up to 200 entries of 4,000
characters each. Entries are stored locally, separately from the memory shared with a provider.

## Export a report

Select **Export report…**, review the scope, choose Markdown, Word or PDF and enter a new
filename. The unencrypted report includes the notebook, questions, answers, saved source labels,
citation checks and available excerpts for every linked chat. It excludes project memory, raw
attachment files and search activity. Information repeated in an answer is still visible.
Missing snapshots are identified. A corrupt snapshot stops export. Existing files are never replaced.

## Find a source or resume a chat

Use **Sources → Load sources** to list saved source labels, retained attachment names and evidence
across a project. Filter by title or source text. **Open source chat**, **Open cited chat** and
**Open chat** return to the original conversation through the usual history checks. No file or
external URL opens automatically. The workspace summary counts pinned findings and open questions.

## Local storage

Open **Local history** and enable **Keep library evidence for this chat** before asking a question
with an indexed library. The default is off. This saves excerpts, activity and citation checks in
the **unencrypted** local chat database. Temporary chats never write snapshots. Delete the chat to
remove its snapshots. Each branch retains its own copy of the selected prefix.

History schema 4 adds an optional snapshot per turn. Old chats remain readable. Checksums detect
accidental damage. Invalid snapshots are skipped without losing the answer. Restored evidence is
for display only. Chat replay, provider copies and ordinary Markdown exports exclude these snapshots.
The answer itself can still contain quoted text.
