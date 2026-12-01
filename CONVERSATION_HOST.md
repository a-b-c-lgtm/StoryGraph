# Hosts, commands and consumer integration

StorySession runs graphs and presents dialogue through an optional StoryDialogueView. It knows facts, branches, choices, nested calls, waits, command invocation, cancellation and durable checkpoint boundaries. It does not know gameplay operations or scene-navigation models.

## Compose a scene

Use a plain StorySession. Assign a custom StoryHostAdapter node if your application already has a state store or needs lifecycle callbacks. Otherwise the built-in adapter uses PersistentState, an optional shared StoryState resource. A separate session subclass is not required.

Add command-provider nodes to the scene and register them through the CommandProviders list (paths are relative to the host; there are no routing keys). Any consumer can expose typed methods:

```csharp
[StoryCallable("Effects.SetVisible")]
public void SetVisible(StorySceneReference target, bool visible)
{
    bindings.Resolve<CanvasItem>(target.Id).Visible = visible;
}
```

The graph's CallCommand action owns a StoryCall. Select its CommandId from the registered-method suggestions; the call stores that ID and its typed arguments directly, with no separate command asset. The editor creates arguments from the method signature. Commands may return Task and accept CancellationToken; queries must be synchronous and read-only. All durable actions are awaited; coordinate independent executions through host state/events. New application features require new providers, not new core action enum values. Instance commands resolve to exactly one compatible bound provider by declaring C# type; static commands require no provider. Duplicate references to one instance are harmless, but two distinct compatible instances are ambiguous. AddProviders and AddExecutionProviders append to managed List<GodotObject> collections.

Core actions are limited to SetFact, Wait and CallCommand. Rehearsal describes calls and waits without invoking consumer code. Branch rehearsal can choose either conditional outcome.

## Resources and validation

CharacterDefinition and FactDefinition are canonical identities. StorySceneReference is a game-neutral binding ID; derive your own Resource to add domain categories or metadata. StoryBindings maps identities to local nodes and validates their scope. It imposes no player controller, movement model or resource categories.

Commands can accept Resource subtypes or interfaces implemented by resources. A consumer resource may implement IStoryArgumentValidation to validate its use in a particular call, and IStoryArgumentDescription to describe its value in rehearsal. These hooks must be read-only. The SDK checks types and delegates semantic rules to the resource.

StoryHostIntegration.ArgumentResourceTypes maps command parameter types to native resource-picker filters. Consumers may override this for their own interfaces. StoryArgument stores this generic picker metadata; graph copies preserve it. The SDK contains no knowledge of particular resource classes.

StoryHostIntegration also supplies consumer trigger discovery, scene preflight, resource inspection and undoable graph assignment. Register it once before the editor/runtime uses graphs. The SDK does not import the consumer.

## Optional presentation

Assign View to an existing StoryDialogueView, or ConversationScene to a PackedScene rooted in StoryDialogueView. ConversationParent chooses where an instantiated view is placed; otherwise it reuses the previous view's parent or attaches beneath the host. No view is required for background flows.

The optional runtime/Conversation.tscn prefab authors a CanvasLayer and dialogue controls using normal Godot nodes. A bare StorySession creates no canvas, pointer shield, layout manager or image-reveal service. Modal input, overall UI layers and screen layout are explicitly configured consumer policies; optional SDK components implement their common coordination.

PresentationContext is an optional shared name/portrait context. When empty, the runtime accessor creates a private context lazily. Character defaults can be overridden through event-driven actor resolvers; dispose their registrations when their owner leaves.

Illustrations can use the optional SDK view/provider; weather, puzzles and specialized presentation remain ordinary consumer providers. A component can subscribe to Began/Completed/Cancelled/Failed to clean up its own controls. StorySession has no feature-specific fields for them.

## State and lifecycle

The default adapter commits fact patches to memory-only StoryState at execution boundaries. It does not retain a loadable checkpoint or persist operation receipts. See the [basic](sample/BASIC.md) and [durable](sample/DURABLE.md) samples for the two integration paths. Optional StoryServices supplies Begin, Commit and Rollback for individual provider operations; application commands define effects. No save file or world schema is imposed.

A custom adapter overrides ReadFact, HasFact/HasCompleted, LoadCheckpoint, CommitCheckpoint and ExecuteOperation. Atomically persist continuation/fact patches and deduplicate authoritative effects by operation ID. Rollback cleans up only an uncommitted operation; previous segments remain committed. Release must tolerate repeated calls. Capture is an optional consumer snapshot hook.

AfterCommit is a generic optional callback for consumer work that must follow a successful root commit. The consumer may queue work during command execution and discard it on cancellation/failure. The SDK does not prescribe what that work does.

Run(definition, completedId) returns at root completion/cancellation and presents choices as a separate step. Start(definition, caller) returns after reaching the first interactive line or root completion; true means the start was accepted. It attaches an immediately following choice to its dialogue. StartStaged yields between preparation steps. Stable IDs are required for Start/StartStaged and once-only triggers. Nested graphs share the durable continuation; suspension boundaries commit completed segments.

StoryTrigger offers an optional OnSceneReady/Once trigger. Application-specific scene-entry policies, attempts, arrivals, transitions and gameplay availability remain consumer components which call the host API.

There is no per-frame host discovery/polling. Commands and resolvers should cache references/artwork according to the consumer's needs. StoryDialogueView processes only while revealing text.

## Optional coordination components (0.10)

A new game does not need a custom adapter to get these behaviors. Place the components below StorySession (Session is inferred), or assign Session explicitly for a sibling component. Components detach when either they or their session leaves the tree. Each is optional and none is instantiated by the host:

| Component | Assign in the editor | Consumer responsibility |
|---|---|---|
| StoryDialogueSurface | Surface, optional InputShield/InterfaceLayer, pointer policy | Design and theme native controls; editor rendering is hidden without saving Visible=false. |
| StoryControlScope | Explicit Targets or dynamic Sources | A controller implements IStoryControlTarget by bridging its existing enabled flag. Sources can implement IStoryControlSource. Overlapping scopes share leases and restore the original state. |
| StoryCharacterBindings | Optional Sources | Static characters need only their CharacterDefinition. Dynamic names/portraits implement IStorySpeakerSource and emit change notifications. Registration and disposal are handled by the SDK. |
| StoryAfterCommitQueue | Optional explicit Session | Providers enqueue effects. Unique keys can enforce a consumer's one-per-story rule. Canceled/failed work is discarded; committed work is detached before completion callbacks can start another graph. |
| StoryCanvasLayout | DesignSize and Surfaces | Opt into a scaled design canvas; native containers remain suitable without this component. No scene/controller lookup is hidden in the layout code. |
| StoryVisibilityLifecycle | Initial visibility and optional story-boundary target lists | Choose the native artwork/controls; it has no scene, quest or inventory interpretation. Session can be empty for initial visibility alone. |
| StoryImageView | Picture, CaptionLabel, optional uppercase formatting | Arrange/theme the native controls. StoryImageContent carries a texture/caption. |
| StoryPresentationProvider | Optional named Elements/Images tables | Register as a provider to use configured illustration aliases. For typed identities, StorySceneEffects also exposes Godot.ShowImage. |

StoryCharacterBindings exposes the read-only Characters.Name command for graph text tokens. List the node in CommandProviders when using that command. An IStoryProviderSource node can contribute request-scoped command objects through the same explicit provider list, without requiring a custom state adapter.

Capturing is a neutral snapshot event at the same checkpoint boundary as the adapter's Capture hook. Released reports actual release of input/modal ownership, including error dismissal. Failed alone does not release controls while an error panel still owns input.

These components do not define movement, navigation, inventory categories, campaign time, save formats, scene destinations, quests or character generation. Those remain consumer systems connected through ordinary providers and a state adapter where necessary. The Signal House sample uses the default adapter with SDK control and character components; its customization/status UI remains sample code.

See [Durable execution](DURABLE_EXECUTION.md) for the unified lifecycle, segment commit semantics and adapter migration.

## Command compilation

The package installer imports `addons/story_graph/build/StoryGraph.Commands.targets` into the consuming C# project. Its source generator runs on every build, including editor and export configurations, and emits the shared command catalog and direct typed calls from `[StoryCallable]` methods. Keep providers and their containing types public or internal, with public methods. The generated catalog includes all annotated commands in the compilation, including commands not yet referenced by a graph. Runtime scene-provider selection and argument validation remain in place.

`Signature` exposes generated `ReturnType`, `IsStatic`, `AllParameters`, `Arguments` and provider matching in place of `MethodInfo`/`ParameterInfo`. Consumers using those low-level registry types must rebuild against the generated metadata API. Command IDs and serialized graph arguments are unchanged.
