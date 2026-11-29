# 4. Capture performance

1. Start **Harbor and Lighthouse** from the samples menu. Click **Start or stop profile log**, then **Toggle profiling overlay** or press **F8**. The label shows the absolute log path. To include campaign startup, launch the sample scene with `-- --profile-log --profile-overlay` instead. Omit the overlay flag when running headless.
2. Let one overlay refresh occur at the harbor. Complete the briefing, take the ferry, run the inspection and an optional conversation, then wait a few seconds at repair. Keep the wait free of interactions so you can see the runner count stay steady without interpreter or persistence timings increasing.
3. Repair, return, finish, and stop the log. Use the final rows to see whether a completed campaign still has execution copies. The shell intentionally keeps its terminal runner until it closes or resets. The scene-local runner is owned by its location and can be collected after its scene is released.
4. Open the JSON Lines file in a text editor, or use the queries in the [profiling reference](profiling.md). Select the campaign execution ID, find the transition near repair or the return dialogue, and compare interpreter time, checkpoint encoding, and host persistence. Compare sampled counts with the overlay.

To capture startup directly from the SDK checkout, build the sample and run:

```sh
godot --path sample --scene res://scenes/HarborTutorial/Campaign.tscn -- --profile-log --profile-overlay
```

Substitute the path to your Godot .NET executable. For a headless capture add `--headless` before `--` and omit `--profile-overlay`. To reproduce a complete scripted capture in both loading modes, run the SDK regression scene with `--sdk-test --harbor-guide-capture /path/to/new-capture-directory` after `--`.

The logger samples through a host timer in this sample, so hiding the overlay leaves the capture running. Measure a clean playthrough with profiling disabled as well. For multiplayer, capture on the authoritative server for story execution and persistence, and separately on a client for local presentation.

![Lighthouse tutorial at the repair wait with the StoryGraph overlay visible](images/lighthouse-profiler.png)

This captured run shows one operation waiting and three terminal executions that are still reachable at the sampling instant. The wait is counted separately from the interpreter. The **frame** value comes from Godot’s whole-game process-time monitor. See [Overlay fields](profiling.md#overlay-fields) for every label and [Timing rows](profiling.md#timing-rows) for the StoryGraph phase measurements.
