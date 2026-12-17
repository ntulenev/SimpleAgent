# Local Agent Skills

[README](../Readme.md) · [CLI reference](cli-reference.md) · [Agent Framework integration](agent-framework.md)

A skill is a reusable set of instructions for one kind of task. Choose one trusted directory
with `--skill DIR`. The CLI loads it for the research worker in `ask` or each `eval gaia` task,
or for the planner in `plan`. In [SealBot Library](library.md), select **Choose SKILL.md** to
inspect a single skill before using it. SealBot does not scan your computer for skills.

## Try a sample

From the repository root, use [table-analysis](../skills/table-analysis/SKILL.md) with the
[sample orders](../examples/data-query/orders.csv). These examples use your configured model.

```powershell
dotnet run --project src/SimpleAgent -- ask --skill skills/table-analysis --no-web --file examples/data-query/orders.csv "How many orders were placed in January 2024?"
dotnet run --project src/SimpleAgent -- plan --skill skills/table-analysis "Plan a comparison of the orders and refunds tables."
```

For conflicting documents, try [evidence-audit](../skills/evidence-audit/SKILL.md).
It asks the agent to check dates and scope before deciding which source applies.
To compare approaches, run the same evaluation twice with separate output files,
once with the flag and once without it. Keep the skill files unchanged during the run.

## Write a skill

Create `skills/unit-check/SKILL.md` with this content. Match the directory name in the frontmatter.

```markdown
---
name: unit-check
description: Check the units in a calculation.
---

List the units of each input. Convert them to a common scale before calculating.
Round only the final result and use the units requested in the question.
```

Pass `--skill skills/unit-check`. Use a regular file up to 16 KiB and a directory dedicated to the skill.
Missing or invalid skills stop the task before the first model call. Named sessions and checkpoints
cannot be combined with this option.

## How it works

The [loader](../src/SimpleAgent.Skills/LocalSkillLoader.cs) uses Microsoft Agent Framework's
[Agent Skills](https://learn.microsoft.com/en-us/agent-framework/agents/skills) API.
`AgentFileSkillsSource` discovers and validates the manifest with the current agent and session.
Both hosts read the selected body through `GetContentAsync` and add it to the worker or planner instructions.
This explicit selection keeps the [harness](https://learn.microsoft.com/en-us/agent-framework/concepts/harness)
skill discovery tools disabled. The reviewer receives its own instructions.

The model provider sees the skill text, which consumes context on every applicable request.
Read it before use and keep secrets out of it. Skills cannot grant tool permissions.
The loader supplies no script runner or resources. It never uses an attachment as a skill.
