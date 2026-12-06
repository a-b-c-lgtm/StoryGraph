#if TOOLS
using Godot;
using System;
namespace StoryGraphKit.Editor;

// Preserve opaque native editor Callables in GDScript: converting those menu
// connections to C# Callable loses their native custom-callable target.
internal sealed class StoryGraphUndoMenu : IDisposable
{
    readonly Node _bridge;
    internal int Count=>GodotObject.IsInstanceValid(_bridge)?_bridge.Call("menu_count").AsInt32():0;
    internal Vector2I MenuState=>_bridge.Call("menu_state").AsVector2I();
    internal void UndoNative()=>_bridge.Call("undo_native");
    internal void Undo()=>_bridge.Call("undo_menu");
    internal void Redo()=>_bridge.Call("redo_menu");
    public StoryGraphUndoMenu(Node root,StoryGraphPanel panel){
        _bridge=(Node)GD.Load<GDScript>("res://addons/story_graph/StoryGraphUndoMenu.gd").New().AsGodotObject();
        root.AddChild(_bridge,false,Node.InternalMode.Back);_bridge.Call("attach",root,panel);
    }
    public void Dispose(){
        if(!GodotObject.IsInstanceValid(_bridge))return;
        _bridge.Call("detach");_bridge.QueueFree();
    }
}
#endif
