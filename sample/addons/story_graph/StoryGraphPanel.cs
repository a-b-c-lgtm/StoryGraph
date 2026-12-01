using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
namespace StoryGraphKit.Editor;
[Tool]
public partial class StoryGraphPanel : Control,ISerializationListener
{
    [Export] public PackedScene BeatScene {get;set;}=null!;
    [Export] public PackedScene PortScene {get;set;}=null!;
    public StoryGraph? Graph {get;private set;}
    public bool Dirty {get;private set;}
    public StoryExecution? Execution=>_execution;
    public StoryCanvas Canvas=>_canvas;
    public Action<Resource>? Inspect;
    internal Action<StoryGraph,bool>? MarkEdited=null;
    internal Func<string, Error>? SaveSceneOwner;
    public Action? UndoEdit,RedoEdit;
#if TOOLS
    internal EditorUndoRedoManager? UndoHistory;
    internal StoryGraphUndoMenu? NativeUndoMenu;
#endif
    public float UiScale {get;set;}=1;
    readonly Dictionary<StoryGraph,string> _savedFingerprints=new();
    readonly Dictionary<StoryGraph,StoryGraphHistory> _histories=new();
    StoryGraphHistory History(StoryGraph graph){if(!_histories.TryGetValue(graph,out var history))_histories.Add(graph,history=new(graph));return history;}
    internal bool CanUndo=>Graph!=null&&History(Graph).CanUndo;
    internal bool CanRedo=>Graph!=null&&History(Graph).CanRedo;
    internal string UndoLabel=>Graph!=null?History(Graph).UndoLabel:"";
    internal string RedoLabel=>Graph!=null?History(Graph).RedoLabel:"";
    ConfirmationDialog _switchDialog=null!;Action? _pendingSwitch,_cancelSwitch;bool _savingCopy;
    internal StoryGraph[] DirtyGraphs=>_savedFingerprints.Where(pair=>GraphFingerprint.Of(pair.Key)!=pair.Value).Select(pair=>pair.Key).ToArray();
    Vector2? _insertPosition;PopupMenu _addContext=null!,_nodeContext=null!;
    readonly HashSet<StoryCall> _observedCalls=new();
    readonly Dictionary<string,GraphNode> _views=new();
    readonly Dictionary<string,bool> _initial=new();
    readonly Dictionary<string,CheckButton> _factInputs=new();
    StoryCanvas _canvas=null!;Label _status=null!,_speaker=null!,_title=null!,_previewGraph=null!;
    RichTextLabel _text=null!,_trace=null!;VBoxContainer _choices=null!,_facts=null!;Button _next=null!;TextureRect _portrait=null!;
    OptionButton _library=null!;FileDialog _openFile=null!,_saveFile=null!,_newFile=null!;Action<StoryGraph>? _created;string _newOutcome="done";bool _arranging;StoryExecution? _execution;StoryGraph? _dragBefore;string _selected="";bool _rebuilding,_inspectorQueued;
    const string Rows="Margin/Rows/";const string Preview=Rows+"Split/Preview/Scroll/Rows/";
    readonly StoryEditorSignals _signals=new();
    bool _workspaceReady;int _workspaceGeneration,_frameTicks;
    public int WorkspaceGeneration=>_workspaceGeneration;
    public bool WorkspaceReady=>_workspaceReady&&_menusReady&&_browserReady&&_menuEntries.Count==Enum.GetValues<MenuAction>().Length;
    void Bind(GodotObject owner,StringName signal,Callable callback)=>_signals.Connect(owner,signal,callback);
    public override void _Ready()=>InitializeWorkspace(false);
    void InitializeWorkspace(bool restoring){
        _workspaceReady=false;_menusReady=false;_browserReady=false;_signals.Clear();
        _menuEntries.Clear();_commandMenus.Clear();
        if(!restoring){
        EditorUiScale.Theme(this,UiScale);EditorUiScale.Controls(this,UiScale);
        }
        _canvas=GetNode<StoryCanvas>(Rows+"Split/Canvas");_status=GetNode<Label>(Rows+"Status");_title=GetNode<Label>(Rows+"MenuBar/Title");
        _previewGraph=GetNode<Label>(Preview+"GraphPath");_speaker=GetNode<Label>(Preview+"Speaker");_text=GetNode<RichTextLabel>(Preview+"Text");_trace=GetNode<RichTextLabel>(Preview+"TraceFold/Trace");
        _choices=GetNode<VBoxContainer>(Preview+"Choices");_facts=GetNode<VBoxContainer>(Preview+"FactsFold/Facts");_portrait=GetNode<TextureRect>(Preview+"Portrait");_next=GetNode<Button>(Preview+"Next");
        _openFile=GetNode<FileDialog>("OpenFile");_saveFile=GetNode<FileDialog>("SaveFile");_newFile=GetNode<FileDialog>("NewFile");
        _switchDialog=GetNode<ConfirmationDialog>("SwitchGraph");
        if(!_switchDialog.HasMeta("_story_buttons")){_switchDialog.AddButton("Save As…",false,"copy");_switchDialog.AddButton("Don't Save",false,"discard");_switchDialog.SetMeta("_story_buttons",true);}
        Bind(_switchDialog,AcceptDialog.SignalName.Confirmed,Callable.From(()=>ResolveSwitch("save")));Bind(_switchDialog,AcceptDialog.SignalName.CustomAction,Callable.From<StringName>(action=>ResolveSwitch(action.ToString())));Bind(_switchDialog,AcceptDialog.SignalName.Canceled,new Callable(this,nameof(CancelSwitch)));
        Bind(_saveFile,FileDialog.SignalName.Canceled,new Callable(this,nameof(CancelSwitch)));
        Bind(_newFile,FileDialog.SignalName.FileSelected,Callable.From<string>(path=>CreateGraphAt(path)));Bind(_newFile,FileDialog.SignalName.Canceled,Callable.From(()=>{_created=null;}));
        Bind(_openFile,FileDialog.SignalName.FileSelected,Callable.From<string>(path=>{if(ResourceLoader.Load(path) is StoryGraph graph)Open(graph);else Status("Choose a StoryGraph resource.");}));
        Bind(_saveFile,FileDialog.SignalName.FileSelected,Callable.From<string>(path=>{if(_savingCopy)SaveCopyTo(path);else SaveTo(path);}));
        UndoEdit=UndoCurrent;RedoEdit=RedoCurrent;
        InitializeMenus();InitializeBrowser(restoring);
        Bind(GetNode<Button>(Preview+"Controls/Play"),BaseButton.SignalName.Pressed,new Callable(this,nameof(Play)));Bind(GetNode<Button>(Preview+"Controls/Stop"),BaseButton.SignalName.Pressed,new Callable(this,nameof(StopPreview)));
        InitializeCheckpointControls();
        Bind(_next,BaseButton.SignalName.Pressed,Callable.From(()=>{_execution?.Advance();RefreshPreview();}));
        Bind(_canvas,GraphEdit.SignalName.ConnectionRequest,Callable.From<StringName,long,StringName,long>((from,port,to,_)=>Connect(from.ToString()[1..],(int)port,to.ToString()[1..])));
        Bind(_canvas,GraphEdit.SignalName.DisconnectionRequest,Callable.From<StringName,long,StringName,long>((from,port,to,_)=>Disconnect(from.ToString()[1..],(int)port,to.ToString()[1..])));
        Bind(_canvas,GraphEdit.SignalName.DeleteNodesRequest,Callable.From<Variant>(_=>DeleteSelected()));
        _addContext=GetNode<PopupMenu>("AddContext");_nodeContext=GetNode<PopupMenu>("NodeContext");
        foreach(var kind in Enum.GetValues<StoryBeat.BeatKind>())if(_addContext.GetItemIndex((int)kind)<0)_addContext.AddItem(kind==StoryBeat.BeatKind.Relay?"Reroute (Relay)":kind==StoryBeat.BeatKind.CallGraph?"Call graph":kind.ToString(),(int)kind);
        Bind(_addContext,PopupMenu.SignalName.IdPressed,Callable.From<long>(id=>{AddBeat((StoryBeat.BeatKind)id);_insertPosition=null;}));
        Bind(_addContext,Popup.SignalName.PopupHide,Callable.From(()=>new Callable(this,nameof(ClearInsertion)).CallDeferred(_workspaceGeneration)));
        if(_nodeContext.GetItemIndex(0)<0)_nodeContext.AddItem("Delete selected beat(s)",0);Bind(_nodeContext,PopupMenu.SignalName.IdPressed,Callable.From<long>(_=>DeleteSelected()));
        Bind(_canvas,GraphEdit.SignalName.PopupRequest,Callable.From<Vector2>(ShowContext));
        Bind(_canvas,GraphEdit.SignalName.BeginNodeMove,Callable.From(()=>{if(_arranging)return;if(Graph!=null)_dragBefore=GraphCopy.Of(Graph);}));
        Bind(_canvas,GraphEdit.SignalName.EndNodeMove,Callable.From(()=>{if(_arranging)return;if(Graph==null||_dragBefore==null)return;foreach(var beat in Graph.Beats)if(beat!=null&&_views.TryGetValue(beat.Id,out var view))beat.EditorPosition=view.PositionOffset/UiScale;Record("Move story beats",_dragBefore);_dragBefore=null;}));
        _workspaceReady=true;
    }
    void Status(string message){_status.Text=message;_status.TooltipText=message;}
    public void Open(StoryGraph graph){
        if(Graph==graph)return;
        RequestSwitch(()=>{if(!_sceneContext.Invocations.Any(i=>i.Graph==graph))_libraryMode=true;OpenResolved(graph);});
    }
    void RequestSwitch(Action next,Action? canceled=null){
        CaptureActiveChange();RefreshDirty();
        if(!Dirty){next();return;}
        if(_pendingSwitch!=null)return;
        _pendingSwitch=next;_cancelSwitch=canceled;UpdateLibrary();
        _switchDialog.DialogText="Save changes to “"+Graph!.Title+"” before switching conversations?";
        _switchDialog.PopupCentered();
    }
    void OpenResolved(StoryGraph graph){
        StopPreview();Graph=graph;History(graph);
        _savedFingerprints.TryAdd(graph,GraphFingerprint.Of(graph));Dirty=GraphFingerprint.Of(graph)!=_savedFingerprints[graph];
        _selected="";_initial.Clear();_previewInputs.Clear();_canvas.Zoom=.75f;_canvas.ScrollOffset=new(-20,-20);
        UpdateLibrary();Rebuild();Inspect?.Invoke(graph);
        Status("Select a beat to edit in the Inspector · drag ports to connect · Relay beats route wires");FrameStart();
    }
    void FinishSwitch(){var next=_pendingSwitch;_pendingSwitch=null;_cancelSwitch=null;_switchDialog.Hide();next?.Invoke();}
    void CancelSwitch(){var cancel=_cancelSwitch;_cancelSwitch=null;_pendingSwitch=null;_savingCopy=false;_switchDialog.Hide();UpdateLibrary();if(Graph!=null)Inspect?.Invoke(Graph);cancel?.Invoke();}
    internal void ResolveSwitch(string choice){
        if(_pendingSwitch==null)return;
        if(choice=="copy"){_switchDialog.Hide();ShowSaveFile(true);return;}
        if(choice=="discard"){
            RestoreGraphSnapshot(Graph!,History(Graph!).Discard());FinishSwitch();return;
        }
        if(choice=="save")Save();
    }
    void ShowSaveFile(bool copy){
        _savingCopy=copy;_saveFile.Title=copy?"Save a copy of this story graph":"Save story graph";
        _saveFile.CurrentDir=Graph?.ResourcePath.StartsWith("res://")==true?Graph.ResourcePath.GetBaseDir():"res://";
        _saveFile.CurrentFile=(Graph?.ResourcePath.GetFile().TrimSuffix(".tres")??"Conversation")+(copy?"-Copy.tres":".tres");
        _saveFile.PopupCenteredRatio(.7f);
    }
    public void FrameStart(){if(!WorkspaceReady||!IsInsideTree()||IsQueuedForDeletion())return;_frameTicks=3;SetProcess(true);}
    public override void _Process(double delta){
        if(!WorkspaceReady||_frameTicks<=0){SetProcess(false);return;}
        if(--_frameTicks>0)return;SetProcess(false);
        if(Graph==null)return;var entry=Graph.Beats.FirstOrDefault(b=>b?.Kind==StoryBeat.BeatKind.Entry);
        _canvas.ScrollOffset=(entry?.EditorPosition??Vector2.Zero)*_canvas.Zoom*UiScale-new Vector2(36,180)*UiScale;
    }
    void ClearInsertion(int generation){if(generation==_workspaceGeneration&&WorkspaceReady)_insertPosition=null;}
    void ShowSaveCopy(int generation){if(generation==_workspaceGeneration&&WorkspaceReady)ShowSaveFile(true);}
    public bool RequestNew(Action<StoryGraph>? created=null,string outcome="done"){
        RefreshDirty();if(Dirty){RequestSwitch(()=>RequestNew(created,outcome));return true;}
        _created=created;_newOutcome=outcome;_newFile.CurrentDir=Graph?.ResourcePath.StartsWith("res://")==true?Graph.ResourcePath.GetBaseDir():"res://";
        _newFile.CurrentFile="NewConversation.Graph.tres";_newFile.PopupCenteredRatio(.7f);return true;
    }
    public StoryGraph? CreateGraphAt(string path){
        if(Dirty){Status("Save the current conversation first.");return null;}
        if(FileAccess.FileExists(path)){Status("That file already exists. Choose a new name, or use Open.");return null;}
        var graph=new StoryGraph{Title=path.GetFile().TrimSuffix(".tres").TrimSuffix(".Graph"),Catalog=StoryHostIntegration.Current.DefaultCatalog()};
        var entry=new StoryBeat{Kind=StoryBeat.BeatKind.Entry,Heading="Start",EditorPosition=new(64,100)};
        var finish=new StoryBeat{Kind=StoryBeat.BeatKind.Finish,Heading="Finish",Outcome=_newOutcome,EditorPosition=new(500,100)};
        graph.Beats=new(){entry,finish};graph.Links=new(){new(){From=entry.Id,To=finish.Id}};
        var error=ResourceSaver.Save(graph,path);if(error!=Error.Ok){Status("Could not create graph: "+error);return null;}
        graph.TakeOverPath(path);if(path.StartsWith("res://",StringComparison.Ordinal))InvalidateLibrary();var callback=_created;_created=null;Open(graph);callback?.Invoke(graph);
        Status("Created "+path+" · Add dialogue/actions with the Add menu, declare Cast/Fact Access in the Inspector, then connect the ports.");return graph;
    }
    public void Arrange(){
        if(Graph==null)return;var before=GraphCopy.Of(Graph);_arranging=true;
        try{
            foreach(var view in _views.Values)view.Selected=false;
            // The native arranger expects a DAG. Hide DFS feedback wires during
            // arrangement only; every authored connection is restored afterwards.
            var visited=new HashSet<string>();var active=new HashSet<string>();var feedback=new HashSet<StoryLink>();
            var outgoing=Graph.Links.Where(l=>l!=null&&_views.ContainsKey(l.From)&&_views.ContainsKey(l.To)&&Graph.OutputPort(l)>=0).GroupBy(l=>l.From).ToDictionary(g=>g.Key,g=>g.OrderBy(Graph.OutputPort).ToArray());
            void Visit(string id){if(!visited.Add(id))return;active.Add(id);if(outgoing.TryGetValue(id,out var edges))foreach(var edge in edges){if(active.Contains(edge.To))feedback.Add(edge);else Visit(edge.To);}active.Remove(id);}
            foreach(var entry in Graph.Beats.Where(b=>b!=null).OrderBy(b=>b.Kind==StoryBeat.BeatKind.Entry?0:1))Visit(entry.Id);
            foreach(var link in feedback)_canvas.DisconnectNode("b"+link.From,Graph.OutputPort(link),"b"+link.To,0);
            _canvas.ArrangeNodes();foreach(var beat in Graph.Beats)if(beat!=null&&_views.TryGetValue(beat.Id,out var view))beat.EditorPosition=view.PositionOffset/UiScale;
        }
        finally{_arranging=false;Reconnect();}
        Record("Arrange story graph",before);FrameAll();
    }
    public void FrameAll(){
        if(Graph==null||_views.Count==0)return;
        var first=_views.Values.First();var bounds=new Rect2(first.PositionOffset,first.Size);foreach(var view in _views.Values)bounds=bounds.Merge(new Rect2(view.PositionOffset,view.Size));
        float zoom=Mathf.Clamp(Mathf.Min((_canvas.Size.X-60*UiScale)/Mathf.Max(1,bounds.Size.X),(_canvas.Size.Y-90*UiScale)/Mathf.Max(1,bounds.Size.Y)),_canvas.ZoomMin,1);
        _canvas.Zoom=zoom;_canvas.ScrollOffset=bounds.GetCenter()*zoom-_canvas.Size/2;
    }
    public void Save()
    {
        if (Graph is not {} graph) return;
        if (graph.ResourcePath.Length == 0)
        {
            _switchDialog.Hide();
            ShowSaveFile(false);
            return;
        }
        if (StoryGraphAssets.SceneOwner(graph) is {} scene)
        {
            if (SaveSceneOwner?.Invoke(scene) != Error.Ok)
            {
                Status("Open the owning scene to save this graph: " + scene);
                return;
            }
            if (GraphFingerprint.Of(graph) != _savedFingerprints[graph])
            {
                Status("Could not confirm that the graph was saved to " + scene);
                return;
            }
            Status("Saved " + scene);
            FinishSwitch();
            return;
        }
        SaveTo(graph.ResourcePath);
    }
    public void SaveTo(string path)
    {
        if (Graph == null) return;
        bool newProjectPath = path.StartsWith("res://", StringComparison.Ordinal) && Graph.ResourcePath != path;
        CaptureActiveChange();
        var result = SaveResource(Graph, path);
        if (result != Error.Ok) { Status("Save failed: " + result); return; }

        if (path == StoryGraphAssets.OwnerPath(path)) Graph.TakeOverPath(path);
        // The current graph is already overlaid onto the Library. Only a new
        // project path changes membership immediately. File-system refresh
        // still discovers changed embedded resources and external edits.
        if (newProjectPath) InvalidateLibrary();
        UpdateLibrary();
        MarkSaved(Graph);
        RefreshDirty();
        Status("Saved " + path);
        FinishSwitch();
    }
    internal bool SaveCopyTo(string path){
        if(Graph==null)return false;
        // Save As is a copy, never a path takeover of a graph referenced by a scene.
        if(path==Graph.ResourcePath||FileAccess.FileExists(path)){Status("Choose a new filename for the copy; the original must stay unchanged.");new Callable(this,nameof(ShowSaveCopy)).CallDeferred(_workspaceGeneration);return false;}
        var original=Graph;var copy=GraphCopy.Of(original);var result=ResourceSaver.Save(copy,path);
        if(result!=Error.Ok){Status("Copy failed: "+result);new Callable(this,nameof(ShowSaveCopy)).CallDeferred(_workspaceGeneration);return false;}
        copy.TakeOverPath(path);if(path.StartsWith("res://",StringComparison.Ordinal))InvalidateLibrary();CaptureActiveChange();
        _histories[copy]=History(original).ForkSaved();_savedFingerprints[copy]=GraphFingerprint.Of(copy);
        RestoreGraphSnapshot(original,History(original).Discard());
        if(_pendingSwitch!=null)FinishSwitch();else OpenResolved(copy);
        Status("Saved copy: "+path);return true;
    }
    public void CaptureDocumentChange(StoryGraph graph){History(graph).Capture("Inspector edit",graph);}
    void CaptureActiveChange(){if(Graph!=null)CaptureDocumentChange(Graph);}
    public void NativeInspectorDo(StoryGraph graph){
#if TOOLS
        if(UndoHistory?.IsCommittingAction()==true){CaptureDocumentChange(graph);InspectorChanged();return;}
#endif
        RestoreDocumentFromHistory(graph);
    }
    // Native Inspector property changes remain in Godot's shared resource
    // history. Replaying that history must not bypass the document's own cursor.
    public void RestoreDocumentFromHistory(StoryGraph graph)=>RestoreGraphSnapshot(graph,History(graph).Current);
    public bool UsesDocumentUndo(){
        if(!IsVisibleInTree())return false;
#if TOOLS
        var inspector=EditorInterface.Singleton.GetInspector();var focus=GetViewport().GuiGetFocusOwner();
        // Shared definition assets keep their normal native Inspector history.
        if(focus!=null&&(focus==inspector||inspector.IsAncestorOf(focus))&&inspector.GetEditedObject() is Resource resource&&!OwnsResource(resource))return false;
#endif
        return true;
    }
    public void UndoDocument()=>UndoEdit?.Invoke();
    public void RedoDocument()=>RedoEdit?.Invoke();
    public bool HasDocumentUndo()=>CanUndo;
    public bool HasDocumentRedo()=>CanRedo;
    public string DocumentUndoLabel()=>UndoLabel;
    public string DocumentRedoLabel()=>RedoLabel;
    void UndoCurrent(){
        if(Graph==null)return;CaptureActiveChange();
        if(History(Graph).Undo() is {} snapshot)RestoreGraphSnapshot(Graph,snapshot);
    }
    void RedoCurrent(){
        if(Graph==null)return;CaptureActiveChange();
        if(History(Graph).Redo() is {} snapshot)RestoreGraphSnapshot(Graph,snapshot);
    }
    internal bool OwnsResource(GodotObject target){
        var seen=new HashSet<ulong>();
        bool Visit(Variant value){
            if(value.VariantType==Variant.Type.Object&&value.AsGodotObject() is Resource r){
                if(r is StoryGraph&&r!=Graph)return false;
                if(r!=Graph&&r.ResourcePath.Length>0&&!r.ResourcePath.Contains("::"))return false;
                if(r==target)return true;
                if(!seen.Add(r.GetInstanceId()))return false;
                foreach (string name in StoryNativeValues.StoredNames(r))
                {
                    using var property = r.Get(name);
                    if (Visit(property)) return true;
                }
            }
            else if (value.VariantType == Variant.Type.Array)
                foreach (var entry in StoryNativeValues.Items(value)) if (Visit(entry)) return true;
            return false;
        }
        if (Graph == null) return false;
        using var root = Variant.From(Graph);
        return Visit(root);
    }
    public void RestoreSnapshot(StoryGraph snapshot){
        if(Graph!=null)RestoreGraphSnapshot(Graph,snapshot);
    }
    // History entries retain their original document, even after another graph opens.
    public void RestoreGraphSnapshot(StoryGraph target,StoryGraph snapshot){
        var copy=GraphCopy.Of(snapshot);
        target.ResourceName=copy.ResourceName;target.ResourceLocalToScene=copy.ResourceLocalToScene;target.Title=copy.Title;target.Description=copy.Description;target.Catalog=copy.Catalog;target.Inputs=copy.Inputs;target.FactAccess=copy.FactAccess;target.Cast=copy.Cast;target.Beats=copy.Beats;target.Links=copy.Links;
        RefreshEditedDocument(target);
    }
    void RefreshEditedDocument(StoryGraph target)
    {
        target.EmitChanged();RefreshDirty();if(target!=Graph)return;
        InvalidatePreview();Rebuild();
        if(_selected.Length>0&&Graph.Beats.FirstOrDefault(b=>b?.Id==_selected) is {} selected)Inspect?.Invoke(selected);
    }
    void Record(string label, StoryGraph before)
    {
        if (Graph is not {} graph) return;
        var history = History(graph);
        history.Capture("Inspector edit", before);
        history.Capture(label, graph);
        RefreshEditedDocument(graph);
    }
    void Change(string label,Action change){if(Graph==null)return;var before=GraphCopy.Of(Graph);change();Record(label,before);}
    public void InspectorChanged(){
        if(Graph==null||_inspectorQueued)return;_inspectorQueued=true;
        new Callable(this,nameof(FinishInspectorChange)).CallDeferred(_workspaceGeneration);
    }
    void FinishInspectorChange(int generation){
        if(generation!=_workspaceGeneration||!WorkspaceReady||!IsInsideTree())return;
        _inspectorQueued=false;CaptureActiveChange();InvalidatePreview();RefreshDirty();Rebuild();
    }
    public void RefreshDirty(){
        foreach(var pair in _savedFingerprints)MarkEdited?.Invoke(pair.Key,GraphFingerprint.Of(pair.Key)!=pair.Value);
        Dirty=Graph!=null&&GraphFingerprint.Of(Graph)!=_savedFingerprints[Graph];UpdateTitle();UpdateBrowserEnabled();
    }
    static Error SaveResource(StoryGraph graph, string path)
    {
        string ownerPath = StoryGraphAssets.OwnerPath(path);
        if (ownerPath == path) return ResourceSaver.Save(graph, path);
        if (StoryGraphAssets.SceneOwner(graph) != null) return Error.Unavailable;
        // A subresource path identifies a graph inside its saved resource.
        // Save the container only when it still owns this particular instance.
        if (StoryGraphAssets.Open(path) != graph || ResourceLoader.Load(ownerPath) is not {} owner)
            return Error.DoesNotExist;
        return ResourceSaver.Save(owner, ownerPath);
    }

    void MarkSaved(StoryGraph graph)
    {
        _savedFingerprints[graph] = GraphFingerprint.Of(graph);
        CaptureDocumentChange(graph);
        History(graph).MarkSaved();
    }

    internal void SaveAllDirty()
    {
        foreach (var graph in DirtyGraphs)
        {
            string path = graph.ResourcePath;
            if (path.Length == 0 || StoryGraphAssets.SceneOwner(graph) != null) continue;
            var result = SaveResource(graph, path);
            if (result == Error.Ok) MarkSaved(graph);
            else GD.PushError("Could not save story graph: " + path + " (" + result + ")");
        }
        RefreshDirty();
    }

    internal bool ConfirmSceneSaved(string path)
    {
        var dirty = DirtyGraphs.Where(graph => StoryGraphAssets.SceneOwner(graph) == path).ToArray();
        if (dirty.Length == 0) return true;
        if (ResourceLoader.Load<PackedScene>(path, cacheMode: ResourceLoader.CacheMode.IgnoreDeep) is not {} saved)
            return false;
        var byPath = dirty.ToLookup(graph => graph.ResourcePath, StringComparer.Ordinal);
        var remaining = new HashSet<StoryGraph>(dirty);
        StoryGraphAssets.Walk(saved, path, graph =>
        {
            foreach (var edited in byPath[graph.ResourcePath])
            {
                if (GraphFingerprint.Of(graph) != GraphFingerprint.Of(edited)) continue;
                MarkSaved(edited);
                remaining.Remove(edited);
            }
            return remaining.Count == 0;
        });
        RefreshDirty();
        return remaining.Count == 0;
    }

    internal void DiscardSceneChanges(string path)
    {
        foreach (var graph in DirtyGraphs.Where(graph => StoryGraphAssets.SceneOwner(graph) == path))
            RestoreGraphSnapshot(graph, History(graph).Discard());
    }
    public void ShowContext(Vector2 localPosition){
        var view=_views.Values.Reverse().FirstOrDefault(v=>v.GetGlobalRect().HasPoint(_canvas.GetGlobalTransformWithCanvas()*localPosition));
        if(view!=null){if(!view.Selected){foreach(var other in _views.Values)other.Selected=false;view.Selected=true;}_nodeContext.Position=(Vector2I)(_canvas.GetScreenTransform()*localPosition);_nodeContext.Popup();}
        else {_insertPosition=(_canvas.ScrollOffset+localPosition)/(_canvas.Zoom*UiScale);_addContext.Position=(Vector2I)(_canvas.GetScreenTransform()*localPosition);_addContext.Popup();}
    }
    void InvalidatePreview(){_previewGraph.Hide();if(_execution!=null){_execution.Stop();_trace.Text=string.Join("\n",_execution.Trace);_execution=null;}_next.Disabled=true;Clear(_choices);_speaker.Text="Content changed";_text.Text="Press Play to rehearse the current graph.";_portrait.Hide();}
    void UpdateTitle(){_title.Text=(Graph?.Title??"Story Graph")+(Dirty?" *":"");_title.TooltipText=Graph?.ResourcePath.Length>0?Graph.ResourcePath:"New graph · File → Save as copy…";}
    static Color Accent(StoryBeat.BeatKind kind)=>kind switch{StoryBeat.BeatKind.Dialogue=>new(.4f,.69f,.98f),StoryBeat.BeatKind.Choice=>new(.77f,.57f,.98f),StoryBeat.BeatKind.Condition=>new(.97f,.75f,.36f),StoryBeat.BeatKind.Actions=>new(.35f,.82f,.73f),StoryBeat.BeatKind.Finish=>new(.54f,.83f,.5f),StoryBeat.BeatKind.CallGraph=>new(.78f,.64f,.98f),_=>new(.6f,.67f,.78f)};
    static void Clear(Node parent)
    {
        for (int i = parent.GetChildCount() - 1; i >= 0; i--)
        {
            var child = parent.GetChild(i);
            parent.RemoveChild(child);
            child.QueueFree();
        }
    }
    void ObserveCommands(){
        foreach(var call in _observedCalls)_signals.Disconnect(call,Resource.SignalName.Changed,new Callable(this,nameof(InspectorChanged)));_observedCalls.Clear();
        void Observe(StoryCall? call){if(call!=null&&_observedCalls.Add(call))Bind(call,Resource.SignalName.Changed,new Callable(this,nameof(InspectorChanged)));}
        var seen=new HashSet<StoryPredicate>();void Condition(StoryPredicate? predicate){if(predicate==null||!seen.Add(predicate))return;Observe(predicate.Call);foreach(var child in predicate.Children)Condition(child);}
        foreach(var beat in Graph!.Beats){if(beat==null)continue;foreach(var action in beat.Actions)Observe(action?.Call);foreach(var token in beat.TextTokens)Observe(token?.Call);Condition(beat.Predicate);}
    }
    public override void _ExitTree(){_workspaceReady=false;++_workspaceGeneration;_frameTicks=0;SetProcess(false);_signals.Clear();_observedCalls.Clear();}
    void Rebuild(){
        if(Graph==null)return;ObserveCommands();_rebuilding=true;UpdateTitle();_canvas.ClearConnections();
        foreach(var view in _views.Values){_canvas.RemoveChild(view);view.QueueFree();}_views.Clear();
        foreach(var beat in Graph.Beats){
            if(beat==null||_views.ContainsKey(beat.Id))continue;
            var view=BeatScene.Instantiate<GraphNode>();EditorUiScale.Controls(view,UiScale);view.Name="b"+beat.Id;view.Title=beat.Heading;view.PositionOffset=beat.EditorPosition*UiScale;
            var accent=Accent(beat.Kind);view.GetNode<Label>("Body/Kind").Text=beat.Kind==StoryBeat.BeatKind.Relay?"REROUTE":beat.Kind==StoryBeat.BeatKind.CallGraph?"CALL GRAPH":beat.Kind.ToString().ToUpperInvariant();view.GetNode<Label>("Body/Kind").AddThemeColorOverride("font_color",accent);
            var portrait=view.GetNode<TextureRect>("Body/Speaker/Portrait");portrait.Texture=beat.Character?.Portrait;portrait.Visible=portrait.Texture!=null;
            view.GetNode<Control>("Body/Speaker").Visible=beat.Kind==StoryBeat.BeatKind.Dialogue;view.GetNode<Label>("Body/Speaker/Name").Text=beat.Character?.DisplayName??"Assign character";
            var summary=view.GetNode<Label>("Body/Summary");summary.MaxLinesVisible=7;summary.Text=beat.Kind switch{
                StoryBeat.BeatKind.Dialogue=>beat.Text,
                StoryBeat.BeatKind.Actions=>string.Join("\n",beat.Actions.Select(a=>a?.Describe()??"Missing action")),
                StoryBeat.BeatKind.Condition=>beat.Predicate!=null?beat.Predicate.Describe():$"{beat.Condition?.Title??"Assign fact"} = {beat.Expected}",
                StoryBeat.BeatKind.Finish=>"Outcome: "+beat.Outcome,
                StoryBeat.BeatKind.CallGraph=>beat.CalledGraph==null?"Assign a Called Graph resource in the Inspector.":beat.CalledGraph.Title+"\nWaits for its Finish outcome; shares execution/context and commits completed segments.",
                StoryBeat.BeatKind.Entry=>"Start this story",
                StoryBeat.BeatKind.Choice=>"Choose a response",
                _=>"Connection routing point"
            };
            var openGraph=view.GetNode<Button>("Body/OpenGraph");openGraph.Visible=beat.Kind==StoryBeat.BeatKind.CallGraph&&beat.CalledGraph!=null;
            Bind(openGraph,BaseButton.SignalName.Pressed,Callable.From(()=>OpenCalledGraph(beat)));
            _canvas.AddChild(view);_views[beat.Id]=view;
            // Keep linear input/output ports on the same row. Putting NEXT
            // beneath the body makes the native arranger drift diagonally at every beat.
            view.SetSlot(0,beat.Kind!=StoryBeat.BeatKind.Entry,0,accent,beat.OutputCount==1&&beat.Kind!=StoryBeat.BeatKind.CallGraph,0,accent);
            for(int port=0;(beat.OutputCount>1||beat.Kind==StoryBeat.BeatKind.CallGraph)&&port<beat.OutputCount;port++){var row=PortScene.Instantiate<Label>();EditorUiScale.Controls(row,UiScale);row.Text=beat.OutputLabel(port);view.AddChild(row);view.SetSlot(port+1,false,0,accent,true,0,accent);}
            Bind(view,GraphNode.SignalName.NodeSelected,Callable.From(()=>{if(_rebuilding)return;_selected=beat.Id;Inspect?.Invoke(beat);Status(beat.Kind+" · "+beat.Heading+" · edit resource fields in the Inspector");}));
            view.Selected=beat.Id==_selected;
        }
        Reconnect();BuildFacts();_rebuilding=false;
    }
    void Reconnect(){
        _canvas.ClearConnections();if(Graph==null)return;
        var beats=new Dictionary<string,StoryBeat>();foreach(var beat in Graph.Beats)if(beat!=null)beats.TryAdd(beat.Id,beat);
        foreach(var link in Graph.Links){
            if(link==null||!_views.TryGetValue(link.From,out var from)||!_views.TryGetValue(link.To,out var to)||!beats.TryGetValue(link.From,out var source)||!beats.TryGetValue(link.To,out var target))continue;
            int port=Graph.OutputPort(link);
            if(port<0||port>=source.OutputCount||target.Kind==StoryBeat.BeatKind.Entry)continue;
            // Native port counts depend on visible control layout and are zero
            // while the editor restores a hidden workspace. Validate against
            // authored slots, then retain wires through that temporary state.
            _canvas.ConnectNode(from.Name,port,to.Name,0,keepAlive:true);
        }
    }
    public void Connect(string from,int port,string to){
        if(Graph==null||from==to||!_views.ContainsKey(from)||!_views.ContainsKey(to))return;
        if(Graph.Beats.First(b=>b?.Id==to).Kind==StoryBeat.BeatKind.Entry){Status("Entry beats cannot have incoming connections.");return;}
        Change("Connect story beats",()=>{var source=Graph.Beats.First(b=>b?.Id==from);for(int i=Graph.Links.Count-1;i>=0;i--)if(Graph.Links[i] is {} link&&link.From==from&&(Graph.OutputPort(link)==port||source.Kind==StoryBeat.BeatKind.CallGraph&&Graph.OutputPort(link)<0))Graph.Links.RemoveAt(i);Graph.Links.Add(new(){From=from,Port=port,ResponseId=source.Kind==StoryBeat.BeatKind.Choice?source.Choices[port].Id:source.Kind==StoryBeat.BeatKind.CallGraph&&source.CalledGraph!=null?source.ReturnOutcomes[port]:"",To=to});});
    }
    public void Disconnect(string from,int port,string to)=>Change("Disconnect story beats",()=>{for(int i=Graph!.Links.Count-1;i>=0;i--)if(Graph.Links[i] is {} link&&link.From==from&&Graph.OutputPort(link)==port&&link.To==to)Graph.Links.RemoveAt(i);});
    public void AddBeat(StoryBeat.BeatKind kind){
        if(Graph==null)return;Change("Add "+kind,()=>{
            var beat=new StoryBeat{Kind=kind,Heading=kind==StoryBeat.BeatKind.Relay?"Reroute":kind==StoryBeat.BeatKind.CallGraph?"Call graph":kind.ToString(),EditorPosition=_insertPosition??(_canvas.ScrollOffset+new Vector2(160,140)*UiScale)/(_canvas.Zoom*UiScale),Character=Graph.Cast.FirstOrDefault(),Text="Write dialogue here.",Condition=Graph.FactAccess.FirstOrDefault()?.Fact};
            if(kind==StoryBeat.BeatKind.Choice){beat.Choices.Add(new(){Text="Yes"});beat.Choices.Add(new(){Text="No"});}
            if(kind==StoryBeat.BeatKind.Actions)beat.Actions.Add(new(){Fact=Graph.FactAccess.FirstOrDefault(b=>b?.Access==FactBinding.Permission.ReadWrite)?.Fact});
            Graph.Beats.Add(beat);_selected=beat.Id;
        });
    }
    void DeleteSelected(){if(Graph==null)return;var ids=_views.Where(p=>p.Value.Selected).Select(p=>p.Key).ToHashSet();if(ids.Count==0)return;Change("Delete story beats",()=>{for(int i=Graph.Beats.Count-1;i>=0;i--)if(Graph.Beats[i] is {} beat&&ids.Contains(beat.Id))Graph.Beats.RemoveAt(i);for(int i=Graph.Links.Count-1;i>=0;i--)if(Graph.Links[i] is {} link&&(ids.Contains(link.From)||ids.Contains(link.To)))Graph.Links.RemoveAt(i);_selected="";});}
    bool ValidateGraph(){if(Graph==null)return false;var errors=GraphValidator.Errors(Graph);errors.AddRange(CurrentSceneErrors());errors=errors.Distinct().ToList();if(errors.Count==0){var warnings=GraphValidator.Warnings(Graph);_status.TooltipText=string.Join("\n",warnings);Status("Valid · "+Graph.Beats.Count+" beats · "+Graph.FactAccess.Count+" fact bindings"+(warnings.Count>0?" · "+warnings.Count+" portrait warning(s)":""));return true;}_speaker.Text="Validation errors";_text.Text=string.Join("\n",errors);Status(errors.Count+" error(s). Play is blocked until these are fixed.");return false;}
    void BuildFacts(){
        Clear(_facts);_factInputs.Clear();if(Graph==null)return;
        BuildInputControls();
        foreach(var binding in StoryGraphCalls.Facts(Graph)){if(binding?.Fact==null)continue;var fact=binding.Fact;var input=new CheckButton{Text=fact.Title+" · "+(binding.Access==FactBinding.Permission.ReadWrite?"R/W":"READ"),TooltipText=fact.Description};
            input.SetPressedNoSignal(_execution?.Values.GetValueOrDefault(fact.Id)??_initial.GetValueOrDefault(fact.Id,fact.DefaultValue));input.Disabled=_execution!=null;
            Bind(input,BaseButton.SignalName.Toggled,Callable.From<bool>(value=>_initial[fact.Id]=value));_facts.AddChild(input);_factInputs[fact.Id]=input;
        }
    }
    public void Play(){
        if(Graph==null)return;StopPreview();_rehearsalId=Guid.NewGuid().ToString("N");if(!ValidateGraph())return;
        try{_execution=new StoryExecution(Graph,StoryHostIntegration.Current.CreateRehearsalEffects(),pauseAtConditions:true,inputs:PreviewArguments());foreach(var binding in StoryGraphCalls.Facts(Graph))if(_initial.TryGetValue(binding.Fact.Id,out var value))_execution.Seed(binding.Fact,value);_execution.Start();RefreshPreview();}
        catch(Exception error){_speaker.Text="Cannot start";_text.Text=error.Message;}
    }
    public void StopPreview(){_previewGraph.Hide();if(_execution!=null){_execution.Stop();_trace.Text=string.Join("\n",_execution.Trace);_execution=null;}_next.Disabled=true;Clear(_choices);BuildFacts();_speaker.Text="Ready";_text.Text="Play to simulate the graph. Choose condition branches and responses; scene effects never execute.";_portrait.Hide();foreach(var view in _views.Values)view.Modulate=Colors.White;}
    public void RefreshPreview(){
        if(_execution==null)return;_previewGraph.Text=_execution.GraphPath;_previewGraph.Visible=_execution.CallDepth>0;Clear(_choices);var beat=_execution.Current;_portrait.Texture=beat.Character?.Portrait;_portrait.Visible=_portrait.Texture!=null&&_execution.State==StoryExecution.ExecutionState.Dialogue;
        _speaker.Text=_execution.State switch{StoryExecution.ExecutionState.Dialogue=>beat.Character!.DisplayName,StoryExecution.ExecutionState.ExternalWait=>"External action · paused",StoryExecution.ExecutionState.Choice=>"Your response",StoryExecution.ExecutionState.Condition=>"Choose condition result",StoryExecution.ExecutionState.Finished=>"Finished · "+_execution.Outcome,StoryExecution.ExecutionState.Faulted=>"Execution error",_=>"Stopped"};
        _text.Text=_execution.State switch{StoryExecution.ExecutionState.Dialogue=>_execution.RenderText(),StoryExecution.ExecutionState.ExternalWait=>"Simulated operation "+_rehearsalId+":"+_execution.OperationSequence+"\nWould call:\n"+_execution.PendingAction!.Describe()+"\n\nWaiting for completion. No game-world effect is performed.",StoryExecution.ExecutionState.Choice=>"Choose a response to follow its branch. All responses are available during rehearsal.",StoryExecution.ExecutionState.Condition=>_execution.ConditionText+"\n\nChoose which branch to rehearse. This does not change the authored condition or persistent facts.",StoryExecution.ExecutionState.Faulted=>_execution.Error,_=>"Sandbox values only. Your saved state has not changed."};
        if(_execution.State==StoryExecution.ExecutionState.Choice)for(int i=0;i<beat.Choices.Count;i++){int index=i;var button=new Button{Text=beat.Choices[i].Text,Disabled=!_execution.ChoiceAllowed(i),AutowrapMode=TextServer.AutowrapMode.WordSmart};Bind(button,BaseButton.SignalName.Pressed,Callable.From(()=>{_execution?.Advance(index);RefreshPreview();}));_choices.AddChild(button);}
        if(_execution.State==StoryExecution.ExecutionState.Condition)foreach(bool result in new[]{true,false}){
            var button=new Button{Text=result?"TRUE →":"FALSE →"};Bind(button,BaseButton.SignalName.Pressed,Callable.From(()=>{_execution?.ChooseCondition(result);RefreshPreview();}));_choices.AddChild(button);
        }
        _next.Disabled=_execution.State!=StoryExecution.ExecutionState.Dialogue&&_execution.State!=StoryExecution.ExecutionState.ExternalWait;
        _next.Text=_execution.State==StoryExecution.ExecutionState.ExternalWait?"Simulate completion →":"Continue →";
        _trace.Text=string.Join("\n",_execution.Trace);BuildFacts();
        foreach(var pair in _views)pair.Value.Modulate=pair.Key==_execution.VisibleBeatId?Colors.White:new Color(.65f,.7f,.8f);
        if(_views.TryGetValue(_execution.VisibleBeatId,out var active))_canvas.ScrollOffset=active.PositionOffset*_canvas.Zoom-(_canvas.Size-active.Size*_canvas.Zoom)/2;
        Status("Preview · "+_execution.GraphPath+" / "+beat.Heading+" · "+_execution.State+" · 512-entry bounded trace");
    }
    public override void _Input(InputEvent input){
        if(!UsesDocumentUndo()||input is not InputEventKey {Pressed:true,Echo:false} key||(!key.CtrlPressed&&!key.MetaPressed))return;
        // Text fields keep native text-edit undo. Graph canvas/Inspector shortcuts
        // otherwise stop here, before the editor's shared global-resource history.
        if(GetViewport().GuiGetFocusOwner() is LineEdit or TextEdit)return;
        if(key.Keycode==Key.Z){if(key.ShiftPressed)RedoEdit?.Invoke();else UndoEdit?.Invoke();GetViewport().SetInputAsHandled();}
        else if(key.Keycode==Key.Y){RedoEdit?.Invoke();GetViewport().SetInputAsHandled();}
    }
    public override void _ShortcutInput(InputEvent input){if(!VisibleInTree()||input is not InputEventKey{Pressed:true} key||(!key.CtrlPressed&&!key.MetaPressed))return;if(key.Keycode==Key.S){Save();GetViewport().SetInputAsHandled();}}
    bool VisibleInTree()=>IsVisibleInTree();
}
