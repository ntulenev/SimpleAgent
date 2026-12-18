# Checked document tasks

[Autonomous tasks](autonomous-tasks.md) · [Evaluation](release-evaluation.md)

Both rows below are exact spreadsheet cells. Only the second describes confirmed monitor returns.

```text
C3 | keyboard | confirmed | 14
C4 | monitor | confirmed | 27
```

With 210 accepted monitors, the result should be 183. The following checks apply to local
checked tasks in sequential and parallel mode. Web and MCP tasks keep their existing routes.

## From question to plan

1. The host derives typed constraints from the first line of the goal. These include the
   answer kind, terms, a repeated subject and explicit choices for missing or conflicting data.
   The planner receives them with its Microsoft.Extensions.AI structured plan request.
2. In a paired calculation, “accepted monitors after deducting monitors with confirmed returns”
   requires the product in both read instructions. A missing subject uses the existing plan
   correction allowance. An explicit division of a sum or a remainder after subtraction must
   reference the preceding calculation as the dividend.
3. Each isolated reader gets its bound document and the terms shared with its instruction.
   The final step receives the full goal and committed evidence. A failed read can get a unique
   category and condition from its own observation if both match the original question.

## What the host checks

For this check a record has four pipe-separated fields. The code includes a digit, followed
by a category, condition and value. The host examines complete text lines, PDF page records
or spreadsheet cells in the retained observation.

| Request | Evidence needed |
| --- | --- |
| Select an entity | The selected rows satisfy the observed filters and their last fields both contain the requested name. |
| Compare two values | An explicit equality question compares both last fields without case sensitivity. Dover and York imply no. |
| Report a missing value | The user allows unknown and a required value is explicitly missing, for example pending or not recorded. Zero is a value. |
| Resolve conflicting rules | The user allows ambiguous and the same category and condition have distinct, available values. Both records must be cited. |

A verified missing operand can remove the sole pending calculation before synthesis. No
calculator result is invented. For a reported conflict, the host checks both saved citations
and still validates the answer format. Other unresolved conflicts follow the review path.

## What gets retried

The Microsoft Agent Framework validation workflow checks a read before committing it.
Each reported quantity must fit within one supported claim. The check compares signs, units,
currency symbols, common currency codes including GBP and CHF, and scale words such as million
and billion. It does not convert currencies or infer arbitrary units from natural language.
If the formula expects F2.1 and the first row describes keyboards, the retry identifies
F2.1 and can supply the matching monitor and confirmed filters. It keeps successful reads
and buffered parallel results. A wrong conclusion over valid records can retry synthesis alone.

Each step gets at most one automatic repair. A document repair requires tool capacity and
at least three remaining requests for discovery, extraction and synthesis. Other pending
steps may need more. The original task limits still apply. A repeated failure stops for review.

## Limits and testing

Matching is lexical. It recognizes selected English and Russian phrases and simple English
plural forms. It cannot establish that an unseen row exists, resolve synonyms, interpret
arbitrary negations or infer a new table schema. Field checks use alternatives in the same
observation. General reasoning and unsupported layouts still rely on the model and existing
evidence checks.

Run the scripted integration tests against the actual PDF, spreadsheet and text fixtures.

```powershell
dotnet test tests/SimpleAgent.Tests -c Release --filter "FullyQualifiedName~PilotRegressionTests|FullyQualifiedName~WorkConstraintTests"
```

The tests exercise the host with scripted provider responses. They do not measure live model
quality. All twelve pairs from the previous release evaluation are now regression inputs.
