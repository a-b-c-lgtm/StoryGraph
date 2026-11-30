# 3. Save and resume

The tutorial's `DurableQuestStore` is a small file-backed host store for campaign progress and fact state. Copy `sample/examples/DurableQuestStore.cs`, `ReferenceQuestHost.cs`, and `HarborWorld.cs` when assembling the standalone walkthrough. Keep the local scene sessions on their default in-memory adapter.

1. Start a fresh campaign. In the shell's `Open`, restore the saved execution identity and use the same graph, resource identities, and scope. If there is no save, construct and start a new runner.
2. When changing place or repairing the beacon, save the world state before notifying the waiting runner. On restore the host checks the retained signal before subscribing. This lets a world event that was already saved satisfy a restored wait.
3. Keep reward and operation receipt in the same save update. If the host sees the same operation ID again, it returns completion without paying a second token.
4. Quit at the lighthouse after the local inspection, while the campaign waits at repair. Reopen the sample and choose the same variant. The scene should be Lighthouse and the campaign should wait at repair. Finish the campaign and restart again. You should still have one token.

A game with its own save system can restart short replayable conversations at Entry. Use a durable continuation where resuming the exact wait, dialogue, or operation matters. A production multiplayer host supplies its own authoritative store, participant authentication, clock, and subscription cleanup. See `DURABLE_EXECUTION.md` in the SDK for the host contracts.

StoryGraph's default bindings encode resolved arguments and graph inputs as versioned, typed strings. Your store chooses the checkpoint's serialization and storage. This format change and revision algorithm 2 require a fresh save when upgrading from an SDK that used the earlier default bindings.

For packaged games, see [Exported graph revisions](runtime.md#exported-graph-revisions) for the default lookup and when to opt out.
