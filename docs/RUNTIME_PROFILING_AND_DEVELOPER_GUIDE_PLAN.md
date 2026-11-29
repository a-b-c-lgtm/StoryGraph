# StoryGraph runtime profiling and developer guide implementation plan

## Goal

Give developers a way to build a small campaign from scratch, understand how its graphs load and run, and diagnose memory retention or slow story transitions in their own games. Deliver three pieces together: opt-in runtime profiling, a searchable developer book, and a playable two-scene tutorial with a reproducible profiling exercise.

## 1. Runtime profiling

- Add an optional SDK collector that works with both the local `StorySession` path and a headless host using `StoryDurableRunner` directly. Use runtime lifecycle and transition boundaries, with the existing `DurableChanged` and host timing hooks where appropriate. Durable notifications summarize committed changes, so instrument work that occurs between notifications at its source.
- Count distinct authored graph instances observed by the collector, graph snapshots owned by tracked executions, and runners by lifecycle state. Report executing, waiting for presentation, waiting for an operation, and terminal but retained separately. Track authored identity separately from execution identity so two runners sharing an authored graph report two sets of copies. Make the coverage of tracked counts explicit, especially for assets loaded by host code or held by packed scenes.
- Time graph validation and snapshot preparation, interpreter work, host commands, and persistence separately. Record synchronous elapsed time and label end-to-end operation latency separately from time spent running code. Exclude time spent awaiting player input or a signal from interpreter timings. Keep counts, totals, recent peaks, and enough per-transition detail to identify a slow graph or execution.
- Use one collector snapshot for both sinks. The in-game overlay should be toggleable and refresh at a low rate. Show graph and runner counts, recent timings, and optional process context such as frame time, Godot resource count, managed heap size, and allocation rate. Headless servers should be able to enable logging independently of the overlay.
- Write versioned JSON Lines with a session identifier, process role, timestamps, graph and execution IDs, transitions, and periodic summaries. Use bounded buffering and batch writes outside interpreter timing scopes. Report dropped records and file errors without affecting quest execution. Omit dialogue text, participant identifiers, saves, and command payloads from the default capture.
- Keep profiling disabled by default. Avoid graph walks, checkpoint serialization, and strong references to graphs or runners from the collector. Present tracked counts and process memory separately. Managed allocations show churn, and process memory includes engine, asset, and game costs. Neither gives precise retained bytes per graph.

## 2. Developer book

Use [mdBook](https://rust-lang.github.io/mdBook/cli/build.html) as the proposed GitBook equivalent. Keep Markdown and navigation (`SUMMARY.md`) in the repository. Build searchable static HTML for local preview and release artifacts. Pin the tool version for repeatable builds and validate chapter links, screenshots, and sample references. Public hosting can be selected when the first book build is ready. Add a prominent README link and reuse the existing authoring, host, and durable execution references rather than maintaining two copies of their API details.

Organize the book into three parts:

1. **Tutorial.** A linear path from an empty Godot .NET project to a playable campaign. Each chapter includes prerequisites, editor steps, the smallest necessary host code, and a result the reader can verify before moving on.
2. **Runtime and authoring guide.** Explain that the graph is the unit of execution. A game interaction starts a graph through its definition, supplies inputs, and handles its outcome. Show how to extract a beat sequence into its own graph when it needs a second entry point. Explain how pointing game resources at individual beats bypasses graph-owned routing, validation, and rehearsal. Compare a directly referenced `Call Graph` child with an independently launched graph resolved by stable ID. Explain the load and snapshot costs of transitive references, scene and runner lifetimes, scoped facts, durable recovery, host scheduling, and the boundary between game mechanics and authored flow.
3. **Profiling reference and troubleshooting.** Document how to enable each sink, locate and read the log, interpret every counter, and correlate a spike with a graph transition. Cover cold versus repeated runs, waiting versus executing, memory versus allocation rate, retained runners, and server versus client captures. Include one annotated capture with example findings and pointers to Godot and .NET tools for deeper attribution.

## 3. Playable tutorial: Harbor and Lighthouse

Keep the playable result and its game-specific adapters under `sample/`. Make it independently runnable alongside the existing basic and durable examples. The player accepts a job from a harbor keeper, travels to a lighthouse, repairs its beacon, and returns for the ending.

| Chapter | Build | Verify |
| --- | --- | --- |
| 1. Start a scene conversation | Install StoryGraph. Create the harbor, keeper, trigger, and `CutsceneDefinition` with an entry and finish. | Inspect and rehearse the graph, then trigger it in the running game. |
| 2. Add a second scene and reusable flow | Add the lighthouse and optional scene-local interactions. Use a small `Call Graph` child as part of a sequence that waits for its outcome. | Enter and leave the lighthouse. Complete an optional conversation without changing campaign progress. |
| 3. Coordinate the whole campaign | Start the campaign graph at the harbor. Have it advance through departure, waiting for the beacon repair, return, and ending. The host owns travel, inventory, and the signal that confirms repair. | Play from a fresh save to the ending. Verify local interactions still work while the campaign waits. |
| 4. Resume after a restart | Persist campaign continuation with the existing durable host patterns. Keep local optional dialogue transient. Deduplicate the authoritative reward by operation ID. | Quit while waiting at the lighthouse, reopen, finish the quest, and verify the reward remains single after another restart. |
| 5. Use the overlay and file log | Enable profiling and capture baseline, scene entry, conversation start, idle wait, repair, return, and teardown. Open the log and find the relevant transition using its execution ID. | Match overlay counts with logged samples. Distinguish startup work, command time, and persistence time. Repeat the scene cycle and check whether old executions accumulate. |
| 6. Compare loading strategies | Run the same flow with direct campaign references, then with independently launched scene sequences resolved by ID. Keep player-visible outcomes comparable. | Compare authored graph counts and snapshot creation during startup, peak play, and teardown. Explain retained graphs using the references and runner lifetimes in each version. |

Include a completed project and chapter checkpoints readers can compare against while building. Provide exact menu choices, screenshots at key editor steps, expected outcomes, and a short explanation of what a different result usually means. Include a headless capture using the same profiling interface to show how server execution and client presentation can be examined separately.

## Delivery order and acceptance

1. Define metric semantics and lifecycle ownership first. Verify a representative trace covers start, wait, resume, finish, and release before building the sinks.
2. Add the file logger and overlay. Verify shared values in both sinks, disabled-mode overhead, bounded sessions, and failure isolation. Exercise cancellation, fault, restore, concurrent runners sharing an authored graph, and repeated scene exit. Confirm profiling does not keep released executions alive.
3. Build the playable tutorial and capture both loading variants. Validate restart and reward behavior in a fresh process. Record a reproducible baseline with profiling enabled and disabled. Check for steady-state growth and report overhead from the actual capture.
4. Build the book and follow the tutorial from a clean project. Confirm chapter instructions match the playable result, both sinks are usable as documented, and the comparison illustrates the intended lifetime difference. Run the SDK independence checks and full isolated verification, and confirm packaging includes the intended sample and documentation sources.

Keep the SDK independent of consumers and of the sample. This plan uses the existing graph model and host contracts. Changes to graph call semantics, multiplayer transport, save formats, or the game's inventory rules are outside the scope of this work.
