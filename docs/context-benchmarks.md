# SealBot context benchmarks

[README](../Readme.md) · [Context controls](sealbot.md#compact-and-pin) ·
[Fixtures and assertions](../tests/SealBot.Tests/ContextBenchmarkTests.cs)

## Reproduce the offline run

Run from the repository root with the [Windows build prerequisites](build.md).

```powershell
dotnet test tests/SealBot.Tests -c Release --filter FullyQualifiedName~ContextBenchmarkTests --logger "console;verbosity=detailed"
```

Look for the `CONTEXT` lines. The test uses the same local `o200k_base` tokenizer and reference
builder as SealBot. No network request, model-generated summary or live user data is involved.

## Results

Each synthetic conversation has seven target excerpts. They cover the original goal, a restriction,
a decision, an exact mass with a decimal separator, an open action, a pinned exception and the latest
answer. The 150- and 250-pair cases interleave numbered batches to compete with factual notes.

| Language | Pairs | Full text tokens | Compact tokens | Last 12 pairs | Compact reference |
| --- | ---: | ---: | ---: | ---: | ---: |
| English | 50 | 5,218 | 334 | 1/7 | 7/7 |
| Russian | 80 | 9,581 | 372 | 1/7 | 7/7 |
| English with batch IDs | 150 | 15,683 | 314 | 1/7 | 7/7 |
| Russian with batch IDs | 250 | 29,349 | 348 | 1/7 | 7/7 |

The full baseline serializes every visible pair to JSON. The recent-only baseline simply takes the
last 12 pairs. The compact reference includes one exact pin, a local summary and recent exchanges.
The test requires all seven excerpts, a smaller reference than one quarter of full text, no private
source labels, and identical replay after rebuilding the saved conversation under the same settings.
It calls compaction explicitly so shorter fixtures exercise the same logic.

Earlier runs lost the mass in both numbered cases. Explicit factual statements now take priority
over lines containing incidental numbers. A negative control shows that an unmarked ferry schedule
can disappear unless pinned. A small-window case checks that a large reopened conversation can
shrink before its first follow-up in a 2,048-token window.

## Interpretation

These measurements cover local text retention. The fixtures have repetitive background material and
deliberately place most targets early. The numbers cannot predict savings on a provider invoice,
quality of the final answer or the rate at which real instructions survive. The model still receives
instructions, tools, the new question and possibly images. A continuation ID can also refer to
state at the provider. Use the context inspector and Trace to examine a specific conversation.
