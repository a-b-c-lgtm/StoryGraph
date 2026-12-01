# Repeatable benchmarks

From the SDK checkout, install the current package into the sample, then run the benchmark driver on a quiet machine:

```sh
python3 tools/package.py install sample
python3 tools/benchmark.py run --godot /path/to/godot --output /tmp/story-before --repeats 5
python3 tools/benchmark.py run --godot /path/to/godot --output /tmp/story-after --repeats 5
python3 tools/benchmark.py compare /tmp/story-before /tmp/story-after --output /tmp/story-comparison.json
```

The driver builds Debug and uses a fresh process for each trial. It records SDK source hash, checkout, Godot, .NET, machine, and profiling mode. Raw JSON contains within-run medians, p95, managed allocation deltas, and post-teardown samples. The summary reports the median across process runs and the range of run medians. The file-store workload includes the sample store's synchronous writes. Use `--native` for an additional comparison with a rendered overlay. Use the same mode and fixture set before and after changing runtime code.

Investigate deterministic changes first, such as extra commits during idle or runners growing across cycles. Review timing spread before promoting a number to a CI limit. Compare pinned hardware and build settings for latency and allocation budgets. Keep correctness and clean shutdown tests as separate gates.

To measure [exported graph revision lookup](runtime.md#exported-graph-revisions) in an actual macOS Release export, install the matching Godot .NET export templates and run:

```sh
python3 tools/test_exported_revisions.py --godot /path/to/godot --output /tmp/story-exported-revisions
```

The driver verifies checkpoint compatibility in an isolated export, then alternates live hashing and baked lookup in fresh processes using the same 1,000-beat asset and in-memory store. It records start and restore latency and allocation. Those measurements begin after the authored resource is loaded. The driver drains retired test executions between samples, outside the measured intervals.

## Compare SQLite and whole-file persistence

The standalone sample in `sample/examples/sqlite/` demonstrates one checkpoint row per execution and an atomic fact patch. Run the same 16-quest workload with each backend:

```sh
python3 tools/benchmark_sqlite.py run --godot /path/to/godot --output /tmp/story-sqlite-comparison --repeats 5
```

Each batch performs 32 synchronous commits. Both backends receive the same checkpoints. The file backend rewrites the campaign document. SQLite updates the affected checkpoint row and changed facts in WAL mode with `synchronous=FULL`. The driver measures SDK checkpoint encoding, host serialization, and storage time separately. Use the JSON payload byte counts to compare how much data was serialized. SQLite transaction latency also includes SQL work and durability syncs.

To run the sample on its own, use `python3 tools/benchmark_sqlite.py prepare --output /tmp/story-sqlite-example` and follow `sample/examples/sqlite/README.md` to build and run the demo. The SQLite provider is restored only for the standalone example.

## Stress the game-facing runtime

Run the stress suite from the SDK checkout. The standard run builds an isolated macOS Release export and requires the matching Godot .NET export templates and a desktop session.

```sh
python3 tools/stress.py --godot /path/to/godot --output /tmp/story-stress-release
```

The macOS Release drivers enable an editor-only guard in their temporary export projects. It drains managed Godot resource finalizers before packing and between bounded batches of files. The drivers require the guard to complete and fail on engine diagnostics. The exported benchmark processes use their normal GC settings. The guard addresses a Godot .NET resource lifetime race during packing. [Godot issue #83762](https://github.com/godotengine/godot/issues/83762)

| Workload | What the driver measures |
| --- | --- |
| Dialogue and cutscene startup | The normal `StorySession` path in the basic dialogue and Signal House scenes. Each fresh process records its first start and eight starts with the same authored scene cached. It reports resource loading, scene mounting, time from activation to the first presented line and first rendered frame, and the worst observed frame interval around activation. Runs with the collector also report preflight, durable validation, and execution preparation. Signal House verifies the bound beacon effect and measures the response-to-next-line interval, including its authored wait. |
| Campaign residency | Three laps through 32 independently loaded scenes, each with a 64-beat graph. A campaign runner stays paused while each room finishes its own story. Compare a campaign that directly references all room graphs with a campaign that loads rooms on demand. The driver verifies room teardown and reports cached room graphs, tracked execution copies, managed heap, and process RSS at the end of each lap and after releasing the campaign. |
| Quest wake bursts | Twenty measured owner-thread ticks after three warm-up waves, at 1, 8, 32, and 128 waiting runners. Timers or a shared signal become ready together. Every runner completes precisely one synthetic effect and returns to its next wait. The driver measures interpreter, host operation, checkpoint encoding, and persistence time. The store is in memory, so the numbers capture runtime work without disk latency. |

Cold startup means first use in that process. The OS file cache may already be warm. Rendered runs use a 60 FPS cap. Frame intervals include pacing and other work on the frame. The presentation setup interval starts when the durable presentation is available and ends after the view processes it. An engine memory monitor can return zero in Release. Managed heap and RSS are separate measures and can move independently after collection.

For a quick run without export templates or a display:

```sh
python3 tools/stress.py --godot /path/to/godot --output /tmp/story-stress-smoke \
  --headless-debug --repeats 1 --rooms 3 --laps 2 --warm-starts 1 \
  --wake-runners 1 8 --wake-waves 3
```

Headless Debug runs omit rendered-first-frame metrics. Use `--help` to vary campaign size, laps, and wake burst sizes. The driver writes per-process JSON and engine logs, environment and fixture metadata, and a `summary.json` with median, p95, and maximum. Compare matching workload and build configurations across runs. Functional assertion failures and Godot shutdown diagnostics fail the suite. Latency and memory measurements are recorded for comparison.


### Isolate command registry startup

```sh
python3 tools/stress.py --godot /path/to/godot --output /tmp/story-cold-registry \
  --cold-start-registry --repeats 7 --warm-starts 1
```

This runs the two scene startup fixtures in fresh Release processes, with the collector enabled. The prewarmed cases initialize only the command registry before scene load and record that time separately. The fixture records registry readiness after load, before activation, and after presentation. It also records early graph validation, early scene binding checks, baked revision lookup, and live revision calculation. Baked lookup and live calculation can be nested inside durable validation.

Compare scene load and activation separately to see where the cost lands. The `load_mount_activation_to_draw_ms` field sums prewarm, load, mount, and activation-to-draw time in each trial. It excludes the fixture's settling frames.

### Account for immediate activation time

```sh
python3 tools/stress.py --godot /path/to/godot --output /tmp/story-activation \
  --activation-breakdown --repeats 7 --warm-starts 3
```

The fixture runs the prepared immediate trigger from the scene preparation benchmark. Each process measures its first activation and then completes and restarts the same interaction for the configured number of warm starts. The paired control uses the same build and aggregate profiler with exclusive tracing disabled.

Each per-trial row has `metrics.synchronous_activation_ms`, `exclusive_phase_ms`, and `accounting_delta_ms`. The total ends when the trigger call returns. Child phases are removed from their parent phases, so the phase values sum to the measured owner-thread wall time. `benchmark boundary` accounts for the start and return of the measured call. These values include first-use work and any pauses inside each timed call. The separate first-draw metric also includes rendering and frame pacing. Compare individual warm iterations when investigating intermittent startup spikes.

### Compare loading warm-up and exported validation

```sh
python3 tools/stress.py --godot /path/to/godot --output /tmp/story-activation-optimizations \
  --activation-optimizations --repeats 7 --warm-starts 3
```

This runs the same prepared immediate trigger with live structural validation, loading warm-up alone, export certificates alone, and both. Every case uses baked graph revisions. The fixture checks whether activation actually used the configured validation path. It records warm-up time separately under `loading_warmup_ms`. Compare the first activation across modes and the individual repeat activations within each mode.

### Profile scene-entry and preparation hitches

```sh
python3 tools/stress.py --godot /path/to/godot --output /tmp/story-entry \
  --scene-entry --repeats 7
```

The fixture loads and mounts the same three interactions in each case. It compares queue disabled, automatic preparation with and without step timing, loading warm-up, loading warm-up plus a probe of a different room's baked revision index, and targeted-only preparation. The baked revision probe runs before the measured scene load and leaves scene instantiation to the fixture.

Inspect each trial's `mount_phase_ms` for exclusive mount times, including creation of session components and dialogue views. `walking` records the elapsed process-frame interval and queue time for the same frame. `preparation_phases` records the total and longest individual queue step in each phase per frame. The probe-off comparison measures how per-step instrumentation affects reported queue timings. `walking_frames_until_selected_graph_ready` counts completed walking frames before the selected graph's snapshot is ready. The metric is absent when the graph is still unprepared at activation.

### Compare eager and prepared dialogue views

```sh
python3 tools/stress.py --godot /path/to/godot --output /tmp/story-views \
  --dialogue-view-preparation --background-window --repeats 7
```

The Release fixture mounts three sessions that use the same packaged dialogue scene. It compares eager view creation with an internal experiment that creates only the approached view during targeted interaction preparation. It measures both in fresh processes with and without the existing loading warm-up. The two graph-only hint cases prepare the same graph and leave deferred view creation to activation. They measure the fallback when a player interacts without a view preparation hint.

Check scene mount, peak queue slice, the frame that created the selected view, and activation to first draw. In each trial the fixture checks how many views are created and verifies that activation reuses an already prepared view. The experiment leaves the SDK's default presentation lifecycle unchanged.

On macOS, `--background-window` uses the temporary export's non-activating window mode. It requires the macOS command-line tools to build the test-only AppKit helper and sign the disposable app. The test window stays visible without taking keyboard focus so Godot can deliver the render callback used to measure first draw. Use `--case view-cold-deferred --repeats 1` for a single smoke run.

### Measure scene preparation

```sh
python3 tools/stress.py --godot /path/to/godot --output /tmp/story-preparation \
  --scene-preparation --repeats 5
```

The fixture compares unprepared activation, background preparation with immediate or staged activation, targeted-only preparation with staged activation, and a direct dialogue-view control. It mounts three interactions with 64, 64, and 384 beats. The queued cases give the largest graph an approach hint after two process frames and activate it after 45 frames by default. The targeted-only case disables automatic registration and prepares only the graph that receives the hint. Every case loads the same assets and renders the same dialogue. Use `--preparation-frames` to request the interaction sooner. Preparation uses a 1 ms budget.

Compare scene mount time, scene-entry frame, worst frame before activation, activation frame, and time to first line and draw. The driver also records queue work, how many graphs became ready, whether a prepared interaction was reused, peak owner-thread activation slice, frame numbers at the first line and draw, and a matching nine-frame observation window for all cases. It records the startup phase timings, including structural validation, provider collection, resource binding, the first durable segment, its checkpoint encoding and host commit, and presentation. The fixture leaves time between scene entry and activation without simulating a complex gameplay workload.

## Generated command catalog comparison

The [1 December 2026 capture](../../performance/2026-12-01/generated-commands/README.md) compares runtime reflection with build-time command metadata and direct typed dispatch, including standard Debug workloads and isolated Release catalog startup. It retains raw trials and verification evidence.

## Calls, queries and a real session graph

Use the dispatch suite to measure the command path explicitly:

```sh
python3 tools/benchmark_dispatch.py --godot /path/to/godot --output /tmp/story-dispatch --repeats 10
python3 tools/benchmark_dispatch.py --godot /path/to/godot --output /tmp/story-dispatch-ab --baseline-ref BASELINE_COMMIT --repeats 10
```

The default builds isolated macOS Release exports and runs them headlessly. `--headless-debug` provides a Debug variant without export templates. `--baseline-sdk /path/to/sdk` selects another self-contained checkout instead of a historical Git ref. Both builds receive identical current fixture sources; each installs its own SDK through its package installer. Historical source is extracted only into a temporary directory. The driver verifies identical fixture hashes, catalog IDs and workload counts.

The suite uses three fresh-process scenarios:

- **Commands:** primitive synchronous effects, typed resource/enum/vector/color arguments with invocation context and cancellation, completed `Task` commands and completed `Task<int>` results. Each runs with one and eight registered providers, alongside direct-call controls using the same method bodies.
- **Queries:** pure boolean and numeric queries, with consumed result checksums, one/eight providers and direct-call controls.
- **Graph:** an eight-beat graph executes two commands and two condition queries through the actual `StorySession` and durable host. A command-free eight-beat relay graph measures shared session work after the mixed graph. Regression tests exercise both rejected query branches.

Cold catalog construction and first dispatch are separate measurements. Warm direct/dispatch cases use four warmup batches followed by 32 measured batches of 512 operations. Graph cases use four warmup batches and twelve measured batches of four complete executions. Provider methods disable inlining, effects/counts and return checksums are verified, and query state must remain unchanged. The completed-task cases isolate dispatch/await overhead; they include no authored I/O or frame delay.

The comparison alternates baseline/current order each trial and rotates scenario order. All builds finish before measurement begins. Tiered compilation is disabled only in benchmark child processes to stabilize warmed code; cold figures include first-use JIT work in that configuration. Child settings do not change SDK or consumer project settings.

Raw JSON records batch timings normalized to nanoseconds per operation, managed allocations per operation on the owner thread, and collection counts for each generation. Warm summaries use the median of process medians and the median of within-process p95 batch costs. Cold p95 is calculated across fresh-process samples. A warm p95 describes batch-averaged costs; individual-call latency spikes can be larger. Retain per-process ranges and raw trials when interpreting differences.

These API measurements include validation, provider selection, argument conversion, context/token injection and dispatch. The real graph also includes preflight, live resource hashing, checkpoint work and lifecycle callbacks. Compare that graph with its command-free control before attributing an end-to-end change to dispatch alone.
