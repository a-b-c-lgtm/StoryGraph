using Godot;
using System;
using System.Linq;
namespace StoryGraphKit.Editor;
public partial class StoryGraphPanel
{
    Resource? _restoreInspector;
    const string ReloadMeta="_story_graph_workspace";
    public void OnBeforeSerialize()=>PrepareReload();
    internal void PrepareReload(){
        if(!WorkspaceReady||HasMeta(ReloadMeta))return;
        CaptureActiveChange();RefreshDirty();
        var documents=new Godot.Collections.Array();
        foreach(var pair in _savedFingerprints)documents.Add(new Godot.Collections.Dictionary{{"graph",pair.Key},{"saved",pair.Value},{"history",History(pair.Key).CaptureReloadState()}});
        var initial=new Godot.Collections.Dictionary();foreach(var fact in _initial)initial[fact.Key]=fact.Value;
        var inputs=new Godot.Collections.Dictionary();foreach(var input in _previewInputs)inputs[input.Key]=input.Value;
        var library = new Godot.Collections.Array();
        foreach (var asset in _libraryAssets ?? Array.Empty<StoryGraphAsset>())
            library.Add(new Godot.Collections.Dictionary { { "path", asset.Path }, { "title", asset.Title } });
        // Native Variant metadata outlives the managed context; no CLR delegates or DTOs cross the boundary.
        SetMeta(ReloadMeta,new Godot.Collections.Dictionary{{"documents",documents},{"graph",Graph is {} current?Variant.From(current):default},{"selected",_selected},{"library",_libraryMode},
            {"scene",ContextRoot is {} root?Variant.From(root):default},{"schedule",new Godot.Collections.Array<Resource>(_schedule)},{"initial",initial},{"inputs",inputs},
            {"libraryAssets",library},{"libraryInvalid",_libraryInvalid},{"zoom",_canvas.Zoom},{"scroll",_canvas.ScrollOffset},{"scale",UiScale},{"wires",(int)_canvas.Wires}});
#if TOOLS
        if(EditorInterface.Singleton.GetInspector().GetEditedObject() is Resource inspected&&OwnsResource(inspected)){
            var saved=GetMeta(ReloadMeta).AsGodotDictionary();saved["inspector"]=inspected;SetMeta(ReloadMeta,saved);
        }
#endif
        _workspaceReady=false;_menusReady=false;_browserReady=false;++_workspaceGeneration;
        _frameTicks=0;_inspectorQueued=false;SetProcess(false);_signals.Clear();_observedCalls.Clear();
        _pendingSwitch=null;_cancelSwitch=null;_created=null;_savingCopy=false;_dragBefore=null;
        Inspect=null;MarkEdited=null;SaveSceneOwner=null;LocateSource=null;RequestCurrentScene=null;UndoEdit=null;RedoEdit=null;
        _switchDialog.Hide();_newFile.Hide();_openFile.Hide();_saveFile.Hide();
    }
    public void OnAfterDeserialize(){
        _workspaceReady=false;_menusReady=false;_browserReady=false;++_workspaceGeneration;
        _frameTicks=0;_inspectorQueued=false;SetProcess(false);
        if(HasMeta(ReloadMeta))new Callable(this,nameof(RestoreWorkspace)).CallDeferred(_workspaceGeneration);
    }
    void RestoreWorkspace(int generation){
        if(generation!=_workspaceGeneration||!IsInsideTree()||IsQueuedForDeletion()||!HasMeta(ReloadMeta))return;
        var state=GetMeta(ReloadMeta).AsGodotDictionary();
        _histories.Clear();_savedFingerprints.Clear();
        foreach(var value in state["documents"].AsGodotArray()){
            var document=value.AsGodotDictionary();var graph=document["graph"].As<StoryGraph>();
            _savedFingerprints[graph]=document["saved"].AsString();_histories[graph]=StoryGraphHistory.RestoreReloadState(document["history"].AsGodotDictionary());
        }
        _restoreInspector=state.ContainsKey("inspector")?state["inspector"].As<Resource>():null;
        Graph=state["graph"].As<StoryGraph>();_selected=state["selected"].AsString();_libraryMode=state["library"].AsBool();
        UiScale=state["scale"].AsSingle();_schedule=state["schedule"].AsGodotArray<Resource>().ToArray();
        _sceneContext=new(state["scene"].As<Node>(),_schedule);
        // Only catalog data crosses the reload. Open documents are saved above.
        if (state.ContainsKey("libraryAssets"))
        {
            _libraryAssets = state["libraryAssets"].AsGodotArray().Select(entry =>
            {
                var asset = entry.AsGodotDictionary();
                string title = asset.ContainsKey("title") ? asset["title"].AsString() : asset["graph"].As<StoryGraph>()?.Title ?? "";
                return new StoryGraphAsset(asset["path"].AsString(), title);
            }).ToArray();
            _libraryInvalid = state["libraryInvalid"].AsBool();
        }
        else { _libraryAssets = null; InvalidateLibrary(); }
        _initial.Clear();foreach(var fact in state["initial"].AsGodotDictionary())_initial[fact.Key.AsString()]=fact.Value.AsBool();
        _previewInputs.Clear();foreach(var input in state["inputs"].AsGodotDictionary())_previewInputs[input.Key.As<StoryInput>()]=input.Value.As<StoryArgument>();
        _execution=null;_views.Clear();_factInputs.Clear();_browserEntries.Clear();_activeInvocations.Clear();
        InitializeWorkspace(true);
        foreach(var child in _canvas.GetChildren().OfType<GraphNode>()){_canvas.RemoveChild(child);child.QueueFree();}
        Clear(_facts);Clear(_choices);_next.Disabled=true;_portrait.Hide();_previewGraph.Hide();
        _canvas.Wires=(StoryCanvas.WireKind)state["wires"].AsInt32();
        if(Graph!=null){Rebuild();RefreshDirty();}
        _canvas.Zoom=state["zoom"].AsSingle();_canvas.ScrollOffset=state["scroll"].AsVector2();
        _speaker.Text="Ready";_text.Text="Assembly reloaded. Document edits and undo/redo are preserved. Press Play to rehearse.";
        RemoveMeta(ReloadMeta);
        RestoreInspectorSelection();
    }
    internal void RestoreInspectorSelection(){
        if(Inspect==null)return;
        if(IsInstanceValid(_restoreInspector)){Inspect(_restoreInspector!);_restoreInspector=null;return;}
        if(Graph!=null&&_selected.Length>0&&Graph.Beats.FirstOrDefault(b=>b?.Id==_selected) is {} beat)Inspect(beat);
    }
}
