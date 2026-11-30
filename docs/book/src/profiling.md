# Profiling reference

## Overlay fields

Use the labels below to read the live overlay. The default overlay samples twice a second. A host can supply snapshots on its own schedule.

| Overlay label | Snapshot field | What it measures |
| --- | --- | --- |
| **frame** | `FrameMs` | Godot's process-time monitor for the whole running game, shown in milliseconds. Godot 4.7.2 reports the largest process-time sample from its last roughly one-second reporting window, so consecutive overlay refreshes can show the same value. |
| **Tracked graphs** | `AuthoredGraphs` | Observed authored graph instances whose managed wrappers are still alive, counted once per Godot instance ID. Graphs the profiler has never observed are outside this count. |
| **copies** | `ExecutionCopies` | Graph resources in the distinct snapshots held by tracked durable runners, including directly referenced children and snapshots held by terminal runners. Runners sharing a snapshot count its graphs once. During a reload, both versions count until the older runners are released. |
| **Running** | `Executing` | Tracked durable runners executing a step at the instant of sampling. A step often starts and ends between refreshes, so use the timing rows to see work even if this stays at zero. |
| **dialogue** | `WaitingForPresentation` | Tracked durable runners paused at dialogue or a choice, waiting for a presentation response. |
| **operation** | `WaitingForOperation` | Tracked durable runners paused at an external wait, such as a timer or a host operation. |
| **Ready** | `Ready` | Active tracked durable runners outside the running, dialogue, and operation states, such as a runner created before its first step. |
| **terminal retained** | `TerminalRetained` | Tracked durable runners the profiler can still see even though they are inactive, such as a completed runner the host keeps for its result. Their graph copies still contribute to **copies**. |
| **dropped** | `DroppedRecords` | Cumulative number of records the file logger skipped because its queue was full. A positive value means the file capture has gaps. |
| **Log** | `LogError` | File logger error, shown only when writing the log fails. Quest execution can continue while the file capture is unavailable. |

Use **frame** to spot slow frames in the game. For example, `frame 12.0 ms` means Godot reported 12 ms of process time for the slowest sample in that window. To estimate StoryGraph's contribution to a spike, check the phase timings or correlate the timing records in the log with the frame samples. The frame reading alone cannot identify which subsystem caused the slowdown or give you an FPS reading. [Godot's process-time monitor](https://docs.godotengine.org/en/4.7/classes/class_performance.html#class-performance-constant-time-process), [Godot 4.7.2 sampling implementation](https://github.com/godotengine/godot/blob/ed1daf0bf/main/main.cpp#L4723-L4761)

## Timing rows

Each row summarizes one phase across the current capture. In `interpreter: 0.42 ms last / 1.80 peak (17)`, **last** is the latest completed measurement in milliseconds, **peak** is the largest measurement in milliseconds, and **(17)** is the number of measurements recorded for the phase. A row appears after its first measurement. The numbers stay visible between refreshes even when the graph is idle.

| Phase | What it measures |
| --- | --- |
| **early graph validation** | Authored graph checks at the start of the immediate `StorySession.Run` path. |
| **early scene bindings** | The same entry point's check that configured bindings and session components resolve within the current scene scope. |
| **activation slice** | Work in one staged startup phase on the Godot owner thread. Time between phases is excluded. |
| **structural validation** | Graph shape, links, command signatures and other authored-content checks. This can be nested in early validation, preflight or execution preparation. |
| **durable resource bindings** | Building identities for a scene invocation to encode and resolve durable resources. |
| **first durable segment** | Initial durable drive or restore and resume. For a staged fresh dialogue this measures the commit step after interpreter start and request setup. |
| **dialogue view** | Updating the bound dialogue controls. Rendering is measured separately by the startup benchmark. |
| **preflight** | Startup checks in the scene runner. |
| **durable validation** | Checks on the authored graph and its durable bindings before execution is prepared. |
| **baked revision lookup** | Attempts to retrieve the revision of a packaged graph. A cold lookup can include opening and decoding the export metadata. |
| **live revision calculation** | Computing the revision from graph content when a packaged revision is unavailable or disabled. |
| **preparation queue** | Registering or reprioritizing an already loaded graph reference. |
| **preparation slice** | Work the scene preparation queue performs in one process frame. |
| **snapshot reuse** | A durable execution found an existing snapshot with matching revisions and resource identities. The count records reuse events. |
| **execution preparation** | Building the execution snapshot and pinning content revisions. |
| **interpreter** | Time spent advancing the graph to its next suspension or outcome. Synchronous host queries called by the interpreter contribute to this time. |
| **checkpoint encoding** | Capturing interpreter state and preparing the detached checkpoint for the store. |
| **host persistence** | Time spent inside the host's commit call, including its serialization and synchronous save I/O. |
| **host operation** | Time spent in the host's synchronous operation reconciliation call. |
| **operation wait (elapsed)** | Wall-clock time from observed suspension to completion in this capture. It can span many frames and excludes time before the profiler observed the wait. Read it as wait duration, separate from CPU work. |

Revision timings are included in durable validation when the lookup or calculation occurs within that phase. Adding them to the parent timing would count that work twice.

## Start a capture

Import the `StoryGraphKit.Diagnostics` namespace. The host owns the capture, samples on its execution owner, and disposes it at shutdown:

```csharp
var capture = StoryProfiler.Start("server", "user://story-session-001.jsonl");
// On a low-frequency host timer, also suitable for a headless server:
StoryProfileSnapshot snapshot = capture.Sample();
// At orderly shutdown:
capture.Dispose();
```

Use a unique filename each time. Creating a capture never overwrites an existing log. If adding a `StoryProfileOverlay`, assign its `Profiler` before adding it to the tree. It samples twice a second by default. If the host samples already, set `AutoSample = false` and pass the same snapshot to `Display`. Use `Track(runner)` for existing durable runners and `ObserveGraph(graph)` for authored assets loaded by your own host. Runners created during capture and ready scene triggers register automatically. Snapshot state is process-local.

## File log

The JSON Lines snapshots also carry process-wide metrics that the overlay omits. `EngineResources` counts Godot resources across the process. `EngineMemoryBytes` reports Godot's static memory monitor, which can be unavailable in release builds. `ManagedHeapBytes` estimates memory occupied by managed objects at sampling time. `ManagedAllocatedBytes` is cumulative managed allocation across the process. Compare two samples to estimate allocation rate.

Records carry version, session, role, UTC timestamp, kind, graph and execution identifiers where available. The default log omits dialogue, participant fields, and command payloads. Use identifiers that do not encode secrets. Phase timings show elapsed synchronous work except for the explicitly labeled operation wait. A waiting interval may span many frames between records. An orderly close emits an end record with the final dropped count.

```sh
jq -c 'select(.Kind == "sample") | .Snapshot | {AuthoredGraphs, ExecutionCopies, TerminalRetained}' capture.jsonl
jq -s '[.[] | select(.Kind == "timing")] | sort_by(.ElapsedMs) | reverse | .[:5]' capture.jsonl
```

For deeper attribution, compare Godot's debugger monitors with a .NET CPU or allocation trace. Allocation totals show churn. A tracked instance count or process memory reading cannot assign precise retained bytes to individual graphs. Capture an idle baseline, first use in a fresh process, and repeated use with the same build.
