# What the checks establish

The [Lean models](https://github.com/rweritz/Chrono/tree/main/verification/Chrono) describe period geometry, sparse points, stepwise changes, arithmetic and aggregation. Theorems apply to those definitions. Earlier stepwise semantics also appear in the historical architecture decisions. See [the unified design](../adr/0003-unified-timeseries.md) for the current API.

The [vector generator](https://github.com/rweritz/Chrono/blob/main/verification/Main.lean) connects the models to C#. [LeanReferenceTest](https://github.com/rweritz/Chrono/blob/main/tests/Chrono.TimeSeries.Test/LeanReferenceTest.cs) compares production behavior with [checked-in examples](https://github.com/rweritz/Chrono/tree/main/verification/vectors). Passing these cases gives evidence for the sampled inputs. A proof about a model cannot establish correctness of all C# executions.

## Reproduce the comparison

Install the repository's .NET SDK and Lean toolchain. From the repository root run

```sh
cd verification
lake build
lake exe vectors --check
cd ..
dotnet test tests/Chrono.TimeSeries.Test --filter FullyQualifiedName~LeanReferenceTest
```

For separate measurements see [storage benchmarks](../users/benchmarks.md) and [Workbench release checks](../validation/README.md).
