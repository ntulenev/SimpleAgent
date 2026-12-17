# Skills and knowledge bases in SealBot

[README](../Readme.md) · [SealBot](sealbot.md) · [Writing a skill](skills.md) · [Memory](memory.md)

A library pairs reference documents with an optional Agent Skill. For example, a travel policy
can supply the rules for reimbursements. The skill can tell the agent how to check effective dates
and compare conflicting policies. You can also save just the documents or just the skill.

![SealBot Library with three travel documents and a preview of the evidence-audit skill](sealbot-library.png)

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

## How retrieval works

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

## Storage and privacy

The unencrypted catalog at `%LOCALAPPDATA%\SimpleAgent\libraries-v1.json` stores names and absolute
paths. It contains no document bodies, skill text or chat history. SealBot starts with Library off.
Applying or disabling a library clears the current chat, draft, attachments and named session pointer
after confirmation. Library chats never load or save named response IDs. Separate [memory](memory.md)
and MCP settings stay in effect.

The configured model can receive filenames, matching text, skill instructions and any further tool
results it requests. Clearing a local library cannot erase earlier provider history or exported traces.
