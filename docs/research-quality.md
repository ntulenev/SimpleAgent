# Research quality

[Deep Research](deep-research.md) · [Evaluation](evaluation.md)

The [paired benchmark](../build/AutonomousPilot/Fixtures/research/quality.json) contains twelve
questions. Each has one recorded source, a supported conclusion and an erroneous interpretation
of the same quotation. The scoring harness sends only the question and one candidate to the
host validator. It checks correct retention and error detection separately. A third control
removes the claim from the answer. All such mismatches must fail.

## Reproduce

```powershell
dotnet test tests/SimpleAgent.Tests -c Release --filter FullyQualifiedName~ResearchBenchmarkTests --logger "console;verbosity=detailed"
```

This is a fixed offline regression suite. It exercises host checks without provider credentials.
Results describe only these cases. No estimates of live model accuracy follow from them.
