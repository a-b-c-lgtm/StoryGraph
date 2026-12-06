@tool
extends Node

# Native editor menu callbacks are opaque custom Callables. Keep them entirely
# on the native Variant side rather than round-tripping through C# Callable.
var _panel: Control
var _menus: Array[Dictionary] = []

func attach(root: Node, panel: Control) -> void:
    detach()
    _panel = panel
    for node in _descendants(root):
        if not node is PopupMenu:
            continue
        var popup: PopupMenu = node
        var undo := -1
        var redo := -1
        for index in popup.item_count:
            var text := popup.get_item_text(index).replace("&", "")
            if text == "Undo" or text.begins_with("Undo ") or text.begins_with("Undo:"):
                undo = index
            if text == "Redo" or text.begins_with("Redo ") or text.begins_with("Redo:"):
                redo = index
        if undo < 0 or redo < 0:
            continue
        var connections := popup.get_signal_connection_list("id_pressed")
        # Exclude LineEdit/GraphEdit context menus: their text undo stays native.
        var editor_menu := false
        for connection in connections:
            var owner: Object = connection.callable.get_object()
            if is_instance_valid(owner) and owner.is_class("EditorNode"):
                editor_menu = true
        if not editor_menu:
            continue
        var route := _route.bind(popup, undo, redo, connections)
        var update := _update.bind(popup, undo, redo, popup.get_item_text(undo), popup.get_item_text(redo))
        for connection in connections:
            popup.id_pressed.disconnect(connection.callable)
        popup.id_pressed.connect(route)
        popup.about_to_popup.connect(update)
        _menus.append({"popup": popup, "undo": undo, "redo": redo,
            "connections": connections, "route": route, "update": update})

func _route(id: int, popup: PopupMenu, undo: int, redo: int, connections: Array) -> void:
    if is_instance_valid(_panel) and _panel.call("UsesDocumentUndo"):
        if id == popup.get_item_id(undo):
            _panel.call("UndoDocument")
            return
        if id == popup.get_item_id(redo):
            _panel.call("RedoDocument")
            return
    _forward(id, connections)

func _forward(id: int, connections: Array) -> void:
    for connection in connections:
        if connection.flags & CONNECT_DEFERRED:
            connection.callable.call_deferred(id)
        else:
            connection.callable.call(id)

func _update(popup: PopupMenu, undo: int, redo: int, undo_text: String, redo_text: String) -> void:
    if not is_instance_valid(_panel) or not _panel.call("UsesDocumentUndo"):
        popup.set_item_text(undo, undo_text)
        popup.set_item_text(redo, redo_text)
        return
    popup.set_item_disabled(undo, not _panel.call("HasDocumentUndo"))
    popup.set_item_disabled(redo, not _panel.call("HasDocumentRedo"))
    popup.set_item_text(undo, "Undo " + str(_panel.call("DocumentUndoLabel")) if _panel.call("HasDocumentUndo") else "Undo")
    popup.set_item_text(redo, "Redo " + str(_panel.call("DocumentRedoLabel")) if _panel.call("HasDocumentRedo") else "Redo")

func menu_count() -> int:
    return _menus.size()

# Used synchronously after an owned Inspector action commits. Bypass the
# document route so Godot also restores the native scene-history version.
func undo_native() -> void:
    assert(not _menus.is_empty(), "No native editor Undo menu was found.")
    var menu := _menus[0]
    _forward(menu.popup.get_item_id(menu.undo), menu.connections)

func undo_menu() -> void:
    assert(not _menus.is_empty(), "No native editor Undo menu was found.")
    var menu := _menus[0]
    menu.popup.id_pressed.emit(menu.popup.get_item_id(menu.undo))

func redo_menu() -> void:
    assert(not _menus.is_empty(), "No native editor Redo menu was found.")
    var menu := _menus[0]
    menu.popup.id_pressed.emit(menu.popup.get_item_id(menu.redo))

func menu_state() -> Vector2i:
    assert(not _menus.is_empty(), "No native editor Undo/Redo menu was found.")
    var menu := _menus[0]
    menu.popup.about_to_popup.emit()
    return Vector2i(int(not menu.popup.is_item_disabled(menu.undo)), int(not menu.popup.is_item_disabled(menu.redo)))

func detach() -> void:
    for menu in _menus:
        if not is_instance_valid(menu.popup):
            continue
        if menu.popup.id_pressed.is_connected(menu.route):
            menu.popup.id_pressed.disconnect(menu.route)
        if menu.popup.about_to_popup.is_connected(menu.update):
            menu.popup.about_to_popup.disconnect(menu.update)
        for connection in menu.connections:
            if connection.callable.is_valid() and not menu.popup.id_pressed.is_connected(connection.callable):
                menu.popup.id_pressed.connect(connection.callable, connection.flags)
    _menus.clear()

func _exit_tree() -> void:
    detach()

func _descendants(root: Node) -> Array[Node]:
    var result: Array[Node] = [root]
    for child in root.get_children(true):
        result.append_array(_descendants(child))
    return result
