using System.Collections.Generic;
using Godot;
namespace StoryGraphKit.Editor;

// Immutable authored snapshots; each document owns its cursor and redo branch.
// Saving records a checkpoint without changing the undo/redo cursor.
internal sealed class StoryGraphHistory
{
    sealed record Revision(StoryGraph Snapshot,string Fingerprint,string Label);
    List<Revision> _revisions;
    List<Revision> _saved;
    int _cursor,_savedCursor;
    public StoryGraph Current=>_revisions[_cursor].Snapshot;
    public bool CanUndo=>_cursor>0;
    public bool CanRedo=>_cursor+1<_revisions.Count;
    public string UndoLabel=>CanUndo?_revisions[_cursor].Label:"";
    public string RedoLabel=>CanRedo?_revisions[_cursor+1].Label:"";
    public StoryGraphHistory(StoryGraph graph){
        _revisions=new(){new(GraphCopy.Of(graph),GraphFingerprint.Of(graph),"")};
        _saved=new(_revisions);
    }
    public void Capture(string label,StoryGraph graph){
        string fingerprint=GraphFingerprint.Of(graph);
        if(fingerprint==_revisions[_cursor].Fingerprint)return;
        if(CanRedo)_revisions.RemoveRange(_cursor+1,_revisions.Count-_cursor-1);
        _revisions.Add(new(GraphCopy.Of(graph),fingerprint,label));_cursor++;
    }
    public StoryGraph? Undo()=>CanUndo?_revisions[--_cursor].Snapshot:null;
    public StoryGraph? Redo()=>CanRedo?_revisions[++_cursor].Snapshot:null;
    public void MarkSaved(){_saved=new(_revisions);_savedCursor=_cursor;}
    // Discard unsaved work, while retaining the history present at the last save.
    public StoryGraph Discard(){_revisions=new(_saved);_cursor=_savedCursor;return Current;}
    internal Godot.Collections.Dictionary CaptureReloadState(){
        Godot.Collections.Array Pack(List<Revision> revisions){var items=new Godot.Collections.Array();foreach(var item in revisions)items.Add(new Godot.Collections.Dictionary{{"snapshot",item.Snapshot},{"fingerprint",item.Fingerprint},{"label",item.Label}});return items;}
        return new(){{"revisions",Pack(_revisions)},{"saved",Pack(_saved)},{"cursor",_cursor},{"saved_cursor",_savedCursor}};
    }
    StoryGraphHistory(){_revisions=new();_saved=new();}
    internal static StoryGraphHistory RestoreReloadState(Godot.Collections.Dictionary state){
        List<Revision> Unpack(string name){var items=new List<Revision>();foreach(var value in state[name].AsGodotArray()){var item=value.AsGodotDictionary();items.Add(new(item["snapshot"].As<StoryGraph>(),item["fingerprint"].AsString(),item["label"].AsString()));}return items;}
        return new(){_revisions=Unpack("revisions"),_saved=Unpack("saved"),_cursor=state["cursor"].AsInt32(),_savedCursor=state["saved_cursor"].AsInt32()};
    }
    StoryGraphHistory(StoryGraphHistory source){
        _revisions=new(source._revisions);_cursor=source._cursor;
        _saved=new(_revisions);_savedCursor=_cursor;
    }
    public StoryGraphHistory ForkSaved()=>new(this);
}
