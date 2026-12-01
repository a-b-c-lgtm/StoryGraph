# Generated command catalogs and direct dispatch

Measured on 1 December 2026 against canonical SDK commit `76171f1ce5bad6c628ceacb296997027d200431d`. The before capture uses runtime method discovery and reflection dispatch. The after capture uses the source generator, generated parameter metadata, direct typed calls and synchronous dispatch wrappers that avoid an extra task allocation.

The SDK sample and workload definitions are the same in both captures. The stress fixture's nested static-command provider changes from private to internal so generated code can name it; its methods and workload are unchanged. Generator-specific test commands live in a separate tooling fixture and are absent from these benchmarks.

The isolated catalog initialization improved by 73–75%. End-to-end results are mixed: native dialogue startup improved, while the un-prewarmed cutscene total increased. The standard workload ranges overlap between builds, so this capture does not establish a broad runtime speedup.

## Release startup

Godot 4.7.2.stable.mono.official.ed1daf0bf, .NET SDK 9.0.302, Apple M2 Pro, macOS-27.2.1-arm64-arm-64bit-Mach-O. Each of four cases ran in seven fresh macOS Release processes, with three warm restarts per process and a 60 FPS cap. A non-activating native window rendered each trial. The driver alternated case order between trials. There were no SDK builds or tests running concurrently with these captures. The desktop was shared with other applications; native endpoint timings include that session variability.

All values below are medians in milliseconds. Change is relative to the reflection baseline; negative means faster. Registry initialization is measured by the prewarmed cases before scene load. End-to-end totals include that phase where present and exclude the fixture's settling waits.

| Cold measurement | Reflection | Generated | Change |
| --- | ---: | ---: | ---: |
| Dialogue command catalog initialization | 6.989 | 1.740 | -75.1% |
| Cutscene command catalog initialization | 6.581 | 1.779 | -73.0% |
| Dialogue scene load, catalog initially cold | 31.715 | 26.386 | -16.8% |
| Cutscene scene load, catalog initially cold | 41.075 | 38.733 | -5.7% |
| Dialogue load + mount + activation to draw | 88.601 | 82.406 | -7.0% |
| Cutscene load + mount + activation to draw | 103.205 | 112.826 | +9.3% |

Raw trial values, p95, maximums and environment metadata are retained under [before/startup](before/startup/summary.json) and [after/startup](after/startup/summary.json). Check the full distributions before interpreting small endpoint changes.

## Standard workloads

Five fresh headless Debug processes per profiling mode (`off`, `log`, `overlay`), with unchanged workload counts, hardware, engine and .NET versions. The table shows profiling-off medians in milliseconds. Per-run median ranges, p95 and allocations for all three modes are in the [complete comparison](standard-comparison.json).

| Workload | Reflection | Generated | Change |
| --- | ---: | ---: | ---: |
| Cold first dialogue, 8 beats | 35.789 | 41.035 | +14.7% |
| Warm first dialogue, 8 beats | 2.083 | 2.084 | +0.1% |
| Validate 1,000 beats | 2.252 | 2.415 | +7.2% |
| Warm first dialogue, 1,000 beats | 328.722 | 340.513 | +3.6% |
| Start with 17 directly referenced graphs | 132.280 | 142.097 | +7.4% |
| Restore 200-beat dialogue | 61.969 | 68.745 | +10.9% |
| Acknowledge dialogue, memory store | 0.021 | 0.023 | +5.6% |
| Acknowledge dialogue, file store | 9.030 | 9.078 | +0.5% |

The cold eight-beat run medians ranged from 35.45–43.16 ms before and 35.60–43.66 ms after, despite the higher after median in the table. Warm eight-beat dialogue stayed near 2.08 ms. Full per-run distributions are retained rather than treating small changes as deterministic.

These are SDK startup and persistence workloads, not a measurement of a complete game's frame rate. Removing command reflection does not establish complete Native AOT or console compatibility for Godot or a consuming project's storage implementation.

## Correctness and packaging

- [Isolated verification](verification.json): addon-only and sample Debug/ExportRelease builds, recovery, runtime/editor suites and clean shutdown.
- [Generator tests](command-generation-tests.json): real direct-call execution, metadata compatibility, cancellation, invalid signatures, command removal on rebuild and missing-import failures.
- [Live reload](live-reload.json): four external builds, four clean assembly unloads, generated command additions/removals and restored editor state.
- Standalone SQLite consumer build, transaction/recovery checks and paired storage fixtures passed with the generated catalog.
- All 29 independence guard tests and source-only addon/sample/SDK archive builds passed. Compiler tooling and Roslyn are excluded from runtime dependencies.

## Reproduction

```sh
python3 tools/package.py install sample
python3 tools/benchmark.py run --godot /path/to/godot --output /tmp/standard --repeats 5
python3 tools/stress.py --godot /path/to/godot --output /tmp/startup --cold-start-registry --repeats 7 --warm-starts 3 --background-window
python3 tools/benchmark.py compare /tmp/before /tmp/after --output /tmp/comparison.json
```

Complete transient logs and archives from this run remain under `/tmp/storygraph-commandgen-*`.
