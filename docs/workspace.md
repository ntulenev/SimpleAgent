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

## Local storage

Open **Local history** and enable **Keep library evidence for this chat** before asking a question
with an indexed library. The default is off. This saves excerpts, activity and citation checks in
the **unencrypted** local chat database. Temporary chats never write snapshots. Delete the chat to
remove its snapshots. Each branch retains its own copy of the selected prefix.

History schema 4 adds an optional snapshot per turn. Old chats remain readable. Checksums detect
accidental damage. Invalid snapshots are skipped without losing the answer. Restored evidence is
for display only. Chat replay, provider copies and ordinary Markdown exports exclude these snapshots.
The answer itself can still contain quoted text.
