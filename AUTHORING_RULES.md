# Facts, conditions and reusable scene actions

Story Graph owns resource identities, validation and execution. The receiving game owns saves, time, inventory, navigation and scene-transition policy. No game assembly, schema or scene is required by the addon.

## Shared conditions

Create a `StoryCondition` as an embedded resource on a trigger, interaction or projection. Assign its canonical `FactCatalog`, drag the facts it may read into `Reads`, then build `Predicate` from the same `StoryPredicate` types used by graph branches: Fact, All, Any, Not, boolean query or numeric query comparison. Conditions reject duplicate permissions, different resources sharing an ID, undeclared reads, cycles and commands that are not synchronous read-only queries.

`condition.Compile(read, query)` validates once and returns a reusable evaluator. Use it when binding long-lived consumers; it does not allocate a validation tree on every evaluation. Treat a compiled condition as immutable; recompile after editing its structure. `Evaluate` is the convenient checked one-shot API. Graph predicates keep their graph's existing `FactAccess` permission list.

The built-in adapter uses `StoryState`; `Read`/`Write` require a canonical fact resource. `FactChanged` includes old/new values and a source string for debugging. `Committed` also notifies after restore. Custom adapters retain their save format and call `Session.NotifyStateChanged()` when state changes, is restored or rolled back. They must validate resource identities at their state boundary and override `PrepareCondition` to check their own catalog rather than initialize built-in state.

For artwork, add `StoryConditionVisibility`, assign Session, Condition and Target, and choose `VisibleWhenTrue`. It subscribes to state notifications and does no per-frame polling. External query changes (including game time) must notify too; the addon does not invent a clock or poll an entire save.

Catalogs build a CLR identity index on first read. Assigning Facts or changing its count invalidates it; call `FactCatalog.Refresh()` after programmatic in-place element replacements. Do not mutate canonical definitions during a running story.

`StoryFactValue` is a reusable canonical assignment record for consumer-owned events. It does not define when to save or apply effects.

## One scoped binding registry

Add `StoryBindings` under your scene, optionally assign its discovery Root, and put `StorySceneBinding` nodes in that subtree. Each binding references a `CharacterDefinition` or `StorySceneReference` resource and its actual Target. The explicit Entries list remains useful for selected bindings outside the discovery subtree. Set Scope to the owning scene when discovery occurs in a smaller subtree but targets live elsewhere in that scene.

`Resolve<T>(identity.Id)` checks uniqueness, type and target scope. `TryResolve` avoids exceptions for optional lookups. Registries discover once, invalidate on binding node entry/exit and unregister on teardown. Call `Refresh` after programmatic edits to definition IDs, Root or Entries; changing the Target on an existing binding is read directly. Keep each identity bound once. Character presentation still uses `StoryCharacterContext`, so generated portraits and unknown identities are independent of physical actor lookup.

## Provider-owned requirements and descriptions

Add `Help` and `Preview` to a `StoryCallable` attribute. Help appears in the call Inspector; Preview is appended to sandbox action descriptions. Rehearsal never invokes the effect.

A provider can implement `IStoryCommandAuthoring.ValidateStoryCall(call, scope)` to check node types, clips and other scene requirements without executing them. Root preflight runs these contracts on supplied providers. Editor validation uses explicitly authored provider nodes, without constructing game adapters or touching saves. Dynamic input-dependent checks must run again in the actual command; static validation cannot know every caller's values.

Consumer nodes can implement `IStorySceneValidation.ValidateStoryScene(scope)` for authoring checks. **Scene → Validate scene** combines these checks with graph/binding validation. The addon does not need command-name switches for a game's custom effects.

## Generic triggers and staged startup

`StoryTrigger` supports EveryActivation, OncePerSceneInstance and OnceInPersistentState. It can check a shared Condition and start on scene ready, or a game's event can call `Run`. Success marks completion; cancellation, failure and a declined readiness gate do not. `ReadyGate` is an optional asynchronous consumer callback supplied with a lifetime cancellation token. It defines readiness without embedding any particular game's transition system.

`StorySession.Run` awaits completion. `RunStaged` also awaits completion while spreading first-use setup over frames; consumers do not need their own finished/cancelled/failed subscription machinery. Leave a startup graph unassigned when a scene has no startup work. There is no recurring graph execution cost for an empty startup.

## Typed graph inputs

Declare embedded `StoryInput` resources in a graph's Inputs list. Give each a unique Name, Kind and (for resources) ResourceType. A literal DefaultValue is optional; otherwise the input is required. Names are labels: graph arguments reference the actual declaration resource, so renaming does not break calls.

On a Call Graph beat, add InputValues pairs: drag a declaration from the child graph into Input and set Value. A value can itself reference a declaration in the caller graph, forwarding an input. On a command argument, set Input to a declaration in the current graph to override its literal value. For root invocations, put InputValues on the CutsceneDefinition. Inputs are scoped to each invocation and restored on return. They do not mutate global facts or the shared graph. Missing, duplicated, foreign and incompatible inputs fail preflight.

The Playthrough panel includes sandbox input controls for rehearsing a graph directly. Set values before Play; required resource inputs need a resource selected. Effects are still only described. Defaults and input declarations are resource identities like facts/characters; per-call values are copied by graph history and execution snapshots.

## Optional Godot effects

Add `StorySceneEffects`, assign its Bindings registry, and list the provider in Session.CommandProviders. Use normal CallCommand actions:

- `Godot.SetVisible`: CanvasItem visibility.
- `Godot.PlayAnimation`: non-looping AnimationPlayer clip; awaits completion with cancellation/scene-exit cleanup.
- `Godot.PlaySound`: start a 2D, 3D or non-positional audio player.

Art, animation tracks, audio and layouts stay editable in native Godot scenes. The built-in effects contain no travel, combat or inventory policy. The isolated Signal House sample uses the built-in visibility provider; its regression fixtures demonstrate two calls to one child graph with different numeric inputs.

See [CONVERSATION_HOST.md](CONVERSATION_HOST.md#optional-coordination-components-010) for optional editor-authored presentation surfaces, shared control leases, dynamic speaker sources, post-commit queues, canvas layout, visibility lifecycle and reusable illustrations. These replace repeated host-integration wiring without imposing a game architecture.
