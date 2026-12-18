# Deep Research

[SealBot](sealbot.md) · [Saved tasks](autonomous-tasks.md) · [Research workspace](workspace.md)

An investigation is a saved task with a goal and a research brief. Describe the scope,
completion criteria and expected report. The initial plan pauses for approval. Ordinary tasks
keep their previous behavior. Deep Research uses checked steps and cannot be scheduled.

## Questions and dependencies

The planner receives the brief and available inputs. A valid plan contains distinct questions
and a separate final report within the existing eight-step limit. Review or edit it before
resuming. When parallel execution is enabled, prefix an independent sibling with `+ ` in
the editor. A subsequent unmarked question depends on every step of the preceding groups.
The final report always follows all investigation steps.

## Limits

The original request, tool, token and active-time limits apply across retries and restarts.
An optional USD ceiling requires both model prices. It reduces the token allowance using the
higher rate. This bounds when another call can start. The last response can overshoot and
external service charges are excluded. It is not a provider billing guarantee.
