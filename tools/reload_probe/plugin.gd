@tool
extends EditorPlugin

var _state_path: String
var _checks := 0
var _failed := false
const ROWS := "Margin/Rows/"
const PREVIEW := ROWS + "Split/Preview/Scroll/Rows/"

func _enter_tree() -> void:
    var args := OS.get_cmdline_user_args()
    if "--reload-probe" in args:
        _state_path = args[args.find("--reload-probe") + 1]
        call_deferred("_run")

func _check(ok: bool, message: String) -> bool:
    if not ok:
        _failed = true
        push_error("RELOAD CHECK FAILED: " + message)
        _state({"phase": "failed", "message": message})
        get_tree().quit(1)
        return false
    _checks += 1
    print("PASS · " + message)
    return true

func _state(value: Dictionary) -> void:
    var file := FileAccess.open(_state_path + ".tmp", FileAccess.WRITE)
    file.store_string(JSON.stringify(value))
    file.close()
    DirAccess.rename_absolute(_state_path + ".tmp", _state_path)

func _frames(count: int = 6) -> void:
    for i in count:
        await get_tree().process_frame

func _panel() -> Control:
    for node in EditorInterface.get_editor_main_screen().get_children():
        if node.get_script() and node.get_script().resource_path == "res://addons/story_graph/StoryGraphPanel.cs" and not node.is_queued_for_deletion():
            return node
    return null

func _nodes(root: Node) -> Array[Node]:
    var result: Array[Node] = [root]
    for child in root.get_children(true):
        result.append_array(_nodes(child))
    return result

func _menu(panel: Control, name: String, id: int) -> void:
    panel.get_node(ROWS + "MenuBar/" + name).get_popup().id_pressed.emit(id)

func _action(graph: Resource) -> Resource:
    return graph.get("Beats")[1].get("Actions")[1]

func _inspect_edit(action: Resource, value: float) -> void:
    EditorInterface.inspect_object(action)
    await _frames(8)
    for node in _nodes(EditorInterface.get_inspector()):
        if node is EditorProperty and node.get_edited_property() == "Seconds":
            node.emit_changed("Seconds", value)
            await _frames(8)
            _check(is_equal_approx(action.get("Seconds"), value), "Native Inspector edits the typed action through its undo hook")
            return
    _check(false, "Inspector Seconds editor exists")

func _counts(panel: Control) -> Array:
    var result := []
    for name in ["File", "Edit", "Scene", "View", "Add"]:
        result.append(panel.get_node(ROWS + "MenuBar/" + name).get_popup().item_count)
    result.append(panel.get_node(PREVIEW + "Controls").get_child_count())
    return result

func _run() -> void:
    await get_tree().create_timer(2.0).timeout
    if "--restore-session-only" in OS.get_cmdline_user_args():
        var restored := _panel()
        var root := EditorInterface.get_edited_scene_root()
        if not _check(root != null and root.scene_file_path == "res://scenes/SignalHouse.tscn", "Project restart restores the previously open scene automatically"):
            return
        if not _check(restored != null and restored.get("Graph") != null and restored.get("ContextRoot") == root and restored.get_node(ROWS + "Navigation/Graphs").item_count == 2 and restored.get("Canvas").get_child_count() > 0, "Project restart populates StoryGraph without reopening a scene tab"):
            return
        _state({"phase": "done", "checks": _checks})
        get_tree().quit()
        return
    EditorInterface.open_scene_from_path("res://scenes/SignalHouse.tscn")
    await _frames(30)
    var panel := _panel()
    if not _check(panel != null and panel.get("WorkspaceReady"), "Editor starts with an initialized StoryGraph workspace"):
        return
    var previous_root := EditorInterface.get_edited_scene_root().get_instance_id()
    var graph_count: int = panel.get_node(ROWS + "Navigation/Graphs").item_count
    EditorInterface.reload_scene_from_path("res://scenes/SignalHouse.tscn")
    await _frames(24)
    if not _check(EditorInterface.get_edited_scene_root().get_instance_id() != previous_root, "Reload from disk replaces the current edited scene"):
        return
    if not _check(panel.get("ContextRoot") == EditorInterface.get_edited_scene_root() and panel.get("Graph") != null and panel.get_node(ROWS + "Navigation/Graphs").item_count == graph_count, "Reload from disk restores the current scene's graphs without changing tabs"):
        return
    var refresh_probe: Node = load("res://tests/SceneRefreshProbe.cs").new()
    add_child(refresh_probe)
    refresh_probe.call("ReplaceCachedRoot")
    await _frames(24)
    if not _check(panel.get("ContextRoot") == EditorInterface.get_edited_scene_root() and panel.get("Graph") != null and panel.get_node(ROWS + "Navigation/Graphs").item_count == graph_count, "Filesystem reload recovers a replaced cached root without a scene-tab switch"):
        return
    refresh_probe.queue_free()
    var welcome: Resource = load("res://content/SignalHouse/Welcome.tres")
    var graph: Resource = load("res://content/SignalHouse/LightBeacon.tres")
    panel.call("Open", graph)
    EditorInterface.set_main_screen_editor("Story Graph")
    await _frames(10)
    var counts := _counts(panel)
    var root_graph_id := welcome.get_instance_id()
    var catalog_id: int = graph.get("Catalog").get_instance_id()
    var cast_id: int = graph.get("Cast")[0].get_instance_id()
    var scene_id := EditorInterface.get_edited_scene_root().get_instance_id()
    var dirty_scenes := EditorInterface.get_unsaved_scenes()
    var stamp: Node = load("res://ReloadStamp.cs").new()
    add_child(stamp)
    for round in range(1, 5):
        if round == 4:
            EditorInterface.set_plugin_enabled("story_graph", false)
            await _frames(10)
            EditorInterface.set_plugin_enabled("story_graph", true)
            await _frames(15)
            panel = _panel()
            panel.call("Open", graph)
            EditorInterface.set_main_screen_editor("Story Graph")
            await _frames(10)
            _check(_counts(panel) == counts, "Disable/re-enable reconstructs one workspace without duplicated controls")
        await _inspect_edit(_action(graph), 0.125 * round)
        if _failed:
            return
        if round == 1:
            var root_before := EditorInterface.get_edited_scene_root().get_instance_id()
            EditorInterface.reload_scene_from_path("res://scenes/SignalHouse.tscn")
            await _frames(24)
            if not _check(EditorInterface.get_edited_scene_root().get_instance_id() != root_before and panel.get("Graph") == graph and panel.get("Dirty") and not panel.get_node("SwitchGraph").visible, "Disk reload preserves the open dirty graph without a tab switch or save prompt"):
                return
        # Leave both an undo and a redo branch, with dirty authored resource state.
        var beats: int = graph.get("Beats").size()
        _menu(panel, "Add", 6)
        _check(graph.get("Beats").size() == beats + 1, "Add menu changes the graph exactly once")
        _menu(panel, "Edit", 6)
        _check(graph.get("Beats").size() == beats and panel.call("HasDocumentRedo"), "Document undo leaves a redo branch before reload")
        var beat: Resource = graph.get("Beats")[1]
        panel.get("Canvas").get_node("b" + beat.get("Id")).node_selected.emit()
        var action := _action(graph)
        EditorInterface.inspect_object(action)
        await _frames(8)
        var action_id := action.get_instance_id()
        var call_id: int = graph.get("Beats")[1].get("Actions")[0].get("Call").get_instance_id()
        var panel_id := panel.get_instance_id()
        var generation: int = panel.get("WorkspaceGeneration")
        _check(panel.get("Dirty"), "Unsaved graph edits are present before rebuilding")
        scene_id = EditorInterface.get_edited_scene_root().get_instance_id()
        dirty_scenes = EditorInterface.get_unsaved_scenes()
        _state({"phase": "ready", "round": round, "checks": _checks})
        var deadline := Time.get_ticks_msec() + 90000
        while Time.get_ticks_msec() < deadline:
            await _frames(1)
            if panel.get("WorkspaceReady"):
                # Keep a context refresh pending as the normal assembly watcher observes the build.
                for plugin in _nodes(get_tree().root):
                    if plugin.get_script() and plugin.get_script().resource_path == "res://addons/story_graph/StoryGraphPlugin.cs":
                        plugin.call("FilesChanged")
                panel.call("InspectorChanged")
            if stamp.get("Build") == round and panel.get("WorkspaceReady") and panel.get("WorkspaceGeneration") > generation:
                break
        if not _check(stamp.get("Build") == round and panel.get("WorkspaceReady") and panel.get("WorkspaceGeneration") > generation, "Real external rebuild %d reloads and initializes the same live editor" % round):
            return
        await _frames(12)
        _check(stamp.get("GeneratedCommandsCurrent"), "Generated command additions and removals follow the reloaded assembly")
        _check(panel.get_instance_id() == panel_id and panel.get("Graph") == graph and panel.get("Dirty"), "Current graph identity and unsaved edits survive assembly reload")
        _check(_action(graph).get_instance_id() == action_id and is_equal_approx(_action(graph).get("Seconds"), 0.125 * round), "Typed action identity and Inspector value survive reload")
        _check(graph.get("Beats")[1].get("Actions")[0].get("Call").get_instance_id() == call_id and graph.get("Catalog").get_instance_id() == catalog_id and graph.get("Cast")[0].get_instance_id() == cast_id, "Typed call, catalog and character references retain identity")
        _check(welcome.get_instance_id() == root_graph_id and EditorInterface.get_edited_scene_root().get_instance_id() == scene_id and EditorInterface.get_unsaved_scenes() == dirty_scenes, "Authored scene identity and dirtiness remain unchanged; before=%s/%s after=%s/%s" % [scene_id, str(dirty_scenes), EditorInterface.get_edited_scene_root().get_instance_id(), str(EditorInterface.get_unsaved_scenes())])
        if _failed:
            return
        var scene := EditorInterface.get_edited_scene_root()
        _check(scene.get_node("Bindings").call("Resolve", "beacon") == scene.get_node("Tower/Beacon"), "Scene binding lookup rebuilds after reload")
        _check(EditorInterface.get_inspector().get_edited_object() == _action(graph), "Inspector restores the selected nested action")
        _check(panel.get("Canvas").get_node("b" + beat.get("Id")).selected, "Canvas selection survives reload")
        _check(_counts(panel) == counts, "Every menu and checkpoint control is rebuilt without duplicates")
        _check(panel.call("HasDocumentUndo") and panel.call("HasDocumentRedo"), "Document undo and redo cursors both survive reload")
        _menu(panel, "Edit", 7)
        _check(graph.get("Beats").size() == beats + 1, "Restored document redo executes")
        _menu(panel, "Edit", 6)
        _check(graph.get("Beats").size() == beats, "Restored document undo executes")
        # The native editor Undo/Redo bridge must be reconstructed as well.
        for node in _nodes(get_tree().root):
            if node.get_script() and node.get_script().resource_path == "res://addons/story_graph/StoryGraphUndoMenu.gd" and node.call("menu_count") > 0:
                node.call("redo_menu")
                _check(graph.get("Beats").size() == beats + 1, "Native editor Redo routes to the restored document")
                node.call("undo_menu")
                _check(graph.get("Beats").size() == beats, "Native editor Undo routes to the restored document")
                break
        _menu(panel, "Scene", 12)
        _menu(panel, "Scene", 13)
        _menu(panel, "Scene", 11)
        _menu(panel, "Scene", 14)
        _menu(panel, "Scene", 15)
        _menu(panel, "View", 19)
        _menu(panel, "View", 20)
        _menu(panel, "View", 21)
        _menu(panel, "View", 16)
        _menu(panel, "View", 17)
        _menu(panel, "View", 18)
        _menu(panel, "View", 18)
        _menu(panel, "Edit", 10)
        panel.call("Play")
        _check(not panel.get_node(PREVIEW + "Next").disabled, "Rehearsal can run after reload: " + panel.get_node(PREVIEW + "Speaker").text + " / " + panel.get_node(PREVIEW + "Text").text)
        if _failed:
            return
        panel.call("StopPreview")
        _menu(panel, "Add", 6)
        _menu(panel, "Edit", 8)
        _check(graph.get("Beats").size() == beats, "Delete menu removes the selected new node exactly once")
        _menu(panel, "Add", 6)
        var selected_nodes: Array[StringName] = [StringName("b" + graph.get("Beats")[-1].get("Id"))]
        panel.get("Canvas").delete_nodes_request.emit(selected_nodes)
        _check(graph.get("Beats").size() == beats, "Native canvas delete request remains connected after reload")
        _menu(panel, "Edit", 9)
        _check(graph.get("Beats").size() == beats, "Arrange menu preserves authored graph contents")
        _menu(panel, "File", 3)
        _check(not panel.get("Dirty"), "File Save commits the restored document")
        for id in [1, 2, 4]:
            _menu(panel, "File", id)
            var dialog: FileDialog = panel.get_node("NewFile" if id == 1 else "OpenFile" if id == 2 else "SaveFile")
            _check(dialog.visible, "File menu action %d opens its dialog after reload" % id)
            dialog.canceled.emit()
            dialog.hide()
        _menu(panel, "File", 5)
        EditorInterface.open_scene_from_path("res://scenes/BasicDialogue.tscn")
        await _frames(10)
        EditorInterface.open_scene_from_path("res://scenes/SignalHouse.tscn")
        await _frames(10)
        panel.call("Open", graph)
        EditorInterface.set_main_screen_editor("Story Graph")
        await _frames(8)
        scene_id = EditorInterface.get_edited_scene_root().get_instance_id()
        _check(_counts(panel) == counts, "Scene switching keeps menu bindings intact")
        if _failed:
            return
    EditorInterface.set_plugin_enabled("story_graph", false)
    await _frames(12)
    _check(_panel() == null, "Final plugin disable releases its panel and registrations")
    _state({"phase": "done", "checks": _checks})
    print("STORY GRAPH LIVE RELOAD PASSED · %d checks" % _checks)
    get_tree().quit()
