# Editor assembly reload

StoryGraph 0.11.2 supports rebuilding the C# assembly while its editor workspace
and authored scenes remain open. The reload path retains graph resource identity,
unsaved graph content, selection, view state, and each document's saved checkpoint,
undo cursor and redo branch. Native Inspector undo continues to participate in the
document history. Typed resource properties remain typed.

## Lifecycle

`StoryGraphPlugin` and `StoryGraphPanel` implement `ISerializationListener`.
Before serialization, the plugin retires its deferred generation, removes the
Inspector undo hook, releases Inspector/translation registrations, disconnects
tracked signals, and detaches the native Undo bridge. The Inspector hook and
plugin deferred work use named Godot-object method Callables, not captured CLR
delegates stored in engine-owned registrations.

The panel puts document snapshots and fingerprints into native Variant metadata
on its surviving editor node. Only Godot resources, arrays, dictionaries and scalar
values cross that boundary; CLR history objects and action delegates do not.
After deserialization it reacquires controls, reconstructs menu lookups and action
delegates, rebinds signals, rebuilds browser/canvas state and restores history.
Native menu entries and checkpoint controls are reused rather than appended.
The plugin waits for the current workspace generation to be ready before
reconnecting editor services or running deferred refreshes.

Scene binding lookups invalidate their managed cache on both serialization
callbacks. A previously clean readiness flag cannot outlive its lookup table.
Disconnections check the native connection state, so teardown, reload and plugin
re-enable can safely overlap. Deferred callbacks from a previous generation do
nothing; frame-start layout work uses the node's process callback rather than an
old async continuation.

Rehearsal execution and pending file/switch dialogs are transient. Reload stops
rehearsal and dismisses pending dialogs; press Play or retry the menu command.
The current authored document and its unsaved history are retained. No campaign
checkpoint, game save, authored scene or graph file is rewritten merely to retain
the editor workspace across reload.

## Reloading project/scene files from disk

Disk reload can replace the edited scene root or populate it after the first
notification. Scene discovery reconciles against `GetEditedSceneRoot()` after
loading rather than continuing to inspect a retired cached node. Relevant scene
tree changes and resource reload notifications schedule a coalesced refresh.
When loading initially finds no graphs, later discovery selects and draws the
available graph automatically. No scene-tab toggle is required.

Rebinding the same scene retains the open graph, dirty history and explicit
Library selection; it does not treat scene replacement as a graph-document switch.
The acceptance tool checks native `reload_scene_from_path`, a retired cached
root followed by a filesystem notification, dirty document preservation, and a
second editor process that restores its saved scene tabs without opening them
explicitly from the probe.

## Acceptance test

From the SDK root:

```sh
python3 tools/test_editor_reload.py --godot /path/to/Godot --output /tmp/storygraph-live-reload
python3 tools/test_editor_reload.py --godot /path/to/Godot --framework net9.0 --windowed --output /tmp/storygraph-live-reload-net9
```

The tool copies the standalone sample into a temporary project, installs the
canonical addon there, and starts a stock editor with an isolated GDScript probe.
It performs **four actual external `dotnet build` calls**, changing a compiled
stamp each time. The probe remains alive across reloads and verifies the stamp's
new value, a restored workspace generation and successful assembly unloads.
It does not merely touch a DLL or simulate serialization callbacks.

The checks exercise genuine native Inspector property edits, typed action/call/
catalog/character identities, scene identity and dirtiness immediately before and
after each reload, unsaved edits, canvas and Inspector selection, both document
history cursors, the native Undo bridge, every command menu, scene switching,
rehearsal, scene bindings, plugin disable/re-enable and final teardown. Context
refresh and Inspector work are repeatedly queued while builds are detected.

`results.json`, `editor.log`, per-build logs and the isolated project path are
written under the output directory. Errors, unload failures, null delegate
handles and resource leaks fail verification; there is no diagnostic allowlist.
The default full `tools/verify.py` run includes the headless .NET 8 live-rebuild
probe in addition to isolated builds, recovery, runtime and editor checks. The
windowed .NET 9 run is available for matching a consumer's framework/editor setup.

## Evidence and recovery

The reported controlled experiment isolated the original captured Inspector hook
as an unload trigger. This fix removes that registration before serialization
and replaces its Callable representation. Successful unloads are observed in the
acceptance logs; no heap-level claim about the original GC root is made.

When installing this fix over a running 0.11.0 editor, restart that editor once:
the already-loaded old plugin cannot run the new cleanup callbacks. Save valid
work before restarting; after a failed unload, follow the recovery guidance below.

Godot's [assembly unload issue tracker](https://github.com/godotengine/godot/issues/78513)
describes this failure class. If an assembly unload has already failed, restart
Godot before continuing scene/resource authoring. Do not save scenes whose typed
C# fields are displaying missing/default values after a failed reload.
