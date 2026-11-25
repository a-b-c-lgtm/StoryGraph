#if TOOLS
using Godot;
using System.Linq;
namespace StoryGraphKit.Editor;
[Tool]
public partial class StoryGraphPlugin : EditorPlugin
{
    StoryGraphTranslationParser _translations=null!;
    Callable _inspectorHook;StoryGraphUndoMenu? _undoMenu;bool _sceneRefreshQueued,_refreshAssets;
    StoryGraphPanel _panel=null!;StoryConversationInspector _conversationInspector=null!;
    // Editor callbacks can arrive before _EnterTree or after disable/reload.
    // Deferred work must belong to the same workspace lifetime that scheduled it.
    bool _active,_requestedVisible,_hookRegistered,_sceneSignalsRegistered;
    int _generation;
    EditorFileSystem? _filesystem;
    EditorInspector? _inspector;
    EditorUndoRedoManager? _history;
    bool ReadyPanel=>_active&&IsInstanceValid(_panel)&&!_panel.IsQueuedForDeletion()&&_panel.IsInsideTree();
    void Defer(System.Action action){
        int generation=_generation;
        Callable.From(()=>{if(generation==_generation&&ReadyPanel)action();}).CallDeferred();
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
        _translations=new StoryGraphTranslationParser();AddTranslationParserPlugin(_translations);
        _conversationInspector=new StoryConversationInspector{Plugin=this};AddInspectorPlugin(_conversationInspector);
        _panel=GD.Load<PackedScene>("res://addons/story_graph/StoryGraphPanel.tscn").Instantiate<StoryGraphPanel>();
        _panel.UndoHistory=GetUndoRedo();
        _panel.UiScale=EditorInterface.Singleton.GetEditorScale();
        EditorInterface.Singleton.GetEditorMainScreen().AddChild(_panel);_panel.Hide();
        _panel.Inspect=resource=>EditorInterface.Singleton.EditResource(resource);
        _panel.ConfigureSchedule(StorySceneContext.LoadSchedule());
        _panel.LocateSource=node=>{EditorInterface.Singleton.GetSelection().Clear();EditorInterface.Singleton.GetSelection().AddNode(node);EditorInterface.Singleton.EditNode(node);};
        _panel.RequestCurrentScene=()=>ChangeScene(EditorInterface.Singleton.GetEditedSceneRoot());
        SceneChanged+=ChangeScene;SceneClosed+=SceneWasClosed;_sceneSignalsRegistered=true;
        _filesystem=EditorInterface.Singleton.GetResourceFilesystem();_filesystem.FilesystemChanged+=FilesChanged;
        Defer(()=>ChangeScene(EditorInterface.Singleton.GetEditedSceneRoot()));
        // Godot's generic Save & Quit serializes resources marked edited, while
        // plugin-only quit prompts use _SaveExternalData. Support both paths.
        _panel.MarkEdited=(graph,dirty)=>EditorInterface.Singleton.SetObjectEdited(graph,dirty);
        // Canvas and Inspector edits share the graph's private history. Godot's
        // global resource history remains intact for unrelated editor work.
        _inspectorHook=Callable.From<GodotObject,GodotObject,string,Variant>((manager,modified,property,value)=>{
            if(!ReadyPanel||_panel.Graph==null||!_panel.OwnsResource(modified))return;
            var history=(EditorUndoRedoManager)manager;
            history.AddDoMethod(_panel,nameof(StoryGraphPanel.NativeInspectorDo),_panel.Graph);
            history.AddUndoMethod(_panel,nameof(StoryGraphPanel.RestoreDocumentFromHistory),_panel.Graph);
        });
        AddUndoRedoInspectorHookCallback(_inspectorHook);_hookRegistered=true;
        Defer(AttachUndoMenu);
        _inspector=EditorInterface.Singleton.GetInspector();_inspector.PropertyEdited+=InspectorEdited;
        _history=GetUndoRedo();_history.VersionChanged+=HistoryChanged;_history.HistoryChanged+=HistoryChanged;
        _active=true;
        _MakeVisible(_requestedVisible);
    }
    async void AttachUndoMenu(){
        if(!ReadyPanel)return;
        int generation=_generation;
        var panel=_panel;var tree=panel.GetTree();
        for(int i=0;i<120&&generation==_generation&&ReadyPanel;i++){
            var menu=new StoryGraphUndoMenu(tree.Root,panel);
            if(menu.Count>0){_undoMenu=menu;panel.NativeUndoMenu=menu;return;}
            menu.Dispose();await ToSignal(tree,SceneTree.SignalName.ProcessFrame);
        }
    }
    void HistoryChanged()=>Defer(()=>{_panel.InspectorChanged();QueueSceneRefresh();});
    void InspectorEdited(string property){if(!ReadyPanel)return;if(_panel.Visible)_panel.InspectorChanged();QueueSceneRefresh();}
    void ChangeScene(Node? root){
        if(!ReadyPanel)return;
        if(_panel.ContextRoot==root){_panel.RefreshSceneContext();return;}
        string previous=_panel.ContextScenePath;
        _panel.UseScene(root,()=>{if(previous.Length>0&&ResourceLoader.Exists(previous))EditorInterface.Singleton.OpenSceneFromPath(previous);});
    }
    void SceneWasClosed(string path)=>Defer(()=>ChangeScene(EditorInterface.Singleton.GetEditedSceneRoot()));
    void FilesChanged(){_refreshAssets=true;QueueSceneRefresh();}
    void QueueSceneRefresh(){
        if(!ReadyPanel||_sceneRefreshQueued)return;_sceneRefreshQueued=true;
        Defer(()=>{
            _sceneRefreshQueued=false;
            bool assets=_refreshAssets;_refreshAssets=false;
            if(assets)_panel.ConfigureSchedule(StorySceneContext.LoadSchedule());
            _panel.RefreshSceneContext(assets);
        });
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
    // Graphs are independent assets, not changes owned by whichever scene tab
    // happens to be active. Godot queries each closing scene before querying
    // editor-wide changes; reporting here for every scene repeats Don't Save.
    internal static string UnsavedStatus(StoryGraph? graph,bool dirty,string forScene)=>
        dirty&&string.IsNullOrEmpty(forScene)?"Story graph: "+graph?.Title:"";
    public override string _GetUnsavedStatus(string forScene){
        if(!ReadyPanel)return "";
        if(OS.GetCmdlineUserArgs().Contains("--story-graph-quit-test"))GD.Print($"QUIT STATUS · scene={forScene} dirty={_panel.Dirty} path={_panel.Graph?.ResourcePath} beats={_panel.Graph?.Beats.Count}");
        return string.IsNullOrEmpty(forScene)?string.Join("\n",_panel.DirtyGraphs.Select(graph=>UnsavedStatus(graph,true,""))):"";
    }
    public override void _SaveExternalData(){
        if(!ReadyPanel)return;
        if(OS.GetCmdlineUserArgs().Contains("--story-graph-quit-test"))GD.Print($"QUIT SAVE HOOK · dirty={_panel.Dirty} path={_panel.Graph?.ResourcePath} beats={_panel.Graph?.Beats.Count}");
        _panel.SaveAllDirty();
    }
    public override void _ExitTree(){
        _active=false;++_generation;_sceneRefreshQueued=false;_refreshAssets=false;
        _undoMenu?.Dispose();_undoMenu=null;
        if(IsInstanceValid(_translations)){RemoveTranslationParserPlugin(_translations);_translations.Dispose();}_translations=null!;
        if(_sceneSignalsRegistered){SceneChanged-=ChangeScene;SceneClosed-=SceneWasClosed;_sceneSignalsRegistered=false;}
        if(IsInstanceValid(_filesystem))_filesystem!.FilesystemChanged-=FilesChanged;_filesystem=null;
        if(_hookRegistered){RemoveUndoRedoInspectorHookCallback(_inspectorHook);_hookRegistered=false;_inspectorHook=default;}
        if(IsInstanceValid(_conversationInspector)){RemoveInspectorPlugin(_conversationInspector);_conversationInspector.Dispose();}_conversationInspector=null!;
        if(IsInstanceValid(_history)){_history!.VersionChanged-=HistoryChanged;_history.HistoryChanged-=HistoryChanged;}_history=null;
        if(IsInstanceValid(_inspector))_inspector!.PropertyEdited-=InspectorEdited;_inspector=null;
        if(IsInstanceValid(_panel)&&!_panel.IsQueuedForDeletion())_panel.QueueFree();_panel=null!;
    }
}

#endif
