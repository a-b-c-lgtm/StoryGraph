# StoryGraph playable samples

This is one independent Godot 4.7.2 **.NET** project with three playable examples.
Copy this directory anywhere; it needs no parent SDK directory or other game.

1. Import `project.godot` with Godot **.NET**.
2. Build the C# project, then press **F5**.
3. Choose **Basic dialogue**, **Durable quest**, or **Harbor and Lighthouse** from the launch menu.

The generated addon is already installed and enabled. You can also build with
`dotnet build SignalHouse.csproj` from this directory.

| | [Basic dialogue](BASIC.md) | [Durable quest](DURABLE.md) |
| --- | --- | --- |
| Scene | `scenes/BasicDialogue.tscn` | `scenes/DurableQuest.tscn` |
| Integration | Session, authored graph, one command provider | Headless runner, reference host, file store, world service, UI |
| Interrupted dialogue | Restarts at graph entry | Resumes the saved request and acknowledgements |
| Inventory | In-memory, idempotent named reward | Reward and operation receipt stored together on disk |
| Default save backend | None | Consumer example in `examples/DurableQuestStore.cs` |
| Participants | Local player | Two local buttons representing authenticated player connections |
| Intended use | Dialogues/cutscenes whose replay is acceptable | Quests requiring recovery at a saved continuation |

Start with [the basic walkthrough](BASIC.md), then read [what durability adds](DURABLE.md).
Both use the same checkpoint-capable StoryGraph execution engine. The basic
example does not implement persistent checkpoint storage. StoryGraph does not
silently supply a file/database backend. Saving inventory alone does not save a
dialogue cursor, timer, operation identity, or multiplayer acknowledgement.

The two-player controls are a local demonstration, not a network implementation.
A real server supplies authentication, transport, authoritative world rules and
storage appropriate to its deployment.

## Harbor and Lighthouse

Start at `scenes/HarborTutorial/Campaign.tscn`. Complete the harbor briefing, travel to the lighthouse, repair the beacon and return for one saved reward. Both locations have optional conversations. Use F8 to show the profiler and the capture button to save timing and residency samples. Pass `-- --direct --profile-log --profile-overlay` to try the directly referenced graph variant and capture its startup. The default variant starts location graphs independently. Each variant has its own save.

## Additional presentation fixture

`scenes/SignalHouse.tscn` remains available for advanced presentation/authoring
regressions: nested graph calls, beacon facts, alternative dialogue layouts and
runtime portrait overrides. Its facts are in memory, not saved across process
restarts. Nested calls share execution/context; completed segments survive later
cancellation. The launch menu opens the playable samples above.

## Verification

From the SDK root, run `python3 tools/verify.py --godot /path/to/Godot`.
It copies this entire project outside the SDK, builds Debug/ExportRelease,
verifies the playable samples, and runs the durable sample's real store and graph
in three separate processes: save a partial acknowledgement, interrupt after a
reward is persisted, and recover without a duplicate reward. Runtime/editor and
clean-shutdown checks remain enabled.

Within a copied sample, the regression scene is `res://tests/Regression.tscn`
with `-- --sdk-test`; normal F5 launches `res://scenes/Samples.tscn`.
