<p align="center">
  <img src="docs/images/storygraph-logo.svg" alt="StoryGraph — Visual storytelling for Godot .NET" width="760">
</p>

# StoryGraph

**Build branching conversations and story flows in the Godot editor.** Connect dialogue, choices, conditions, commands and reusable subgraphs; rehearse every branch without running gameplay effects.

StoryGraph is an independent **Godot .NET source addon**, released under the **MIT license**. Use it in commercial or noncommercial games without publishing your game's source. Version **0.12.0** targets **Godot 4.7.2 .NET** and **.NET 8**. Godot's standard non-.NET build is not supported.

![StoryGraph editor showing a branching story flow](docs/images/storygraph-editor.png)

## What you can build

- **Branching conversations:** shared character resources, default and dynamic portraits, choices, conditions, and typed text tokens.
- **Reusable flows:** call another graph, pass typed inputs, and handle its declared outcomes.
- **Scene-aware stories:** browse graphs used by the current scene, inspect their callers, drag resources into bindings, and validate references before play.
- **Game commands:** expose annotated C# methods with typed arguments, asynchronous completion and cancellation. Select commands in the Inspector; no separate asset is needed for every call.
- **Consistent state:** canonical facts with explicit read/write permissions, durable continuations, segment commits and resumable provider operations.
- **Editor-owned presentation:** compose dialogue scenes with the supplied view and response controls, then arrange and theme native Godot controls.
- **Safe authoring:** contextual undo for each graph, save-before-switch prompts, curved/elbow/straight connectors, reroutes and automatic layout.

See [Editor assembly reload](HOT_RELOAD.md) for hot-reload lifecycle and live rebuild verification.

See [Durable execution and multiplayer hosts](DURABLE_EXECUTION.md) for persistence, participant policies, recovery and migration.

## Rehearse before running the game

Choose either outcome at a conditional to test every route. Rehearsal describes external commands and waits instead of executing them. Test actual movement, animations and other game effects in the running scene.

## Try the samples

The self-contained [sample project](sample/README.md) opens a menu with three playable examples:

- **[Basic dialogue](sample/BASIC.md):** a session, an authored graph and an idempotent game command. Interrupted conversations restart at entry. No checkpoint storage implementation is required; the example inventory is memory-only.
- **[Durable quest](sample/DURABLE.md):** a shared offering quest using the reference host and an explicit file-backed store. Close and reopen to resume the same request, pending operation and participant acknowledgements without repeating its reward.

- **Harbor and Lighthouse** is a full two-scene campaign with local conversations, durable progress and a profiling walkthrough. Start with the [developer book](docs/book/src/introduction.md). Build the searchable HTML with mdBook 0.5.3 using `mdbook build docs/book`.

The SDK supplies checkpoint/recovery machinery, **not a default persistent save backend**. Your existing save system can own persistence; resuming a quest requires saving its continuation and safe effect receipts as well as inventory. All three examples use the same execution engine.

1. Open `sample/project.godot` with **Godot .NET**.
2. Build using Godot's build button, or run `dotnet build SignalHouse.csproj` from `sample/`.
3. Press **F5** and choose a sample from the menu. Each scene can also run directly with F6.
4. Open `content/Basic/Conversation.tres` or `content/Durable/Quest.tres` in Story Graph to inspect the authored sequence.

The sample includes a generated addon installation and has no dependency on another game. To refresh it from canonical source, run `python3 tools/package.py install sample` before building. See the [sample comparison and walkthroughs](sample/README.md) for the complete code path and restart behavior.

The [standalone SQLite example](sample/examples/sqlite/README.md) demonstrates transactional quest saves and compares SQLite with a whole-file store under a 16-quest workload.

The [runtime stress suite](docs/book/src/benchmarks.md#stress-the-game-facing-runtime) measures rendered startup, memory across scene changes, and bursts of waiting quests.

The [dispatch benchmark suite](docs/book/src/benchmarks.md#calls-queries-and-a-real-session-graph) measures commands, queries and a real session graph with interleaved SDK comparisons. See the [1 December results](docs/performance/2026-12-01/dispatch-benchmarks/README.md).

## Install in your game

Run from this repository, using **Python 3.9+**:

```sh
python3 tools/package.py install /path/to/your-game
python3 tools/package.py check /path/to/your-game
```

Then build your game's C# project, reopen Godot, and enable **Story Graph** under **Project → Project Settings → Plugins**. The main-screen tab includes the white StoryGraph icon.

Alternatively, extract the addon release archive into your project so the plugin is at `addons/story_graph/plugin.cfg`, then add `<Import Project="addons/story_graph/build/StoryGraph.Commands.targets" />` inside the root C# project's `<Project>` element. The installer adds this import automatically and package checking verifies it. Projects with explicit compile lists must include the addon runtime/editor C# sources; the imported targets exclude the compiler-tooling sources.

Every C# build uses the source-distributed Roslyn generator to discover `[StoryCallable]` methods and compile command metadata and direct typed calls into the consuming assembly. Editor authoring, validation, rehearsal and runtime share this catalog. The generator declares its `Microsoft.CodeAnalysis.CSharp` 4.8.0 dependency through NuGet; it runs only in the compiler and is not a game runtime dependency. No command assembly scan, `MethodInfo.Invoke`, or reflective task-result access is needed. Graphs remain ordinary resources and retain their command IDs, arguments and checkpoint identities.

Command methods must be public, with public or internal containing types. Generic providers/methods, ref/out/in parameters, async void, ValueTask and unsupported argument types fail the build with `SGCMD` diagnostics. Instance providers derive from GodotObject; static commands need no provider instance. Queries return a value synchronously. Existing compiled addons must be reinstalled and their C# projects rebuilt to pick up the required generator import. This removes command-discovery/invocation reflection; it does not establish full console or Native AOT compatibility for Godot or a consumer's save backend.

The addon and generated commands compile into your game's assembly; no native extension is added.

Installation records managed-file hashes in `addons/story_graph/package.json` and refuses to overwrite local edits. Make reusable changes in this repository, then reinstall into games. Generated installations are not additional sources of truth.

## Author your first flow

1. Create shared `CharacterDefinition` resources, including their default portraits, and a `FactCatalog` containing your `FactDefinition` resources.
2. Open **Story Graph → File → New**. Add dialogue, choice, condition or action beats, and connect them to a Finish beat. Declare the facts each graph may read or write.
3. Add a `StorySession` to your scene. Assign its scope, optional persistent state and dialogue view. Use `runtime/Dialogue.tscn` from the addon as a starting presentation, or create your own.
4. Add a `StoryTrigger`, explicitly assign its Session and graph definition, and invoke `Run()` from your interaction. **On Scene Ready** and **Once** support first-entry flows.
5. Add `StoryBindings` to connect resource identities to scene nodes. Register command-provider paths on the session for your own game effects.

The editor's **Graph** selector chooses the flow. **Called by** chooses the invocation whose scene context should be validated. Scene browsing defaults to the current scene. **Browse all graphs/libraries** includes standalone graphs and graphs embedded in resources or scenes, plus live current-scene graphs that have not been saved yet. Embedded entries show the graph title and containing asset path. Discovery reads text declarations without loading graphs, and inspects binary resources without instantiating scenes. The picker opens the authored resource when selected. Use **Refresh** after adding or removing assets if the browser has not refreshed automatically. Paths, markers and animations stay in your Godot scenes.

| Guide | Covers |
| --- | --- |
| [Conversation host and commands](CONVERSATION_HOST.md) | Sessions, adapters, providers, asynchronous commands and optional components |
| [Dialogue presentation](DIALOGUE_PRESENTATION.md) | Dialogue scenes, reusable controls, portraits and custom layouts |
| [Authoring rules](AUTHORING_RULES.md) | Facts, conditions, bindings, typed graph inputs and trigger policies |
| [Performance baseline](docs/performance/2026-11-29/README.md) | Measured startup, durability, and capture overhead |
| [Changelog](CHANGELOG.md) | Release history |

StoryGraph supplies the story editor and runtime contracts. Your game owns its inventory, movement, travel, save format and gameplay rules. Integrate through adapters and command providers without adding game-specific APIs to the addon.

## Repository layout

```text
addons/story_graph/     Canonical addon source — edit reusable code here
sample/                 Independent Godot .NET sample project
  addons/story_graph/   Generated addon installation
  content/SignalHouse/  Sample graphs, characters and facts
  scenes/               Sample scenes
  scripts/              Sample-only integration
  tests/                Runtime and editor regressions
tools/                  Packaging, installation and isolated verification
docs/images/            Branding and actual editor screenshots
LICENSE                 MIT license
```

The generated sample copy makes the sample independently downloadable and usable as a template. After changing the canonical addon, run `python3 tools/package.py install sample` to refresh it. Neither the addon nor the sample depends on a consuming game's repository.

## Build and verify

```sh
python3 tools/test_independence.py
python3 tools/independence.py
python3 tools/package.py install sample
python3 tools/verify.py --godot /path/to/Godot
python3 tools/package.py build
```

Verification builds the addon alone and a clean sample outside this repository in **Debug** and **ExportRelease**, imports the sample, and runs native runtime/editor regressions. Independence checks reject foreign namespaces, dependency escapes, opaque binaries and game-specific additions to the core action/session schema.

Packaging produces reproducible addon, sample and complete SDK archives under `dist/`. The addon license is included in every installation and archive. Generated imports, build outputs and operating-system metadata are excluded.

## License

[MIT](LICENSE). Commercial use, modification and redistribution are permitted. Retain the copyright and license notice when distributing StoryGraph; using it does not require publishing your game's source code.
