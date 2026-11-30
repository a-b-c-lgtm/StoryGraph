# Durable execution and multiplayer hosts

Short conversations and long-running quests use `StoryDurableRunner`, driving the existing `StoryExecution` interpreter. `StorySession` is the local scene/presentation adapter for that same runner. There is no conversation-only transaction mode.

## Choosing an integration

The [two playable samples](sample/README.md) distinguish a [minimal conversation](sample/BASIC.md) that restarts at entry from a [saved shared quest](sample/DURABLE.md) that resumes its continuation. The SDK has no default disk/database save backend. An idempotent game inventory can make rewards safe to replay, but inventory alone does not retain quest cursors, operation identities or participant acknowledgements.

## Contracts

Implement `IStoryDurableStore`, `IStoryDurableHost`, and `IStoryCheckpointBindings`. Start the runner with unique execution and scope identities. Serialize `LastDurable` using the consumer's save format. `FromCheckpoint` validates the complete graph closure, cursor, call stack, inputs and pending envelope without effects; call `Resume` explicitly to reconcile operations. An incompatible checkpoint remains available to the consumer with graph/beat diagnostics. Migration or resetting is a deliberate consumer decision.

`StoryResourceCheckpointBindings` supplies typed scalar/vector/colour codecs, host-resolved resource identities and executable-content fingerprints. Embedded invocation resources are resolved through the authored invocation's deterministic binding table. Graph layout is excluded from runtime fingerprints. Consumer command/payload schema changes must be included in consumer revision policy. Reference resolution must be side-effect-free and must never require loading client presentation scenes.

Durable actions must be awaited. Untracked parallel actions and commands without a durable provider are rejected during preflight. Coordinate independent executions through provider state/events. Core actions remain SetFact, Wait and CallCommand.

## Exported graph revisions

When the Story Graph editor plugin is enabled, exporting a game adds a revision index for its saved graph assets. In exported games, the built-in scene runner and default `StoryResourceCheckpointBindings` use that index automatically. Set `story_graph/durability/use_exported_revisions` to `false` to opt out. A host can pass `useExportedRevisions: true` or `false` to its bindings to override the project setting. To opt out through `project.godot`, add this key to its `[story_graph]` section.

```ini
[story_graph]
durability/use_exported_revisions=false
```

Baked revisions assume that packaged graphs and their referenced resources stay immutable in the running game. Use live revisions for a host that edits cached graph resources, overrides or remaps them at runtime, or uses an export transform that changes their fingerprinted properties. For example, a host can use live bindings for modded graph packs. The index records the same content hash as live validation. Checkpoint fields and graph IDs are independent of the index format.

Editor play and hot reload always compute live revisions from the current resources. The next export rebuilds the index from saved assets and dependencies. Graphs created in code, detached loads, scene-local graph copies, and graphs without a usable index fall back to live calculation. The export step also records a structural validation certificate for eligible graphs. Packaged runtime code checks the certificate and matching shipped command contract before reusing it. Command calls with consumer argument validators remain eligible for live validation. Host command support, live scene bindings, invocation input validation and checkpoint cursor checks still run at runtime. To opt out of structural certification while keeping baked revisions, set `story_graph/validation/use_exported_structure` to false.

### Inspect export metadata

Exports store a UTF-8 `.idx` sidecar for each owner resource or scene under `res://addons/story_graph/.revisions-v2/`. That directory version identifies the revision algorithm. An index starts with `STORYGRAPH-REVISIONS`, a tab and the encoding version `2`. Each following line contains a 64-character revision hash, a structural validation certificate, and a resource path, separated by tabs. A `-` marks an entry that retains live structural validation. Version 1 indexes remain readable and provide only revisions. Lines use LF. The path escapes backslash, tab, carriage return and newline as `\\`, `\t`, `\r` and `\n`. A scene or resource can own several embedded graphs, whose paths include their `::` subresource IDs.

Re-export with the current editor plugin to bake revision algorithm 2 and structural certificates. Missing, invalid and unsupported indexes fall back to live hashing and structural validation.

Use the same bindings as the runner, so the report reflects its per-binding override. In an exported game's debug console or logging code, query a loaded graph. For an embedded graph, use the instance assigned to the owning scene or resource.

```csharp
var info = bindings.InspectRevision(graph);
GD.Print($"{info.Status} {info.ResourcePath} {info.IndexPath ?? "(no index)"} {info.Revision}");

if (StoryResourceCheckpointBindings.ReadExportedRevisionIndex(graph.ResourcePath) is { } text)
    System.IO.File.WriteAllText(ProjectSettings.GlobalizePath("user://story-revisions.idx"), text);
```

Inspection reports the effective revision and the reason for a live fallback, including a detached resource, missing entry, malformed index or unsupported version. It calculates a live revision when needed. Call it on the Godot owner thread when diagnosing a lookup. The dump reads from the mounted export, including files packed inside a PCK.

Use the SDK CLI to read the dumped file or the extracted sidecars. Pass a directory to inspect its `.idx` files recursively, or pass `-` to read one index from standard input.

```sh
python3 tools/dump_revision_index.py story-revisions.idx
python3 tools/dump_revision_index.py extracted/addons/story_graph/.revisions-v2 --json
```

### Durable argument format

The default bindings encode resolved command arguments and graph inputs as versioned, typed strings. The host still chooses how to persist the checkpoint. The default codec and live revision hashing now run without a JSON serializer. Use a fresh save when upgrading from the previous default bindings. Revision algorithm 2 produces new hashes, and the argument decoder expects the new encoding.

## Recovery protocol

1. Route side-effect-free graph steps and stage fact changes.
2. Persist pending operation identity, resolved arguments, clock deadline (when relevant), participant context, and continuation before dispatch.
3. Reconcile the same operation ID with the provider. The provider atomically checks state/subscribes to events, or returns its stored effect result. IDs identify occurrences: later calls or loop visits get different IDs; retries retain the original ID.
4. Persist completion/result before advancing. Save the next continuation before its next effect is dispatched.

The store must atomically compare the execution revision and fact read versions, apply only the fact write patch, and persist the checkpoint. The host serializes ownership and callbacks per execution. Queue completion delivery rather than re-entering the runner during dispatch or persistence. Horizontal ownership transfer requires consumer fencing; transport delivery does not establish execution ownership.

When effects and checkpoints share a store, combine their authoritative state through the consumer's transaction/ledger. Otherwise atomically persist the irreversible effect and its operation-ID/result ledger together, then reconcile after a crash. Acknowledgement alone never guarantees exactly-once side effects. Save failure freezes the runner; recreate it from the last committed checkpoint to recover. An ambiguous persistence failure must be resolved by reloading the actual store, rather than assuming the last in-memory acknowledgement is authoritative.

`Complete(id, result)` accepts only the current suspended operation. Duplicate or stale completions cannot advance twice. Results and suspension descriptors are consumer-owned strings (JSON may be used). The provider can expose persisted results through queries. Failures retain the operation for diagnosis; retry/reset policy belongs to the host.

Timers persist an explicit host clock domain and deadline. `Resume` polls/reconciles; it never substitutes wall time for campaign time. A scheduler may call it when a timer expires. No scene timer/task/delegate is serialized.

## Participants and presentation

Quest scope, initiating actor, contributors, audience, required responders and control capture are independent. `StoryParticipantContext` carries opaque stable participant/group/policy identities, policy revision and serializable consumer data. The initiating participant may be empty. Annotated providers can accept an injected `StoryInvocationContext`; it is not an authored argument. Hosts authenticate network requests before supplying context.

`StoryPresentationRequest` persists a unique request ID, speaker/text/choice identities, context, audience, required/control participant lists and `PolicyState`. Hosts implement authored policy references through `ConfigurePresentation` and `Respond`. Configuration must be side-effect-free; actually present the persisted request afterward. Authenticate responses, enforce eligibility and aggregate acknowledgements/votes. Return updated policy state even while waiting for others. Duplicate acknowledgements cannot count toward another participant. The interpreter receives one resolved outcome and remains sequential.

A host must persist stable campaign identities rather than transient connection IDs. Define solo/cooperative membership, joining/leaving/replacement and policy changes explicitly. Disconnects must not silently shrink contribution requirements. Revalidate contribution eligibility, inventory debit and irreversible binding atomically in consumer mechanics. The parent graph awaits the condition and determines what follows.

`ReleasePresentation` releases visual/control capture while retaining the quest/request. `Detach` also releases operation subscriptions and freezes the in-memory driver while retaining the saved continuation. Hosts implement the idempotent `ReleaseOperation` cleanup hook. `Abandon` explicitly persists abandonment. Neither scene unloading nor disconnect implies abandonment. Hosts recreate local visuals from the saved request; the core owns no control locks, scene tree or multiplayer transport.

## Durable notifications

`DurableChanged` delivers a `StoryDurableChange` containing immutable `StoryDurableInfo` and a `Committed` or `Restored` kind. `DurableInfo` is a cheap allocation-free value getter; it contains execution/scope identity, committed revision, suspension state, request/operation identity and status, clock/deadline, and abandonment. Revision zero means no checkpoint. `StorySession` forwards the same event and metadata for local hosts.

Notifications run synchronously on the execution owner after a driver call unwinds. Multiple saves inside one call are coalesced into one notification for the latest committed state. A validated restore emits `Restored` without effects or a new commit. Duplicate/stale completions and rejected responses emit nothing. Detachment releases local resources and preserves durable metadata; explicit abandonment persists a terminal change.

The runner captures one checkpoint candidate per commit and hands the store a detached copy. It publishes its private candidate after the store returns successfully. The runner copies checkpoint data directly. The host still chooses its save encoding and storage implementation.

A failed save emits no uncommitted state. If a later step fails after an earlier successful save in the same call, the last successful commit is still announced and the original exception propagates. A notification therefore means that the indicated revision is durable, not that every step in the call succeeded. `Presentation` and `Operation` also return defensive copies from that last durable snapshot, including after a failed save.

Subscribe, then read `DurableInfo` when attaching an observer to an existing runner; for a presentation, fetch one envelope only when needed. Notifications are local observation hints, not durable messages or a transport acknowledgement. Reconnects still require an explicit resync. Use execution ID and revision to deduplicate resyncs.

Use synchronous handlers; enqueue asynchronous work with its own error handling rather than async-void subscribers. Handlers must queue commands onto the execution owner. Calling runner mutation methods during delivery is rejected without faulting the quest. Every subscriber is isolated: exceptions are reported through `NotificationFailed` and `LastNotificationError`, do not undo a successful commit, and do not prevent other subscribers from observing it. Diagnostic subscribers are isolated too. Never advance the low-level interpreter directly.

Schedule timers from `Clock`/`Deadline` when the operation is suspended, then call `Resume` when due. Gameplay subscriptions deliver `Complete`. The local UTC host awaits deadlines with cancellation instead of polling every frame. The SDK still owns no campaign clock, multiplayer transport, or background scheduler.

## Reference host and allocation boundaries

The compiled [ReferenceQuestHost example](sample/examples/ReferenceQuestHost.cs) powers the [playable durable quest](sample/DURABLE.md), including a retained signal, receipt-backed reward, and shared presentation. Supply an atomic store, an authoritative check-and-subscribe service, a server-authenticated connection-to-participant mapping, and a transport publisher. The publisher must route presentation data only to the persisted audience; the example passes metadata and presentation data, never a campaign checkpoint.

Call `Start` or `RestoreAndResume` on the execution owner. Subscription callbacks enqueue operation IDs; drain `PumpCompletions` on that owner rather than reentering the interpreter. `Reply` derives participant identity from the server mapping, then lets the saved policy aggregate replies. `ReleaseOperation` disposes subscriptions after completion, detach, or abandonment. `DurableChanged` calls `PublishCurrent` after a durable boundary; a failed first save publishes nothing. Publishing failures are observer errors and can be retried explicitly without advancing the graph. For reconnects, explicitly republish with `force: true`. The example policy snapshots an eligible party for each request, requires all members for dialogue acknowledgements and designates its first member to answer choices. Replace that sample policy with the game's authored policies.

`Presentation`, `Operation` and `LastDurable` return detached copies and allocate. Retrieve them after transitions, due timers or reconnects, rather than polling every dormant execution every frame. Inspect `DurableInfo.State` first when selecting an authoritative envelope. The reference publisher checks cheap `DurableInfo` metadata, then retrieves a presentation only when the notification describes an actionable request. `HasQueuedCompletions` is a cheap queue check. The reference host subscribes to `DurableChanged` rather than manually publishing after each driver method.

## Local conversations and migration

`StorySession` uses the same durable protocol. Its scene adapter invokes registered providers with cancellation and presents persisted requests through the existing dialogue view. Built-in state is memory-only; implement `ReadVersionedFact`, `LoadCheckpoint`, `CommitCheckpoint` and `ExecuteOperation` on `StoryHostAdapter` for campaign persistence and effect deduplication. A local presentation adapter explicitly uses the UTC clock. Headless hosts can select a different domain.

Previously committed fact/effect segments survive cancellation and later failures. Consumer services snapshot/commit/rollback individual provider operations. There is no root-wide Begin/Commit transaction. Deferred after-completion callbacks are transient presentation/navigation helpers; authoritative work requiring crash recovery must use persisted provider operations or a consumer-owned durable outbox.

## Editor rehearsal

Rehearsal uses the same checkpoint-capable interpreter with sandbox effects and manual condition/completion simulation. Export and restore JSON from the rehearsal controls. Operation occurrence identity survives export/restore. `StoryHostIntegration.CreateRehearsalEffects` and `CreateRehearsalBindings` are optional consumer fixture hooks; their implementations must remain sandbox-only. Simulated completion is not validation of gameplay mechanics. Test authoritative mechanics in the consumer.

## Verification

`python3 tools/verify.py --godot /path/to/Godot` builds isolated addon debug/release consumers, imports an isolated sample, exercises write/crash/restore in separate headless processes, and runs runtime/editor regressions. Engine errors and leaked resources are fatal, including shutdown-only diagnostics; no resource-error exclusion is applied. A minimal script-load shutdown regression protects the lazy initialization of `StoryPredicate.Children`. `tools/test_independence.py` and `tools/independence.py` guard the reusable boundary. Multiplayer fixtures cover persisted two-participant acknowledgements; games supply authenticated contribution rules and multi-client integration tests.
