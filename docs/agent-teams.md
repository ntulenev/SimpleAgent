# Specialist teams

[Deep Research](deep-research.md) · [Research quality](research-quality.md)

The supervisor owns one task. Each assignment identifies a worker by its one-based position
within the reviewed plan, names a role and lists earlier dependencies. Accepted results reference
the original evidence IDs. Workers cannot create another supervisor or delegate recursively.

## Roles

The supervisor dispatches work locally. The planner, verifier, writer and critic have no tools.
Researchers use approved library passages and math. Document analysts read one bound file,
data analysts check calculations and web researchers can use approved public sources.
The registry defines a ceiling. A role cannot grant access beyond the task policy.

## Delegation

Set `ResearchBrief.Team = true` in a hosted Deep Research task. Inspect `WorkItem.Assignments`
before approving. Editing or extending a plan recomputes roles and dependencies. Bound reads select
the document analyst. Checked formulas execute locally. Prefix a research instruction with
`[data] ` for math or `[web] ` for public research with web enabled. Unmarked questions go to
the researcher. The writer depends on every investigation. A separate verifier checks the evidence
before synthesis and the critic checks the resulting draft. Every model attempt records its role.

## Compatibility

This feature is separate from the interactive [Team review](team-review.md) mode.
Single remains the default. Existing tasks keep their saved behavior.
