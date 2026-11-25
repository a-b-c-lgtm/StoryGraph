# Basic dialogue: minimal integration

Open `scenes/BasicDialogue.tscn` and run it with F6, or select **Basic dialogue**
from the F5 menu. Press **Talk to the keeper**, continue once to receive the
keepsake, cancel, and talk again. The conversation restarts at its first line,
and the inventory still contains exactly one keepsake.

## Required pieces

1. An authored graph: [Conversation.tres](content/Basic/Conversation.tres).
2. The supplied `addons/story_graph/runtime/Conversation.tscn` prefab, instanced
   as `StorySession`. This supplies the session and dialogue view.
3. [BasicDialogue.cs](scripts/BasicDialogue.cs): call `Session.Run(Conversation)`
   from your interaction and implement the game's annotated command.

The scene assigns the graph through a `CutsceneDefinition`, enables cancellation,
sets the session's scope to this scene, and registers `..` as its command provider.
The script on that parent implements `Basic.CollectKeepsake`; no custom host,
checkpoint store, scene bindings, transaction service, or participant policy is
needed for this example.

The important game code is:

```csharp
await Session.Run(Conversation);

[StoryCallable("Basic.CollectKeepsake")]
public void CollectKeepsake()
{
    _inventory.Add("keeper.keepsake");
}
```

See the actual script for button wiring and the inventory label. The HashSet is
a tiny stand-in for the game's idempotent inventory service, not a StoryGraph
inventory API. Its fixed identity means **one lifetime keepsake**, not one reward
per visit. For repeatable rewards, the game must define appropriate occurrence
identities and persist their receipts with the effects.

## What is saved?

Nothing is written to disk by this sample. Cancellation retains completed effects
in the current scene. Returning to the menu or closing the app discards this
sample inventory. Replace that inventory with your existing save-backed service
if rewards should survive scene/app restarts.

The default adapter keeps facts and completion IDs in memory. A game using them
must save/restore them through its own save integration. The `PersistentState`
property names a state Resource; it does not make that Resource a disk save.
The default adapter does not retain a loadable conversation checkpoint.

You can keep this integration style when an interrupted conversation may restart
from entry and saved game state selects the appropriate branch. All effects that
might replay need suitable behavior: an idempotent inventory does not by itself
make spending currency, advancing time, or spawning objects safe to repeat.
Completed operation segments survive later cancellation; cancellation is not a
whole-cutscene rollback.

If you need the same pending dialogue, operation, timer, or participant replies
after reopening the game, continue with [the durable quest](DURABLE.md).
