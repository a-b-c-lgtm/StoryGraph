# StoryGraph performance baseline and comparison

Captured 29 November 2026 on Apple M2 Pro using Godot 4.7.2.stable.mono.official.ed1daf0bf and .NET SDK 9.0.302. Both runs used the same deterministic fixtures in Debug. Each mode used five fresh Godot processes. The numbers below are medians across processes of the within-process statistic. See [before](before/summary.json), [after](after/summary.json), and [comparison](comparison.json) for per-mode summaries, and the JSON files beside them for individual trials and environment provenance. The source hashes distinguish the pre-optimization and optimized working trees.

| Workload with profiling off | Before median | After median | Before p95 | After p95 |
| --- | ---: | ---: | ---: | ---: |
| Warm first dialogue, 8 beats | 4.67 ms | 2.21 ms | 21.28 ms | 6.65 ms |
| Validate 100 beats | 2.55 ms | 0.22 ms | 2.74 ms | 0.23 ms |
| Validate 1,000 beats | 222.94 ms | 2.31 ms | 226.20 ms | 2.38 ms |
| Warm first dialogue, 1,000 beats | 1076.66 ms | 366.62 ms | 1122.54 ms | 381.89 ms |
| Start with 17 directly referenced graphs | 275.37 ms | 144.09 ms | 307.92 ms | 162.89 ms |
| Restore a 200-beat dialogue | 212.46 ms | 134.72 ms | 231.17 ms | 164.66 ms |
| Acknowledge dialogue, memory store | 0.033 ms | 0.030 ms | 0.042 ms | 0.033 ms |
| Acknowledge dialogue, reference file store | 10.01 ms | 9.98 ms | 10.10 ms | 10.12 ms |

Managed allocations on the execution owner for the 1,000-beat start went from **124.0 MB to 62.8 MB**. These are bytes allocated during startup. Managed heap size and process resident memory are independent measurements.

Across 61 calls to resume a still-waiting SDK timer, commits went from **61 to 0**. The deadline and already committed intent remain available for recovery. Dialogue still uses 2 commits per acknowledgement in this fixture. The file store remains dominated by its own writes. Differences in that workload were small relative to run-to-run spread.

The optimization uses the existing beat index for link validation and setup, reuses content revisions verified during initialization to pin the execution snapshot, and skips redundant writes for unchanged SDK timer waits. Restore still validates saved content revisions. Custom durable providers still reconcile using their original protocol.

| Optimized capture mode | 1,000-beat startup | In-memory acknowledgement |
| --- | ---: | ---: |
| off | 366.62 ms | 0.030 ms |
| log | 351.90 ms | 0.034 ms |
| overlay | 343.02 ms | 0.037 ms |

The overlay benchmark refreshes the overlay in a headless process and also writes a log. It does not measure GPU rendering cost. The modes run in groups, and compatibility tests also ran on the machine during part of the capture. Treat small differences between modes as noise. A separate native tutorial run verified the rendered overlay and file output. The tutorial started with three execution copies under direct graph references and one in the on-demand variant. Both completed with one durable reward. Copies after benchmark teardown stayed at three in each sampled capture, corresponding to the three runners intentionally kept alive by the fixture. That result checks this workload rather than ruling out leaks in arbitrary hosts.

Two early baseline attempts and one optimized overlay attempt hit a Godot C# resource-handle diagnostic during repeated fingerprinting of synthetic assets. The dataset uses five clean trials per mode and the same authored-resource lifetime guard in both builds. The optimized overlay mode was rerun separately after that failure. The benchmark driver still rejects engine errors. The transient runtime diagnostic resembles the engine issue tracked in [Godot #124498](https://github.com/godotengine/godot/issues/124498). Separate live editor verification passed after keeping the previous Library resources alive across refresh and assembly reload. The final editor scan cleanup releases temporary Godot collections and variants promptly. It landed after the timed runtime dataset and is outside those measured paths.

Large graph startup remains the most expensive SDK workload in this capture. The next measurement should isolate the default resource fingerprint traversal and its temporary allocations before changing serialization or checkpoint compatibility. Use independently loaded scene flows where the campaign does not need to retain a child graph. Use [the benchmark chapter](../../book/src/benchmarks.md) to reproduce the suite and compare future commits.

## Compatibility verification

The final isolated SDK run passed the independence checks, Debug and ExportRelease builds, 197 runtime checks, 43 editor checks, process recovery, clean shutdown, and four live C# reloads followed by editor session restoration. The campaign also completed in a clean project assembled from the tutorial's file list.

## Godot resource lifetime follow-up

StoryGraph now disposes temporary Godot values during fingerprinting and editor traversal, retains the authored resource instances during direct edits, and indexes text graph declarations without loading their resources. Related Godot .NET handle diagnostics are tracked in [Godot #83762](https://github.com/godotengine/godot/issues/83762) and [Godot #124498](https://github.com/godotengine/godot/issues/124498).

The isolated SDK passed all 17 stages, including 197 runtime checks, 46 editor checks, and live assembly reload. Three fresh overlay benchmark processes exited cleanly. A checkpoint created before the resource lifetime changes also recovered without duplicating the reward. See [verification.json](verification.json) for the follow-up results.

## Final-build benchmark

The final StoryGraph 0.12.0 build completed all 15 headless Debug trials on 29 November 2026, with five fresh Godot processes per mode. The comparison tool confirmed the same hardware, platform, .NET SDK, Godot version, modes, trial count, and workloads as the original baseline. Every trial exited without engine diagnostics or dropped profiling records. The benchmark used the default GC configuration.

The table uses median latency and p95 as defined above. The intermediate column preserves the first optimization pass for reference.

| Profiling off | Baseline median | Intermediate median | Final median | Final change from baseline | Baseline p95 | Final p95 |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Cold first dialogue, 8 beats | 55.25 ms | 52.92 ms | 53.82 ms | -2.6% | 55.25 ms | 53.82 ms |
| Warm first dialogue, 8 beats | 4.67 ms | 2.21 ms | 2.16 ms | -53.6% | 21.28 ms | 13.77 ms |
| Validate 100 beats | 2.55 ms | 0.22 ms | 0.23 ms | -91.1% | 2.74 ms | 0.39 ms |
| Warm first dialogue, 100 beats | 83.14 ms | 39.11 ms | 36.86 ms | -55.7% | 108.92 ms | 49.25 ms |
| Validate 1,000 beats | 222.94 ms | 2.31 ms | 2.40 ms | -98.9% | 226.20 ms | 2.57 ms |
| Warm first dialogue, 1,000 beats | 1076.66 ms | 366.62 ms | 326.13 ms | -69.7% | 1122.54 ms | 354.28 ms |
| Start with 17 directly referenced graphs | 275.37 ms | 144.09 ms | 138.55 ms | -49.7% | 307.92 ms | 146.98 ms |
| Start first child on demand | 5.87 ms | 2.94 ms | 2.89 ms | -50.8% | 23.94 ms | 13.01 ms |
| Restore a 200-beat dialogue | 212.46 ms | 134.72 ms | 128.92 ms | -39.3% | 231.17 ms | 146.50 ms |
| Acknowledge dialogue, memory store | 0.033 ms | 0.030 ms | 0.030 ms | -10.2% | 0.042 ms | 0.037 ms |
| Acknowledge dialogue, reference file store | 10.01 ms | 9.98 ms | 9.93 ms | -0.7% | 10.10 ms | 10.42 ms |

With profiling off, the 1,000-beat startup allocated **53.1 MB** on the execution thread, down from **124.0 MB** in the baseline and **62.8 MB** in the intermediate build. That is 57.2% less than baseline. The final warm 8-beat p95 rose from 6.65 ms to 13.77 ms relative to the intermediate capture, with a median close to the intermediate result. Both final latency measures stayed below the baseline. File-backed acknowledgement remained near 10 ms. The final build made zero commits across 61 resumes of an unchanged timer in every trial, down from 61 at baseline. Dialogue still used two commits per acknowledgement.

| Mode | 1,000-beat startup baseline → final | In-memory acknowledgement baseline → final |
| --- | ---: | ---: |
| off | 1076.66 → 326.13 ms | 0.033 → 0.030 ms |
| log | 1183.75 → 334.21 ms | 0.037 → 0.036 ms |
| overlay | 1092.25 → 356.42 ms | 0.040 → 0.039 ms |

Modes ran in groups. These timings describe the headless runs, so they include overlay refresh work and omit GPU rendering costs.

| Mode | Managed heap after teardown baseline → final | Process resident memory baseline → final | Godot resources baseline → final |
| --- | ---: | ---: | ---: |
| off | 4.9 → 5.3 MB | 243.5 → 197.3 MB | 14 → 14 |
| log | 5.2 → 5.8 MB | 190.6 → 233.6 MB | 14 → 14 |
| overlay | 5.3 → 5.9 MB | 247.8 → 241.2 MB | 15 → 15 |

The memory table uses the median of the fifth teardown cycle across processes. Final managed heap snapshots were higher in each mode, while resident memory varied by mode. With logging or the overlay enabled, every final teardown sample showed the three execution copies the fixture keeps alive. The resource counts matched the baseline in every mode. These are post-collection snapshots for this workload.

The [final summary](final/summary.json), [environment metadata](final/environment.json), and per-trial JSON in the same directory retain the raw results. The [baseline-to-final comparison](baseline-to-final.json) includes all timings and allocations across all three modes.

## Export-time graph revisions

Compared live hashing with baked lookup in the same macOS arm64 Release export on Apple M2 Pro. Each mode ran in five fresh processes with interleaved trial order and twelve warm measurements per workload per process. Timings start after loading the 1,000-beat graph and use an in-memory store. The fixture drains retired executions between samples, outside the timed interval.

| Workload | Live median | Baked median | Live p95 | Baked p95 | Managed allocations, live → baked |
| --- | ---: | ---: | ---: | ---: | ---: |
| Start to first dialogue | 217.88 ms | 6.75 ms | 286.19 ms | 12.98 ms | 55.2 → 1.6 MB |
| Restore saved dialogue | 451.28 ms | 6.66 ms | 486.54 ms | 7.82 ms | 108.8 → 1.6 MB |

Lookups preserve the original checkpoint revision format. The Release smoke test compared baked and live hashes for standalone and embedded graphs and for a campaign that shares external resources across child graphs. It also restored a live-hashed checkpoint. Detached and dynamic graphs exercised the runtime fallback. Separate cross-version recovery restored a checkpoint written by the pre-feature SDK without repeating its reward.

The ten accepted benchmark processes exited cleanly with default GC settings. An earlier stress fixture hit a Godot native finalizer crash at shutdown. The final fixture releases benchmark executions between timed samples and gives their finalizers time to drain before shutdown.

See the [Release summary](exported-revisions/release/summary.json), [environment](exported-revisions/release/environment.json), and individual trials in the same directory.

### Live fallback comparison

The standard headless Debug suite ran five clean processes per mode with no dropped profiler records. The Debug suite uses live hashing. Compare these medians with the preceding 0.12.0 capture to check the cost of the fallback.

| Profiling mode | 1,000-beat startup previous → current | 200-beat restore previous → current |
| --- | ---: | ---: |
| off | 326.13 → 337.58 ms | 128.92 → 128.77 ms |
| log | 334.21 → 347.23 ms | 128.18 → 130.66 ms |
| overlay | 356.42 → 342.29 ms | 131.79 → 127.15 ms |

The 1,000-beat startup median moved between −4.0% and +3.9% across the three modes, with allocations near 53.1 MB throughout. The timings vary by mode and do not establish a consistent change in the fallback.

See the [Debug summary](exported-revisions/debug/summary.json) and [comparison with the preceding capture](exported-revisions/debug/comparison.json) for all workloads.

## Shared execution snapshots

Five fresh headless Debug processes per graph size on Apple M2 Pro measured runners at the first dialogue after managed collection. Each process loaded one authored graph, then sampled with 0, 1, 8, and 32 runners. A fixture codec computed the graph revision once before sampling to isolate retained snapshot and runner memory. Both captures used the same fixture and default GC settings. The copy-count assertion changed to expect one shared snapshot.

| Beats | 32 runners, managed heap added | 32 runners, process footprint added |
| ---: | ---: | ---: |
| 8 | 1.17 → 0.51 MB | 0.29 → 0.05 MB |
| 100 | 6.73 → 0.67 MB | 5.26 → 0.15 MB |
| 1,000 | 61.59 → 2.44 MB | 111.61 → 2.10 MB |

For the 1,000-beat graph, the median managed increment between 8 and 32 runners fell from 1.93 MB to about 15 KB per additional runner. The first runner still holds one graph snapshot. The profiler counted 32 graph copies at baseline and one with sharing. When the last runner was released, the tracked copy count returned to zero. All 15 processes in each capture exited cleanly. The heap and footprint measurements overlap.

The [baseline](shared-snapshots/before/summary.json) and [shared snapshot](shared-snapshots/after/summary.json) summaries include every phase and the ranges across processes. The individual trials and environment records are in the same directories.

## Checkpoint copy optimization

The benchmark advances all active quests sequentially on the same owner frame. Each quest commits its dialogue acknowledgement and the next continuation. The file-backed fixture times host JSON serialization separately from file write, flush, and atomic replacement. It rewrites the full campaign document per commit. The in-memory fixture uses the same checkpoint workload. Both captures used headless Debug on Apple M2 Pro, with five fresh processes per fixture and mode and 20 measured batches per process after warmup. The numbers are medians across each process’s medians.

| Quests | Store | Full save | SDK encoding before → after | Total before → after |
| ---: | --- | ---: | ---: | ---: |
| 1 | memory | 2.5 KB | 0.30 → 0.08 ms | 0.35 → 0.11 ms |
| 1 | file | 2.5 KB | 0.35 → 0.09 ms | 9.95 → 9.81 ms |
| 8 | memory | 211.0 KB | 8.25 → 0.78 ms | 8.40 → 0.87 ms |
| 8 | file | 211.0 KB | 17.63 → 1.54 ms | 107.13 → 87.03 ms |
| 16 | memory | 1.11 MB | 51.44 → 2.98 ms | 51.86 → 3.61 ms |
| 16 | file | 1.11 MB | 34.49 → 3.79 ms | 238.13 → 193.91 ms |

The 16-quest case uses 1,024 facts and eight nested calls per quest. Each batch still makes 32 commits, and the file-backed fixture writes 35.6 MB per batch in both captures. Host serialization in that case measured 37.32 ms before and 34.05 ms after. File I/O measured 164.88 ms before and 155.98 ms after. File persistence still dominates that batch. The in-memory batch allocated 34.1 MB on the owner thread before and 4.35 MB after.

Each run retained the same checkpoint sizes and commit counts. All 30 optimized processes exited cleanly. The SDK tests exercise store and public-object mutation, failure after an acknowledgement commits, and recovery after an interrupted effect.

See the [baseline](checkpoint-copy/before/summary.json) and [optimized](checkpoint-copy/after/summary.json) summaries for p95 and spread. Individual trials and environment metadata are in the same directories.

## SQLite checkpoint store

The standalone SDK example compares SQLite with the same 16-quest whole-file fixture used above. It ran in headless Debug on Apple M2 Pro. Each backend used five fresh processes and 20 measured batches per process. Both backends performed 32 synchronous commits per batch and persisted the same 52,057-byte checkpoint for each quest. The whole-file save was 1,113,894 bytes. SQLite stored the unchanged world data separately and updated only the current execution and fact patch. SQLite 3.53.3 used WAL with `synchronous=FULL`.

| Per batch, median | Whole-file JSON | SQLite |
| --- | ---: | ---: |
| Total | 194.93 ms | 15.38 ms |
| StoryGraph encoding | 3.52 ms | 3.71 ms |
| Host JSON serialization | 33.47 ms | 4.71 ms |
| Storage | 157.16 ms | 5.61 ms |
| JSON payload submitted to storage | 35.65 MB | 1.67 MB |

Total p95 was 231.67 ms for whole-file JSON and 17.21 ms for SQLite. File storage time covers write, flush, and replacement. SQLite storage time includes the SQL statements and transaction commit. JSON payload bytes measure application serialization. The benchmark does not measure physical database or WAL write volume.

The driver checked a rejected checkpoint transaction rolled back its fact patch. A second process resumed after an interruption following a durable reward grant and finished without granting a second coin.

See the [raw comparison](sqlite-checkpoints/summary.json) and [reproduction instructions](../../../sample/examples/sqlite/README.md). Individual trials and environment metadata are beside the summary.

## Game-facing runtime stress

The stress suite ran all 14 workload configurations in three fresh macOS Release processes each on Apple M2 Pro. Startup ran with rendering and a 60 FPS cap. Campaign and wake workloads used the same Release export in headless mode. The final 42 processes all exited cleanly. An earlier test fixture stalled in a rendered cutscene. The final fixture observes draw completion without resuming scene logic from the draw callback, and bounds the waits for rendering and the cutscene response.

| Startup, collector off | Cold activation to first presented frame | Warm activation to first presented frame | Cold worst frame interval, median |
| --- | ---: | ---: | ---: |
| Dialogue | 43.79 ms | 3.10 ms | 57.11 ms |
| Scene-bound cutscene | 65.44 ms | 4.15 ms | 78.91 ms |

Cold startup means first use in a fresh process. Scene-load and mount timings are recorded separately from activation. The profiled cases also report preflight, durable validation, preparation, and the interval from the durable presentation to the view.

| Residency after 96 visits | Cached room graphs | Tracked graph copies | Managed heap |
| --- | ---: | ---: | ---: |
| Direct references | 32 | 33 | 10.51 MB |
| On demand | 0 | 1 | 3.95 MB |

The room checks passed after each lap. Both modes released all tracked graph copies and cached room graphs when the campaign was dropped. RSS remained above its initial sample in both modes. See the raw residency samples for the full footprint.

| Waiting quests | Timer tick median / p95 | Event tick median / p95 |
| ---: | ---: | ---: |
| 1 | 0.19 / 0.83 ms | 0.22 / 1.09 ms |
| 8 | 0.79 / 1.75 ms | 1.16 / 3.03 ms |
| 32 | 2.71 / 11.30 ms | 3.58 / 11.86 ms |
| 128 | 8.48 / 21.35 ms | 17.70 / 30.86 ms |

Each waiting quest completed exactly one effect per tick and suspended again. The 128-quest event case made 640 in-memory commits per tick. Its checkpoint encoding phase had a 9.54 ms median. Wake results exclude disk I/O and report wall time on the execution owner.

See the [stress summary](runtime-stress/summary.json), the individual trials and environment metadata beside it, and the [reproduction commands](../../book/src/benchmarks.md#stress-the-game-facing-runtime).

### Cold-start command registry isolation

Ran seven fresh macOS Release processes per configuration on the baseline hardware, with the collector on and a 60 FPS cap. The prewarmed processes initialized only the command registry before loading the scene. In all 14 control processes, the registry was cold before scene load and ready immediately after it. Deserializing a `StoryCall.CommandId` consults the registry to initialize command arguments.

| Cold median (ms) | Dialogue baseline | Dialogue control | Dialogue prewarmed | Cutscene baseline | Cutscene control | Cutscene prewarmed |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Registry prewarm | — | — | 6.93 | — | — | 6.50 |
| Scene resource load | 30.10 | 28.57 | 21.73 | 36.26 | 36.97 | 30.79 |
| Activation to first line | 44.66 | 41.46 | 42.64 | 60.89 | 58.64 | 61.43 |
| Activation to first draw | 50.89 | 47.57 | 45.69 | 65.33 | 63.91 | 66.54 |
| Prewarm + load + mount + activation to draw | 96.72 | 93.24 | 89.17 | 119.82 | 119.05 | 120.37 |
| Early graph validation | — | 5.36 | 5.72 | — | 7.23 | 7.35 |
| Early scene binding check | — | 0.41 | 0.43 | — | 0.74 | 0.77 |
| Durable validation | 10.27 | 9.86 | 10.39 | 25.04 | 24.33 | 25.34 |
| Baked revision lookup within durable validation | — | 8.89 | 9.36 | — | 9.30 | 9.81 |

The earlier baseline had three processes per case and did not time the new subphases. Combined totals sum the measured phases within each trial and exclude frame waits between fixture phases. Prewarming moved about 6–7 ms out of scene load. Changes in activation-to-first-draw were smaller than the spread of individual trials and went in opposite directions for the two scenes.

Both fixtures used baked revisions throughout, with one lookup per dialogue and two per cutscene. Runtime revision calculation occurred zero times. Warm control lookups took 0.17 ms and 0.22 ms, respectively. The cold lookup includes reading and decoding export metadata. This experiment did not isolate file access, JSON initialization, or CLR first-use costs within the lookup.

See the [raw results](cold-start-registry/summary.json) and [reproduction command](../../book/src/benchmarks.md#isolate-command-registry-startup).

### Text revision index versus JSON

The text index preserves the existing content hash and its live fallback. The comparison uses the registry-untouched control from each run, with seven fresh macOS Release processes per scene, the profiler enabled and a 60 FPS cap. All 28 text-index trials, including the registry-prewarmed variants, used baked revisions without a live calculation.

| Median (ms) | Dialogue JSON | Dialogue text | Cutscene JSON | Cutscene text |
| --- | ---: | ---: | ---: | ---: |
| Cold baked lookup | 8.89 | 2.17 | 9.30 | 2.10 |
| Warm baked lookup | 0.17 | 0.13 | 0.22 | 0.19 |
| Cold durable validation, including lookup | 9.86 | 3.22 | 24.32 | 24.42 |
| Cold activation to first line | 41.46 | 38.31 | 58.64 | 59.16 |
| Cold activation to first draw | 47.57 | 44.07 | 63.91 | 65.03 |

Cold baked lookup saved 6.72 ms for dialogue and 7.20 ms for the cutscene. The earlier JSON phase probe put about 7 ms inside the first deserialization and about 1 ms in Godot file access. In the cutscene, the median durable-validation time after subtracting lookup rose from 14.95 ms to 22.32 ms. The cutscene exercises the unchanged durable argument codec, which still uses `System.Text.Json`. The timings are consistent with first-use work shifting to that codec. This run did not time the codec independently. First-draw timings also include frame pacing. One text dialogue trial drew its first frame at 89.63 ms, so the lower median did not extend to every trial.

See the [JSON baseline](cold-start-registry/summary.json), [text results](text-revision-index/summary.json), and [reproduction command](../../book/src/benchmarks.md#isolate-command-registry-startup).

### Durable arguments without JSON

Reran the same rendered macOS Release fixtures on Apple M2 Pro with seven fresh processes per configuration, the profiler enabled and a 60 FPS cap. These are the registry-untouched cutscene medians. All 28 trials used baked revisions. One earlier export was discarded after Godot reported a native handle error. The fresh export and all measured processes finished cleanly with checks enabled.

| Cutscene cold median (ms) | JSON index and codec | Text index, JSON codec | Text index, typed codec |
| --- | ---: | ---: | ---: |
| Baked revision lookup | 9.30 | 2.10 | 2.10 |
| Durable validation, including lookup | 24.32 | 24.42 | 3.81 |
| Activation to first line | 58.64 | 59.16 | 39.11 |
| Activation to first draw | 63.91 | 65.03 | 45.39 |

The typed arguments reduced the time to first line by 20.06 ms against the preceding text-index build. These startup fixtures use baked revisions, so the table does not measure the new live hashing algorithm. Fresh-save tests cover live and baked revision agreement and recovery across a process interruption.

See the [raw startup results](no-runtime-json/summary.json) and [reproduction command](../../book/src/benchmarks.md#isolate-command-registry-startup).

The separate codec probe timed the two validation round-trips before the first line, with seven fresh Release control processes on each build. It used the same outer encode/decode timers as the JSON investigation. The median sum is calculated per trial. The codec probe also discarded an export with the native handle diagnostic and used a clean rerun.

| Cold argument validation median (ms) | JSON codec | Typed codec |
| --- | ---: | ---: |
| Encode | 19.09 | 0.21 |
| Decode | 4.66 | 0.63 |
| Encode and decode combined | 23.61 | 0.84 |

See the individual [JSON](no-runtime-json/codec-before/) and [typed codec](no-runtime-json/codec-after/) trials.

### Godot .NET export handle race

The failing exports logged `gchandle.is_released()` from the Godot resource finalizer and `Handle is not initialized` from its handle-swap bridge during pack creation. Godot can hit this sequence when native code reacquires a ref-counted resource after its managed weak target has been collected and before its finalizer has finished. The export occasionally returned exit code zero despite errors, so the driver checks the diagnostics as well as the exit code. [Godot issue #83762](https://github.com/godotengine/godot/issues/83762)

An isolated scan variant reproduced the error in all four trials. Retaining the resources visited by StoryGraph still failed in four matched trials. The final benchmark driver drains finalizers and holds bounded no-GC regions during packing in the disposable editor process. Each fresh export must log completion of the guard, and the driver rejects engine errors, native crash banners and shutdown leaks. Measured game processes use ordinary collection.

The full Release suite passed all 42 processes from a single clean export. The on-demand residency fixture keeps each `PackedScene` wrapper alive through instantiation and drains queued finalizers after forced collection before loading the next room. The fixture measures released room graphs and keeps the same teardown assertions.

The finished guard also passed the 28-process cold-start benchmark and the separate export regression with a 1,000-beat graph, checkpoint restore and index inspection. The full SDK verification passed. Two additional full stress runs packed cleanly and later stopped because a warm windowed trial missed the rendered-frame callback. The export guard reported success for both packages.
