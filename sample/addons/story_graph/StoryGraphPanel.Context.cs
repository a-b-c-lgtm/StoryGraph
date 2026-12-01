using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

namespace StoryGraphKit.Editor;
public partial class StoryGraphPanel
{
    StorySceneContext _sceneContext=new(null);
    Resource[] _schedule=Array.Empty<Resource>();StoryGraphAsset[]? _libraryAssets;
    bool _libraryInvalid = true;
    void InvalidateLibrary() => _libraryInvalid = true;
    OptionButton _invocations=null!;Label _contextLabel=null!;
    Button _locate=null!,_playControl=null!;
    readonly List<(string Path,StoryGraph? Graph)> _browserEntries=new();
    List<StoryInvocation> _activeInvocations=new();bool _libraryMode,_browserReady;
    internal Action? RequestCurrentScene=null;
    internal Action<Node>? LocateSource=null;
    internal string ContextScenePath=>_sceneContext.ScenePath;
    internal Node? ContextRoot=>_sceneContext.Available?_sceneContext.Root:null;
    internal bool LibraryMode=>_libraryMode;
    internal IReadOnlyList<StoryInvocation> SceneInvocations=>_sceneContext.Invocations;
    internal void ConfigureSchedule(Resource[] schedule){_schedule=schedule;InvalidateLibrary();}
    void InitializeBrowser(bool restoring=false){
        _library=GetNode<OptionButton>(Rows+"Navigation/Graphs");
        _contextLabel=GetNode<Label>(Rows+"MenuBar/Context");_invocations=GetNode<OptionButton>(Rows+"Navigation/Callers");
        _locate=GetNode<Button>(Rows+"Navigation/Locate");
        Bind(_library,OptionButton.SignalName.ItemSelected,Callable.From<long>(index=>{var item=_browserEntries[(int)index];var graph=item.Graph??StoryGraphAssets.Open(item.Path);if(graph!=null)Open(graph);else{InvalidateLibrary();UpdateLibrary();Status("Graph asset no longer exists. Refresh the library.");}}));
        Bind(_invocations,OptionButton.SignalName.ItemSelected,Callable.From<long>(_=>UpdateContextLabel()));
        Bind(_locate,BaseButton.SignalName.Pressed,new Callable(this,nameof(LocateCaller)));
        if(!restoring)_libraryMode=!Engine.IsEditorHint();_browserReady=true;UpdateLibrary();
    }
    StoryInvocation? CurrentInvocation=>_invocations.Selected>=0&&_invocations.Selected<_activeInvocations.Count?_activeInvocations[_invocations.Selected]:null;
    internal void SetLibraryMode(bool library){
        if(library){_libraryMode=true;StopPreview();UpdateLibrary();return;}
        void Apply(){_libraryMode=false;var target=SceneGraphs().FirstOrDefault(g=>g==Graph)??SceneGraphs().FirstOrDefault();SelectContextGraph(target);}
        var next=SceneGraphs().FirstOrDefault(g=>g==Graph)??SceneGraphs().FirstOrDefault();
        if(next==Graph)Apply();else RequestSwitch(Apply);
    }
    StoryGraph[] SceneGraphs()=>_sceneContext.Invocations.Select(i=>i.Graph).Where(g=>g!=null).Cast<StoryGraph>().Distinct().OrderBy(g=>g.ResourcePath,StringComparer.Ordinal).ToArray();
    internal void UseScene(Node? root,Action? canceled=null){
        var next=new StorySceneContext(root,_schedule);var target=next.Invocations.Select(i=>i.Graph).FirstOrDefault(g=>g==Graph)??next.Invocations.Select(i=>i.Graph).FirstOrDefault();
        // Replacing the current scene from disk is a rebind, not a document switch.
        // Keep an open graph (including dirty history) while the new callers settle.
        if(root!=null&&ContextScenePath.Length>0&&root.SceneFilePath==ContextScenePath){
            _sceneContext=next;
            if(!_libraryMode&&Graph==null&&target!=null)SelectContextGraph(target);else UpdateLibrary();
            return;
        }
        void Apply(){_sceneContext=next;_libraryMode=false;SelectContextGraph(target);}
        // Scene-owned graphs stay dirty in their own scene tabs. Godot handles
        // their Save and Don't Save choices when the owning scene closes.
        if (target == Graph || Graph != null && StoryGraphAssets.SceneOwner(Graph) != null) Apply();
        else RequestSwitch(Apply, canceled);
    }
    internal void RefreshSceneContext(bool assets=false){
        if(!_browserReady)return;if(assets)InvalidateLibrary();
        _sceneContext=new(_sceneContext.Available?_sceneContext.Root:null,_schedule);
        if(!_libraryMode&&Graph==null&&_sceneContext.Invocations.Select(i=>i.Graph).FirstOrDefault(g=>g!=null) is {} discovered){SelectContextGraph(discovered);return;}
        if(Graph!=null&&!_sceneContext.Invocations.Any(i=>i.Graph==Graph))_libraryMode=true;
        UpdateLibrary();
    }
    internal void OpenForSource(StoryGraph graph,Node? source){
        void Apply(){_libraryMode=!_sceneContext.Invocations.Any(i=>i.Graph==graph);OpenResolved(graph);SelectSource(source);}
        if(Graph==graph)Apply();else RequestSwitch(Apply);
    }
    void OpenCalledGraph(StoryBeat beat){
        if(beat.CalledGraph is not {} child)return;
        var caller=CurrentInvocation;bool library=_libraryMode;
        string path=caller?.Label+" → "+Graph!.Title+" / "+beat.Heading;
        RequestSwitch(()=>{
            RefreshSceneContext();_libraryMode=library||!_sceneContext.Invocations.Any(i=>i.Graph==child);OpenResolved(child);
            int index=_activeInvocations.FindIndex(i=>i.Definition==caller?.Definition&&i.Source==caller?.Source&&i.Label==path);
            if(index>=0)_invocations.Select(index);UpdateContextLabel();
        });
    }
    void SelectContextGraph(StoryGraph? graph){
        StopPreview();
        if(graph!=null){if(Graph==graph){UpdateLibrary();return;}OpenResolved(graph);return;}
        Graph=null;_selected="";_canvas.ClearConnections();foreach(var view in _views.Values){_canvas.RemoveChild(view);view.QueueFree();}_views.Clear();
        Clear(_facts);Clear(_choices);_portrait.Hide();_next.Disabled=true;RefreshDirty();UpdateLibrary();
        _speaker.Text="No graphs used by this scene";_text.Text="Assign a conversation to a scene trigger, or choose All graphs / Library to browse reusable graphs.";
    }
    void SelectSource(Node? source){
        int index=source==null?0:_activeInvocations.FindIndex(i=>i.Source==source);
        if(_activeInvocations.Count>0)_invocations.Select(Math.Max(0,index));UpdateContextLabel();
    }
    void UpdateLibrary(){
        if(!_browserReady)return;
        var previous=CurrentInvocation;
        _library.Clear();_browserEntries.Clear();
        if(_libraryMode){
            if (_libraryInvalid || _libraryAssets == null)
            {
                _libraryAssets = StoryGraphAssets.Find();
                _libraryInvalid = false;
            }
            var assets=_libraryAssets.ToDictionary(asset=>asset.Path,StringComparer.Ordinal);
            // Include live/unsaved graphs and prefer the current document instance over a disk copy.
            foreach(var graph in SceneGraphs().Concat(DirtyGraphs))assets[StoryGraphAssets.Key(graph)]=new(graph.ResourcePath,graph.Title,graph);
            if(Graph!=null)assets[StoryGraphAssets.Key(Graph)]=new(Graph.ResourcePath,Graph.Title,Graph);
            foreach(var asset in assets.Values.OrderBy(asset=>StoryGraphAssets.Label(asset),StringComparer.Ordinal)){
                _library.AddItem(StoryGraphAssets.Label(asset));_library.SetItemMetadata(_library.ItemCount-1,asset.Path);_browserEntries.Add((asset.Path,asset.Graph));
            }
        }else foreach(var graph in SceneGraphs()){
            _library.AddItem(graph.Title.Length>0?graph.Title:graph.ResourcePath.GetFile());_library.SetItemMetadata(_library.ItemCount-1,graph.ResourcePath);_browserEntries.Add((graph.ResourcePath,graph));
        }
        int match=Graph==null?-1:_browserEntries.FindIndex(i=>i.Graph==Graph||Graph.ResourcePath.Length>0&&i.Path==Graph.ResourcePath);
        _library.Select(match);_library.Disabled=_library.ItemCount==0;
        if(match<0)_library.Text=Graph?.Title??"No graphs in this scene";
        _activeInvocations=_libraryMode?new():_sceneContext.Invocations.Where(i=>i.Graph==Graph).ToList();
        _invocations.Clear();foreach(var invocation in _activeInvocations)_invocations.AddItem(invocation.Label);
        _invocations.Disabled=_activeInvocations.Count==0;if(_activeInvocations.Count==0)_invocations.Text=_libraryMode?"No caller — Library rehearsal":"No calling trigger";
        int sourceIndex=previous==null?-1:_activeInvocations.FindIndex(i=>i.Source==previous.Source&&i.Label==previous.Label&&i.Definition==previous.Definition);if(sourceIndex>=0)_invocations.Select(sourceIndex);UpdateContextLabel();
    }
    void UpdateBrowserEnabled(){if(!_browserReady)return;_playControl.Disabled=Graph==null;UpdateMenuStates();}
    void UpdateContextLabel(){
        UpdateBrowserEnabled();
        bool linked=!_libraryMode&&CurrentInvocation!=null;
        string name=_sceneContext.Name;_contextLabel.Text=_libraryMode?"Library · sandbox":"Scene: "+(name.Length>30?name[..28]+"…":name);
        _contextLabel.TooltipText=_libraryMode?"Browsing all graph assets. Rehearsal is sandboxed; scene bindings are not validated.":_sceneContext.ScenePath;
        _library.TooltipText="Choose the graph to edit. Scene → Browse controls which graphs are listed.\n"+(Graph?.ResourcePath??"No graph selected");
        _invocations.TooltipText="Choose which trigger or external schedule calls this graph. This selects the scene-binding validation context.\n"+(linked?CurrentInvocation!.Label:"No scene caller selected; Library rehearsal describes actions only.");
        _locate.Disabled=!CanLocateCaller();
    }
    internal List<string> CurrentSceneErrors()=>CurrentInvocation is {} invocation?invocation.Graph!=Graph?new(){"The invocation changed its graph. Refresh the scene context."}:_sceneContext.Errors(invocation):new();
    internal List<string> AllSceneErrors()=>_sceneContext.Invocations.Where(i=>i.NestedGraph==null).SelectMany(i=>_sceneContext.Errors(i).Select(e=>i.Label+": "+e)).Distinct().ToList();
    void ValidateSceneContext(){
        var errors=AllSceneErrors();if(_sceneContext.Available)errors.AddRange(StorySceneValidation.Health(_sceneContext.Root!));_speaker.Text=errors.Count==0?"Scene bindings valid":"Scene binding errors";
        _text.Text=errors.Count==0?$"{_sceneContext.Invocations.Count} invocation(s) validated in {_sceneContext.Name}.":string.Join("\n",errors);
        Status(errors.Count==0?"Scene validation passed":errors.Count+" scene binding error(s)");
    }
}
