# Signal House — Story Graph sample

This directory is a complete, independent Godot 4.7.2 **.NET** project. It can be copied anywhere; it needs no files from its parent directory or another game.

1. Import **project.godot** in the Godot .NET Project Manager.
2. Open the project, press **Build**, then press **F5**.
3. Click **Talk to the keeper**. Choose to light the beacon or leave it dark. Talk again to see how committed facts change the conversation. Use **Portrait layout** between conversations to switch between two scene-authored views. Use **Appearance** even during dialogue to register/remove a generated portrait and name override; the authored character defaults remain unchanged.

To inspect the authored flow, open `scenes/SignalHouse.tscn`, select **TalkToKeeper**, then click **Open conversation in Story Graph** in the Inspector. The nested **Activate beacon** beat calls a second graph in the same scene and transaction. Rehearsal lets you choose both condition branches and describes external effects without executing them.

- `content/SignalHouse/`: all sample graphs, canonical facts, character/portrait and beacon reference.
- `scenes/`: native scene layout, trigger, bindings and dialogue instance.
- `scripts/`: the sample's interaction and status adapter.
- `addons/story_graph/`: an installed copy of the reusable addon, already enabled in Project Settings. This contains no sample assets.
- `tests/`: independent runtime and editor regression tests.

C# can also be built with `dotnet build SignalHouse.csproj`. Automated tests use `res://tests/Regression.tscn` with the `--sdk-test` user argument; the normal F5 entry point is `res://scenes/SignalHouse.tscn`.
