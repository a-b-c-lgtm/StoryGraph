# Command and query dispatch benchmarks

Measured on 1 December 2026. Ten fresh headless macOS Release processes per build and scenario, **60 processes total**. Baseline SDK commit: `76171f1ce5bad6c628ceacb296997027d200431d`. The current build uses generated metadata and direct typed calls. Both projects use identical current fixture sources and the same 22 command IDs; the driver checks those invariants.

The fixtures cover commands, queries and a real session graph. This fills the gap in the earlier command-free eight-beat benchmark. The SDK runtime/addon code is unchanged by this benchmark addition.

## Dispatch results

Values are medians of per-process median batch costs, normalized to **microseconds per operation**. Allocations are managed bytes on the owner thread per operation. Change is relative to reflection; negative means faster. Every warm case performs four warmup batches followed by 32 measured batches of 512 operations.

| Public API workload | Reflection µs | Generated µs | Change | Allocated bytes, before → after |
| --- | ---: | ---: | ---: | ---: |
| Synchronous primitive command, 1 provider | 1.021 | 0.793 | -22.3% | 704 → 632 |
| Synchronous primitive command, 8 providers | 1.026 | 0.863 | -15.9% | 704 → 632 |
| Typed resource/enum command, 1 provider | 4.042 | 3.102 | -23.3% | 1080 → 936 |
| Typed resource/enum command, 8 providers | 4.222 | 3.768 | -10.7% | 1080 → 936 |
| Completed Task command, 1 provider | 0.780 | 0.575 | -26.3% | 728 → 536 |
| Completed Task command, 8 providers | 0.843 | 0.601 | -28.7% | 728 → 536 |
| Completed Task<int> command, 1 provider | 0.790 | 0.585 | -26.0% | 800 → 704 |
| Completed Task<int> command, 8 providers | 0.854 | 0.616 | -27.9% | 800 → 704 |
| Boolean query, 1 provider | 0.926 | 0.850 | -8.2% | 752 → 680 |
| Boolean query, 8 providers | 0.977 | 0.823 | -15.8% | 752 → 680 |
| Numeric query, 1 provider | 0.579 | 0.470 | -18.9% | 696 → 632 |
| Numeric query, 8 providers | 0.635 | 0.494 | -22.3% | 696 → 632 |

These rows include argument validation/conversion, provider selection, invocation-context/cancellation injection and calling/awaiting. The completed-task providers complete immediately, separating dispatch overhead from authored waits or I/O. Direct-call controls execute the same non-inlined method bodies and consume results; they are retained in [the complete comparison](comparison.json).

## Real session and command-free control

The mixed graph has eight authored beats, two commands and two condition queries. The first command consumes resource/enum/vector/color/string arguments plus context and cancellation; the second returns a completed Task. Its conditions execute boolean and numeric queries. It runs through StorySession and its normal durable host with in-memory state. Negative-path regression checks prove each query can route to the rejected outcome. The command-free control uses eight entry/relay/finish beats and the same session after the mixed workload.

Each warm graph case performs four warmup batches and twelve measured batches of four complete executions. Values below are milliseconds per execution.

| Session workload | Reflection ms | Generated ms | Change |
| --- | ---: | ---: | ---: |
| First mixed graph execution | 157.788 | 147.853 | -6.3% |
| Warm mixed graph | 5.434 | 5.472 | +0.7% |
| Warm command-free graph | 1.430 | 1.264 | -11.6% |

The warm mixed-graph median is essentially unchanged. Its process medians ranged from 4.916–6.231 ms before and 4.781–6.299 ms after. A preliminary run without the extra control reported a higher mixed-graph median; this repeat shows why the raw ranges and interleaving matter. Individual call savings are small compared with complete graph work such as preflight, live resource hashing, checkpoint handling and lifecycle callbacks. The command-free graph has different data and checkpoint work, so its time difference cannot be treated as isolated dispatch cost.

Warm mixed-graph allocations were 1114646 → 1113662 bytes per execution. Across the measured batches, median Gen0 collection counts were 6 → 7; Gen1/Gen2 counts are retained in the JSON. These observations do not attribute timing differences to GC.

## Cold work and measurement configuration

Catalog construction is measured before any StoryCall/provider is created, with a check that the registry was unprepared. First command/query invocation is timed separately, before warmup. Cold rows include first-use JIT work. Their p95 is calculated across the ten fresh-process samples. See [the summary](summary.json) for all three catalog measurements and the first-invocation results.

For the command scenario, catalog construction measured 7.787 → 3.438 ms, with 4686912 → 10664 managed bytes allocated. The six benchmark commands are present in both catalogs, so these cold values have a different fixture from the earlier capture.

Godot `4.7.2.stable.mono.official.ed1daf0bf`, .NET SDK `9.0.302`, Apple M2 Pro, macOS-27.2.1-arm64-arm-64bit-Mach-O. JIT tiering is disabled only in benchmark children to stabilize warmed code. All builds finish before measurement; baseline/current order alternates and scenario order rotates between trials. No other SDK tests or builds ran during these captures. The shared desktop can still introduce scheduling variation.

Warm p95 values describe batch-averaged costs and are summarized as the median of the per-process p95s. They are not individual-call tail latencies. All effects, invocation counts, task results and query checksums are verified. Source hashes, fixture hashes, catalog IDs, allocation counts, collection counts and raw per-process JSON are retained.

## Verification and reproduction

[Full isolated SDK verification](verification.json) passed: addon/sample Debug and ExportRelease builds, 259 runtime checks, 54 editor checks, recovery, clean shutdown and four live assembly reloads. Six comparison-guard tests reject invalid schemas, failed correctness checks, mismatched catalogs and mismatched workload counts. SDK independence checks passed. The installed game addon is unchanged.

```sh
python3 tools/benchmark_dispatch.py --godot /path/to/godot --output /tmp/dispatch-ab --baseline-ref 76171f1ce5bad6c628ceacb296997027d200431d --repeats 10
```

Use `--headless-debug` without export templates. The [protocol documentation](../../../book/src/benchmarks.md#calls-queries-and-a-real-session-graph) describes the workloads, controls and statistics. Full transient logs remain under `/tmp/storygraph-dispatch-control-release`.
