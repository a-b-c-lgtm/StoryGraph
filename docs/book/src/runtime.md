# Runtime architecture and authoring

A StoryGraph execution starts at **Entry**, resolves authored links, and advances until it needs input, waits for a host operation, or finishes. Treat the definition and its outcome as the invocation contract. Pointing a game resource at an individual StoryBeat to play it splits orchestration between the game and the graph. Authors then lose the ability to see and rehearse that sequence as a whole.

Scene triggers, packed scenes, autoloads, and host caches can retain authored resources. A directly referenced child loads with its parent. Durable runners using the same authored root and content version share a snapshot of the graph and its directly referenced children, including their link indexes. Each runner owns its cursor, call stack, facts, inputs, and pending work. A dormant child branch still contributes to the closure. Separate independent content by stable IDs or paths if loading on demand is important. A direct call is useful for a short sequence whose result the caller needs. An independent quest is useful when its lifespan or save scope differs from its caller's.

Store facts and continuations in the game's authoritative state. Scope campaign facts deliberately and give checkpoints stable graph and execution identities. Resume from relevant events or deadlines. Once a runner's subscriptions are released and its continuation is saved, the host can release it and recreate it on demand if it can still detect the wake event. In a replicated game the host decides progress, and clients render presentation and send authenticated replies.

Let graphs orchestrate gameplay while providers implement mechanics, such as opening a door or moving a camera. A logical wait can have little idle CPU cost and still retain a snapshot, scene bindings, and authored assets. Review who owns completed runners, and verify release with repeated teardown. See the SDK's `AUTHORING_RULES.md`, `CONVERSATION_HOST.md`, and `DURABLE_EXECUTION.md` for detailed contracts.

## Snapshot lifetime and hot reload

When an authored graph or a child changes, the next durable runner takes a new snapshot. Existing runners continue on the graph structure and child versions they started with. The snapshot cache uses weak references, so old versions can be collected once the last execution releases them. A completed or detached runner still holds its snapshot while the host holds that runner.

`Current`, `CurrentGraph`, `FollowingChoice`, and `PendingAction` return detached inspection resources. Canonical fact and character definitions and consumer-owned resource references retain their host identity. Keep those shared assets stable during execution. Use inputs, facts, and commands to vary behavior between runners. Hosts with custom checkpoint bindings must return a revision that changes with executable graph content.

## Budget preparation for a scene

Add one `StoryPreparationQueue` under the scene root to opt in. The queue uses its parent as the scope unless you assign `Scope`. Authored `StoryTrigger` descendants register their already loaded graph references as they become ready. A host that assembles a scene at runtime can call `Register(graph)` once its queue enters the tree. Queue registration does not load assets or search the scene tree.

Set `FrameBudgetMs` for the whole queue. The default is 1 ms. To account for the rest of the game's work, give the queue a late Godot process priority and set `AvailableFrameBudget` to return the headroom the host wants to spend that frame. Returning zero pauses preparation, including work requested by an interaction. A zero `FrameBudgetMs` disables preparation for activation. The budget limits when a slice starts another step. A native Godot call or first-use managed work can still exceed it.

Add a `StoryPreparationZone` as a child of an `Area2D` or `Area3D`, assign its `Trigger`, and add a collision shape to the area. Set the area's collision mask to your player body's layer. Entering the area requests preparation for that trigger. A scripted interaction can request the same work with `trigger.PrioritizePreparation()`.

Leave the queue's `RegisterSceneGraphs` enabled to prepare scene graphs in the background and move the approached interaction ahead of automatic work. Turn it off to prepare only graphs requested by gameplay hints, manually registered by the host, or activated directly. Both modes use the same budget. A trigger activated before its graph is ready waits for the snapshot under that budget and uses regular startup for any unfinished interaction preparation.

The hint also resolves the trigger's authored command-provider paths ahead of time. In exports with baked revisions, it collects the graph's possible finish outcomes for checking against the current definition. The trigger exposes `IsInteractionPrepared` for debugging. A scene hierarchy change, a provider-path edit, or an invalidated or evicted graph snapshot can make the preparation stale. Activation then uses current scene references. Dynamic provider collection, live validation, inputs, and persistence still run at activation. Entering the zone never starts a story or writes a checkpoint.

For graph-only work, a custom host can call `queue.Register(graph)`, use `queue.Prioritize(graph)`, and await `queue.PrepareForActivation(graph, cancellationToken)`. Failed preparation leaves the normal activation path available.

A queued trigger stages live activation by default. It reserves the session, validates the invocation and its live providers, assembles the runner, and commits the first dialogue request before showing it on a later frame. Staged startup reduces owner-thread spikes at the cost of extra frames before the first line. Use `StageActivation = false` on the queue to retain immediate activation after preparation. Custom scene integrations can opt in through `StorySession.RunStaged` or `StartStaged`.

The split protects the frame budget only between phases. A synchronous host save, a large validation pass, or a long sequence of immediate operations can still exceed a frame on its own. Treat those times as part of the game's frame budget.

The queue builds immutable execution snapshots. Live binding checks, invocation inputs, checkpoint commits and effects run when the trigger activates. The queue retains up to `MaxReadyGraphs` snapshots and drops its work on scene exit. Activation checks the current revision and canonical resource identities before reusing a snapshot. Call `Invalidate(rootGraph)` when the host is about to edit a live graph or replace part of its dependency closure. Live hashing checks revisions again before publishing a snapshot, and mutable packaged content should use live revisions.

Use `PendingCount`, `ReadyCount`, `PreparedActivations`, `WaitingActivations`, `PeakFrameMilliseconds` and `OverBudgetFrames` to inspect the queue. For several loaded scenes, place one queue at a common scope if they need to share a budget.

## Warm up activation during loading

Call and await `StoryWarmup.PrepareAsync(GetTree())` on the Godot owner thread before enabling player input.

```csharp
await StoryWarmup.PrepareAsync(GetTree());
```

StoryGraph prepares, starts, and completes a small built-in interaction in a private viewport with an in-memory host. This exercises local runner startup, presentation, and checkpoint code so .NET can compile those paths during loading. It uses no game graph, save store, scene integration, or command providers. Repeated calls for the same tree share the work. The call can span several frames. Profile its loading cost separately from interaction latency.

The probe covers the built-in immediate dialogue path. Your custom providers, storage, and view code can have their own first-use costs. Keep scene graph preparation enabled where snapshot creation is also on the interaction path.

## Exported graph revisions

A durable checkpoint records a content revision for the root graph and each graph it calls. On restore, StoryGraph compares those revisions before applying the saved continuation. With the editor plugin enabled, Godot exports include revisions computed from the saved graph assets and their dependencies. Exported games use those baked revisions by default, saving a resource traversal at startup and restore. Runtime checks still validate the inputs, host command support, and saved execution position where applicable.

The exporter also checks graph structure and records a validation certificate in the same index. An immutable packaged graph with a matching certificate skips structural scans during activation. Graphs containing commands require a match with the shipped command signatures. Graphs with custom argument validators keep live structural validation. Scene bindings, invocation inputs, durable provider support, and checkpoint compatibility still run on the live activation path.

Editor play and hot reload validate and compute revisions from the current resources. In exported games, generated or detached graphs and assets without a usable baked revision use live hashing. A missing or incompatible validation certificate also falls back to a live structural scan. Re-export after saving changes to packaged graph content or its dependencies.

Leave the default enabled if the game changes quest state through inputs, facts, and commands. If it modifies or replaces packaged graph resources or their referenced resources at runtime, turn off baked lookup in `project.godot`. Add the key to the existing `[story_graph]` section if you already have one.

```ini
[story_graph]
durability/use_exported_revisions=false
```

A custom host can override the setting for a particular set of bindings with `new StoryResourceCheckpointBindings(useExportedRevisions: false)`. This lets it use live hashing for modded content while using baked revisions for the base game.

Set `story_graph/validation/use_exported_structure=false` to keep structural validation live while retaining baked revisions. The project-wide baked revision opt-out also turns off certification reuse.

### Debug a revision lookup

Use `bindings.InspectRevision(graph)` with the loaded graph instance and the same `StoryResourceCheckpointBindings` as the runner. The report includes the resource path, the sidecar path when applicable, the effective revision, and a status such as `Baked`, `DetachedResource`, `UnsupportedFormat` or `LiveByConfiguration`. Inspection may calculate a live hash, so run it on the Godot owner thread when investigating an issue.

The following code dumps the index from the mounted export.

```csharp
if (StoryResourceCheckpointBindings.ReadExportedRevisionIndex(graph.ResourcePath) is { } text)
    System.IO.File.WriteAllText(ProjectSettings.GlobalizePath("user://story-revisions.idx"), text);
```

From the SDK checkout, run `python3 tools/dump_revision_index.py story-revisions.idx`. Use `--json` for machine-readable output. The CLI also accepts an extracted directory of indexes or `-` for standard input.

The index file encoding remains at version 1. The current revision algorithm is version 2 and uses the same hash for baked and live calculation. Re-export the game to bake the new revisions. Use a fresh save when upgrading from the earlier default bindings, which used different hashes and argument strings. A missing, invalid or unsupported index uses live hashing.
