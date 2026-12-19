# Research quality

[Deep Research](deep-research.md) · [Evaluation](evaluation.md)

The [paired benchmark](../build/AutonomousPilot/Fixtures/research/quality.json) contains twelve
questions. Each has one recorded source, a supported conclusion and an erroneous interpretation
of the same quotation. The scoring harness sends only the question and one candidate to the
host validator. It checks correct retention and error detection separately. A third control
removes the claim from the answer. All such mismatches must fail.

## Claim verification

The host flags explicit reversals of periods, bounds, direction and obligation in Deep Research.
An isolated reviewer also checks each numbered claim against the actual observation for changes
of subject, scope and meaning. Every number needs exactly one ordered decision and a reason.
A failed claim overrides an overall approval. These judgments are model assessments, not proof.

## Source quality

Each observation retains its ID. Repeated hosts, document origins and whitespace-normalized
copies share a support group, including transitive copies. This conservative grouping can
miss syndicated paraphrases. Separate groups alone do not prove editorial independence.
The reviewer considers source authority for the specific question. No domain is inherently trusted.
Explicit ISO dates after “expires”, “valid until” or “valid through” provide a freshness signal
at the UTC task checkpoint. Unknown dates remain unknown. Expired records and search leads
do not count as direct corroboration. Historical records can still be relevant to historical claims.

## Conflicts

Literal negation pairs join the field-value comparison as signals for an automatic cross-check.
The reviewer compares meaning across paraphrases and identifies unresolved conflicts by both
claim numbers. Invalid, duplicate or unbound pairs fail validation. A material unresolved
conflict blocks synthesis. Different periods, scopes and a faithfully reported disagreement
requested by the user should be distinguished from contradictions.

## Semantic coverage

The reviewer must address each question, the overall goal and each completion criterion.
Use one criterion per line. Beyond seven separate lines the remaining text forms a final group.
A missing or partial answer blocks synthesis, even with a matched quote. An explicitly requested
description of missing information can satisfy a criterion. Earlier saved tasks without itemized
coverage are reviewed again before synthesis. Completed historical reports remain readable.

## Confidence

The report groups identical conclusions and lists their source IDs. Only matched, reviewed
claims contribute eligible source groups. The labels distinguish pending, limited, contested,
single-source and corroborated support. A conflict or failed assessment overrides the count.
These are evidence strength categories. They are not calibrated probabilities of correctness.

## Final report critic

After local validation, an isolated tool-free call audits the entire candidate report,
including omissions outside the declared claims. It uses the configured model and the same
durable request, time and token budget. The host checks complete claim and requirement
decisions again. Only approved reports are published. Rejected drafts remain separate from
committed evidence. The report includes both assessments. Older completed tasks are unchanged.

## Bounded corrections

SealBot offers one automatic rewrite on new investigations. Clear the checkbox to stop on the
first critique. The host supports up to two, with zero for older saved tasks. Before rewriting,
it records the rejected draft, feedback and consumed allowance. A revision needs capacity for
both synthesis and another critique. It passes local validation again. Missing feedback, unchanged
text and citations, exhausted limits or a human decision stop automatic correction.
An explicit restart does not reset the allowance or increase the original permissions.

## Quality panel

Open a saved Deep Research task in the SealBot dashboard and choose **Quality**. The first
section shows the latest review, supported claims, question coverage, eligible source
groups, reported conflicts, rewrite count and remaining resources. The rows below separate
the report critique from the evidence review. Open an ID to see the captured excerpt.
A missing review means the item has not been assessed. Historic reports are not regraded.

## Comparison

The paired offline suite compares standard local validation with the additional research
checks on exactly the same claims and quotes. The local rules were developed using this
fixture. The figures measure regression behavior, not generalization to unseen questions.

| Local checks | Correct retained | Incorrect rejected |
| --- | ---: | ---: |
| Standard | 12 / 12 | 0 / 12 |
| Deep Research | 12 / 12 | 10 / 12 |

Country and month substitutions are the two errors that still pass local validation.
Semantic reviews address these questions separately. Scripted responses verify the workflow
and failure handling only. No live model or provider was used for this comparison.

## Reproduce

```powershell
dotnet test tests/SimpleAgent.Tests -c Release --filter FullyQualifiedName~ResearchBenchmarkTests --logger "console;verbosity=detailed"
```

This is a fixed offline regression suite. It exercises host checks without provider credentials.
Results describe only these cases. No estimates of live model accuracy follow from them.
