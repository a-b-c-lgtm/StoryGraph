#if TOOLS
using Godot;
using System.Collections.Generic;
using System.Linq;
namespace StoryGraphKit.Editor;
[Tool]
public partial class StoryGraphPlugin : EditorPlugin,ISerializationListener
{
    StoryGraphTranslationParser _translations=null!;
    StoryRevisionExportPlugin? _revisionExport;
    Callable _inspectorHook;StoryGraphUndoMenu? _undoMenu;bool _sceneRefreshQueued,_refreshAssets;
    StoryGraphPanel _panel=null!;StoryConversationInspector _conversationInspector=null!;
    // Editor callbacks can arrive before _EnterTree or after disable/reload.
    // Deferred work must belong to the same workspace lifetime that scheduled it.
    bool _active,_requestedVisible,_hookRegistered;
    bool _restoring;int _undoMenuFrames;readonly StoryEditorSignals _signals=new();
    int _generation;
    StoryGraph? _inspectorAction;bool _retiringInspectorAction,_retainInspectorValue;
    EditorFileSystem? _filesystem;
    EditorInspector? _inspector;
    EditorUndoRedoManager? _history;
    readonly HashSet<string> _unconfirmedSceneSaves = new();
    bool ReadyPanel=>_active&&IsInstanceValid(_panel)&&!_panel.IsQueuedForDeletion()&&_panel.IsInsideTree()&&_panel.WorkspaceReady;
    enum DeferredWork {Scene,UndoMenu,History}
    void Defer(DeferredWork work)=>new Callable(this,nameof(RunDeferred)).CallDeferred((int)work,_generation);
    void RunDeferred(int work,int generation){
        if(generation!=_generation||!ReadyPanel)return;
        switch((DeferredWork)work){
            case DeferredWork.Scene:QueueSceneRefresh();break;
            case DeferredWork.UndoMenu:_undoMenuFrames=120;SetProcess(true);break;
            case DeferredWork.History:_panel.InspectorChanged();QueueSceneRefresh();break;

        }
    }
    public static CutsceneDefinition? DefinitionFor(GodotObject obj)=>StoryHostIntegration.Current.DefinitionFor(obj);
    public void OpenGraph(StoryGraph graph,GodotObject? source=null){if(!ReadyPanel)return;if(source!=null){_panel.RefreshSceneContext();_panel.OpenForSource(graph,source as Node);}else _panel.Open(graph);EditorInterface.Singleton.SetMainScreenEditor("Story Graph");}
    public void CreateFor(GodotObject owner){
        if(!ReadyPanel)return;
        EditorInterface.Singleton.SetMainScreenEditor("Story Graph");
        string outcome=DefinitionFor(owner)?.Outcomes.FirstOrDefault()??"done";
        _panel.RequestNew(graph=>{if(IsInstanceValid(owner))StoryHostIntegration.Current.AssignGraph(owner,graph,outcome,GetUndoRedo());},outcome);
    }
    public override void _EnterTree(){
        ++_generation;
        if(!IsInstanceValid(_panel)||_panel.IsQueuedForDeletion()){
            _panel=GD.Load<PackedScene>("res://addons/story_graph/StoryGraphPanel.tscn").Instantiate<StoryGraphPanel>();
            _panel.UiScale=EditorInterface.Singleton.GetEditorScale();
            EditorInterface.Singleton.GetEditorMainScreen().AddChild(_panel);_panel.Hide();
        }
        BindEditor();
    }
    void BindEditor(){
        ReleaseEditorBindings();
        _translations=new StoryGraphTranslationParser();AddTranslationParserPlugin(_translations);
        _revisionExport = new();
        AddExportPlugin(_revisionExport);
        _conversationInspector=new StoryConversationInspector{Plugin=this};AddInspectorPlugin(_conversationInspector);
        _panel.UndoHistory=GetUndoRedo();
        _panel.Inspect=resource=>EditorInterface.Singleton.EditResource(resource);
        _panel.ConfigureSchedule(StorySceneContext.LoadSchedule());
        _panel.LocateSource=node=>{EditorInterface.Singleton.GetSelection().Clear();EditorInterface.Singleton.GetSelection().AddNode(node);EditorInterface.Singleton.EditNode(node);};
        _panel.RequestCurrentScene=()=>ChangeScene(EditorInterface.Singleton.GetEditedSceneRoot());
        _panel.MarkEdited=(graph,dirty)=>EditorInterface.Singleton.SetObjectEdited(graph,dirty);
        _panel.SaveSceneOwner=path=>EditorInterface.Singleton.GetEditedSceneRoot()?.SceneFilePath == path
            ? EditorInterface.Singleton.SaveScene() : Error.Unavailable;
        _signals.Connect(this,SignalName.SceneChanged,new Callable(this,nameof(ChangeScene)));
        _signals.Connect(this,SignalName.SceneClosed,new Callable(this,nameof(SceneWasClosed)));
        _signals.Connect(this,SignalName.SceneSaved,new Callable(this,nameof(SceneWasSaved)));
        _filesystem=EditorInterface.Singleton.GetResourceFilesystem();
        _signals.Connect(_filesystem,EditorFileSystem.SignalName.FilesystemChanged,new Callable(this,nameof(FilesChanged)));
        _signals.Connect(_filesystem,EditorFileSystem.SignalName.ResourcesReload,new Callable(this,nameof(ResourcesReloaded)));
        _signals.Connect(GetTree(),SceneTree.SignalName.NodeAdded,new Callable(this,nameof(SceneNodeChanged)));
        _signals.Connect(GetTree(),SceneTree.SignalName.NodeRemoved,new Callable(this,nameof(SceneNodeChanged)));
        // Named object/method Callables contain no old-context delegate handle.
        _inspectorHook=new Callable(this,nameof(InspectorUndoHook));
        AddUndoRedoInspectorHookCallback(_inspectorHook);_hookRegistered=true;
        _inspector=EditorInterface.Singleton.GetInspector();
        _signals.Connect(_inspector,EditorInspector.SignalName.PropertyEdited,new Callable(this,nameof(InspectorEdited)));
        _history=GetUndoRedo();
        _signals.Connect(_history,EditorUndoRedoManager.SignalName.VersionChanged,new Callable(this,nameof(HistoryChanged)));
        _signals.Connect(_history,EditorUndoRedoManager.SignalName.HistoryChanged,new Callable(this,nameof(HistoryChanged)));
        _active=true;_restoring=false;
        _MakeVisible(_requestedVisible);Defer(DeferredWork.Scene);Defer(DeferredWork.UndoMenu);
        _panel.RestoreInspectorSelection();
    }
    public void InspectorUndoHook(GodotObject manager,GodotObject modified,string property,Variant value){
        if(!ReadyPanel||_panel.Graph==null||!_panel.OwnsResource(modified))return;
        var history=(EditorUndoRedoManager)manager;
        history.AddDoMethod(this,nameof(InspectorDo),_panel.Graph);
        history.AddUndoMethod(this,nameof(InspectorUndo),_panel.Graph,modified,property,value);
    }
    public override void _Process(double delta){
        if(_restoring){
            if(IsInstanceValid(_panel)&&_panel.WorkspaceReady){BindEditor();return;}
            return;
        }
        if(!ReadyPanel){SetProcess(false);return;}
        if(_sceneRefreshQueued){
            var root=EditorInterface.Singleton.GetEditedSceneRoot();
            // Scene replacement can temporarily expose no root, or an entering tree.
            // Wait for the current editor root; never rediscover against a retired one.
            if(root==null&&EditorInterface.Singleton.GetOpenScenes().Length>0||root!=null&&!root.IsNodeReady())return;
            _sceneRefreshQueued=false;bool assets=_refreshAssets;_refreshAssets=false;
            if(assets)_panel.ConfigureSchedule(StorySceneContext.LoadSchedule());
            SynchronizeScene(root,assets);
        }
        if(_undoMenuFrames>0){
            --_undoMenuFrames;var menu=new StoryGraphUndoMenu(GetTree().Root,_panel);
            if(menu.Count>0){_undoMenu?.Dispose();_undoMenu=menu;_panel.NativeUndoMenu=menu;_undoMenuFrames=0;}
            else menu.Dispose();
        }
        SetProcess(_sceneRefreshQueued||_undoMenuFrames>0);
    }

    public void InspectorDo(StoryGraph graph){
        if(!ReadyPanel)return;
        _retainInspectorValue=_history?.IsCommittingAction()==true;
        _panel.NativeInspectorDo(graph);_inspectorAction=graph;
    }
    public void InspectorUndo(StoryGraph graph,GodotObject modified,string property,Variant value){
        if(!ReadyPanel)return;
        // Retire the native mirror without replacing the resource being edited.
        if(_retiringInspectorAction&&_retainInspectorValue)modified.Set(property,value);
        else _panel.RestoreDocumentFromHistory(graph);
    }
    void HistoryChanged(){
        // The document already owns this edit and its saved checkpoint. Leaving
        // a second applied action in scene history would keep a fully undone
        // graph's scene dirty. Consume only the action that just committed.
        if(_inspectorAction!=null&&!_retiringInspectorAction&&_history?.IsCommittingAction()==false){
            // Never carry a request into a later, unrelated native action.
            _inspectorAction=null;
            if(_undoMenu?.Count>0){
                _retiringInspectorAction=true;
                try{_undoMenu.UndoNative();}
                finally{_retiringInspectorAction=false;_retainInspectorValue=false;}
            }
        }
        Defer(DeferredWork.History);
    }
    void InspectorEdited(string property){if(!ReadyPanel)return;if(_panel.Visible)_panel.InspectorChanged();QueueSceneRefresh();}
    void ChangeScene(Node? root)=>QueueSceneRefresh();
    void SynchronizeScene(Node? root,bool assets){
        if(_panel.ContextRoot==root){_panel.RefreshSceneContext(assets);return;}
        string previous=_panel.ContextScenePath;
        _panel.UseScene(root,()=>{if(previous.Length>0&&ResourceLoader.Exists(previous))EditorInterface.Singleton.OpenSceneFromPath(previous);});
    }
    void SceneWasSaved(string path)
    {
        if (!ReadyPanel) return;
        // The editor can emit the notification before checking the save result.
        if (_panel.ConfirmSceneSaved(path)) _unconfirmedSceneSaves.Remove(path);
        else _unconfirmedSceneSaves.Add(path);
    }

    void SceneWasClosed(string path)
    {
        if (ReadyPanel && !_unconfirmedSceneSaves.Remove(path))
            _panel.DiscardSceneChanges(path);
        QueueSceneRefresh();
    }
    void FilesChanged(){_refreshAssets=true;QueueSceneRefresh();}
    void ResourcesReloaded(string[] paths)=>FilesChanged();
    void SceneNodeChanged(Node node){
        if(!ReadyPanel)return;
        var root=EditorInterface.Singleton.GetEditedSceneRoot();
        if(root!=_panel.ContextRoot||node==root||node==_panel.ContextRoot||root!=null&&(root.IsAncestorOf(node)||node.Owner==root))QueueSceneRefresh();
    }
    void QueueSceneRefresh(){
        if(!ReadyPanel||_sceneRefreshQueued)return;_sceneRefreshQueued=true;SetProcess(true);
    }

    public override bool _HasMainScreen()=>true;
    public override string _GetPluginName()=>"Story Graph";
    Texture2D? _icon;
    public override Texture2D _GetPluginIcon(){
        if(IsInstanceValid(_icon))return _icon!;
        // Godot asks for main-screen icons before the initial asset import.
        // Decode the vector once so a fresh install needs no .import cache.
        using var image=new Image();
        var error=image.LoadSvgFromString(FileAccess.GetFileAsString("res://addons/story_graph/icons/StoryGraph.svg"));
        if(error!=Error.Ok)throw new System.InvalidOperationException("Cannot load StoryGraph icon: "+error);
        return _icon=ImageTexture.CreateFromImage(image);
    }
    public override bool _Handles(GodotObject obj)=>ReadyPanel&&(obj is StoryGraph or StoryBeat or StoryAction or StoryChoice or FactDefinition or FactBinding or FactCatalog or CharacterDefinition or StoryCall or StoryArgument or StorySceneReference or StoryPredicate or StoryTextToken or StoryGraphKit.CutsceneDefinition||_panel.Visible&&StoryHostIntegration.Current.HandlesResource(obj));
    public override void _Edit(GodotObject obj){if(!ReadyPanel)return;if(obj is StoryGraph graph)OpenGraph(graph);else if(DefinitionFor(obj)?.Graph is {} linked)OpenGraph(linked);}
    public override void _MakeVisible(bool visible){
        _requestedVisible=visible;
        if(!ReadyPanel)return;
        bool opening=visible&&!_panel.Visible;_panel.Visible=visible;
        if(opening)_panel.FrameStart();
    }
    public override string _GetUnsavedStatus(string forScene){
        if(!ReadyPanel)return "";
        if(OS.GetCmdlineUserArgs().Contains("--story-graph-quit-test"))GD.Print($"QUIT STATUS · scene={forScene} dirty={_panel.Dirty} path={_panel.Graph?.ResourcePath} beats={_panel.Graph?.Beats.Count}");
        return string.Join("\n", _panel.DirtyGraphs
            .Where(graph => string.IsNullOrEmpty(forScene)
                ? StoryGraphAssets.SceneOwner(graph) == null
                : StoryGraphAssets.SceneOwner(graph) == forScene)
            .Select(graph => "Story graph: " + graph.Title));
    }
    public override void _SaveExternalData(){
        if(!ReadyPanel)return;
        if(OS.GetCmdlineUserArgs().Contains("--story-graph-quit-test"))GD.Print($"QUIT SAVE HOOK · dirty={_panel.Dirty} path={_panel.Graph?.ResourcePath} beats={_panel.Graph?.Beats.Count}");
        _panel.SaveAllDirty();
    }
    void ReleaseEditorBindings(){
        _inspectorAction=null;_retiringInspectorAction=false;_retainInspectorValue=false;
        _undoMenu?.Dispose();_undoMenu=null;if(IsInstanceValid(_panel))_panel.NativeUndoMenu=null;
        _signals.Clear();_filesystem=null;_history=null;_inspector=null;
        _unconfirmedSceneSaves.Clear();
        if(_hookRegistered){RemoveUndoRedoInspectorHookCallback(_inspectorHook);_hookRegistered=false;}_inspectorHook=default;
        if(IsInstanceValid(_conversationInspector)){_conversationInspector.ReleaseControls();RemoveInspectorPlugin(_conversationInspector);_conversationInspector.Dispose();}_conversationInspector=null!;
        if (IsInstanceValid(_revisionExport)) { RemoveExportPlugin(_revisionExport); _revisionExport.Dispose(); }
        _revisionExport = null;
        if(IsInstanceValid(_translations)){RemoveTranslationParserPlugin(_translations);_translations.Dispose();}_translations=null!;
    }
    public void OnBeforeSerialize(){
        if(!_active&&!_restoring)return;
        SetMeta("_story_graph_panel",_panel);SetMeta("_story_graph_visible",_requestedVisible);
        _active=false;++_generation;_sceneRefreshQueued=false;_refreshAssets=false;_undoMenuFrames=0;SetProcess(false);
        _panel.PrepareReload();ReleaseEditorBindings();
    }
    public void OnAfterDeserialize(){
        _active=false;++_generation;_sceneRefreshQueued=false;_refreshAssets=false;_undoMenuFrames=0;
        if(!HasMeta("_story_graph_panel"))return;
        _panel=GetMeta("_story_graph_panel").As<StoryGraphPanel>();_requestedVisible=GetMeta("_story_graph_visible").AsBool();
        RemoveMeta("_story_graph_panel");RemoveMeta("_story_graph_visible");
        _hookRegistered=false;_restoring=true;SetProcess(true);
    }
    public override void _ExitTree(){
        _active=false;_restoring=false;++_generation;_sceneRefreshQueued=false;_refreshAssets=false;_undoMenuFrames=0;if(IsInstanceValid(this))SetProcess(false);
        ReleaseEditorBindings();
        if(IsInstanceValid(_panel)&&!_panel.IsQueuedForDeletion())_panel.QueueFree();_panel=null!;
    }
}
#endif
