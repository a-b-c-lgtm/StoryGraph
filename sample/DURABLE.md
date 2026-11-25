# Durable quest: save, close, reopen, resume

Open `scenes/DurableQuest.tscn` with F6, or select **Durable quest** from F5.
The graph is [Quest.tres](content/Durable/Quest.tres): instructions → wait for an
offering → grant a reward → record the rewarded fact → closing dialogue → finish.
Both herders must acknowledge each dialogue request.

## Try recovery yourself

1. Start with **Reset this sample's save** if you want a fresh quest.
2. Click **Player A: acknowledge**, then close and reopen the app (or press
   **Reload from disk**). The request ID is unchanged; A remains acknowledged.
3. Click **Player B: acknowledge**. The quest now waits for an offering.
4. Close/reopen again. The offering wait returns, with its subscription recreated.
5. Click **Place the offering**. One reward is saved before the final line appears.
6. Close/reopen at this line. The same request returns and the reward count is one.
7. Acknowledge as A and B to finish. Further reloads preserve completion and the
   single reward. Reset explicitly starts over.

The save is `user://durable-quest.json` in this sample project's Godot user-data
directory. Reset deletes only that file; basic dialogue never uses it. To test
an OS-process restart, actually close Godot's running game and launch it again.
The reload button rebuilds the host/store from disk without restarting the app.

## What the extra code does

| File | Responsibility |
| --- | --- |
| [DurableQuestDemo.cs](scripts/DurableQuestDemo.cs) | Local controls, notification-driven UI, reload/reset, teardown |
| [DurableQuestContent.cs](examples/DurableQuestContent.cs) | Load the authored graph, resolve resource identity, create/restore the runner |
| [ReferenceQuestHost.cs](examples/ReferenceQuestHost.cs) | Authenticate replies, aggregate persisted acknowledgements, publish after commit, reconcile commands and release subscriptions |
| [DurableQuestStore.cs](examples/DurableQuestStore.cs) | Atomic checkpoint/fact patches, offering state, reward and receipt storage |
| [DurableQuestWorld.cs](examples/DurableQuestWorld.cs) | Check retained world state and subscribe on the owner; enqueue completion when the offering arrives |

The playable scene really uses `ReferenceQuestHost`; it is not just test scaffolding.
The buttons map `connection-a`/`connection-b` to stable identities `a`/`b` at the
host boundary. They represent two authenticated connections, not actual network
clients. Replace that mapping and publisher with your server's authentication and
transport. Roster membership is stable here; disconnects do not remove a required
acknowledgement. There are no character control locks in this UI.

## Persistence boundaries

StoryGraph creates operation identities and checkpoints the continuation before
calling providers. `IStoryDurableStore.Commit` compares the execution revision and
fact versions, applies only the changed facts, and stores the next checkpoint in
one write. The UI subscribes to `DurableChanged`; it does not poll JSON checkpoint
copies every frame.

`GrantReward(operationId)` persists the inventory change **and** its deduplication
receipt in one document replacement. If the process stops after that write but
before the interpreter records completion, restoring the pending operation calls
it again with the same ID. The receipt prevents a second reward. Saving only the
reward counter, or saving the receipt separately, would not provide this guarantee.

Offering state is retained on disk independently of temporary subscriptions.
`CheckAndSubscribe` checks that state and registers its callback on the same
serialized owner. Callbacks enqueue IDs; `PumpCompletions` delivers them after
provider dispatch, avoiding interpreter reentrancy. Completion and detach dispose
the subscriptions. Detach retains progress; it does not abandon the quest.

The store uses flushed temporary-file writes and same-directory replacement, and
updates its in-memory document only after a successful write. It is intentionally
a **single-owner local-file example**, not a multiwriter database or a distributed
save service. Production servers must provide ownership/fencing, transactions,
error recovery, schema/content migrations and backup/power-loss policies suitable
for their storage. An incompatible save is reported rather than silently reset.

## What belongs to StoryGraph?

The SDK provides the interpreter, checkpoint validation, operation identities,
participant/presentation contracts and notifications. This sample supplies the
storage backend, world service, reward ledger, connection mapping and UI. None
of those sample files are installed as part of the addon, and the default scene
adapter still does not save checkpoints to disk.

An existing game save system can implement these contracts; you do not need a
second save system. However, it must save the quest continuation and safe effect
receipts in addition to inventory if you want these recovery guarantees.

## Automated evidence

The isolated SDK verifier runs both playable scenes. It also runs this exact
store, reference host and graph across separate `sample-write`, `sample-effect`
and `sample-restore` processes. The effect stage deliberately throws immediately
after persisting the reward, before recording operation completion, then exits
cleanly. The third process reconciles that saved intent, verifies one reward,
restores a partial acknowledgement, and completes the quest. This is a deterministic
failure injection at the crash boundary, not an operating-system power-loss test.
