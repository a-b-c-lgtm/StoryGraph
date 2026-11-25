using Godot;
using System.Collections.Generic;
namespace StoryGraphKit.Editor;

// Every native-owned managed callback has a reload-time release path.
internal sealed class StoryEditorSignals
{
    readonly List<(GodotObject Owner,StringName Signal,Callable Callback)> _connections=new();
    public void Connect(GodotObject owner,StringName signal,Callable callback){
        _connections.RemoveAll(c=>!GodotObject.IsInstanceValid(c.Owner));
        if(owner.IsConnected(signal,callback))return;
        owner.Connect(signal,callback);_connections.Add((owner,signal,callback));
    }
    public void Disconnect(GodotObject owner,StringName signal,Callable callback){
        if(GodotObject.IsInstanceValid(owner)&&owner.IsConnected(signal,callback))owner.Disconnect(signal,callback);
        _connections.RemoveAll(c=>c.Owner==owner&&c.Signal==signal&&c.Callback.Equals(callback));
    }
    public void Clear(){
        foreach(var c in _connections)if(GodotObject.IsInstanceValid(c.Owner)&&c.Owner.IsConnected(c.Signal,c.Callback))c.Owner.Disconnect(c.Signal,c.Callback);
        _connections.Clear();
    }
}
