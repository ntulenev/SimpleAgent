# Research workspace

[SealBot](sealbot.md) · [Agentic retrieval](library.md#agentic-retrieval)

## Local storage

Open **Local history** and enable **Keep library evidence for this chat** before asking a question
with an indexed library. The default is off. This saves excerpts, activity and citation checks in
the **unencrypted** local chat database. Temporary chats never write snapshots. Delete the chat to
remove its snapshots. Each branch retains its own copy of the selected prefix.

History schema 4 adds an optional snapshot per turn. Old chats remain readable. Checksums detect
accidental damage. Invalid snapshots are skipped without losing the answer. Restored evidence is
for display only. Chat replay, provider copies and ordinary Markdown exports exclude these snapshots.
The answer itself can still contain quoted text.
