using Godot;
using StoryGraphKit.Diagnostics;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Linq;
namespace StoryGraphKit;
/// <summary>Reusable conversation host. Scene adapters supply game policy; this node owns execution and dialogue lifecycle.</summary>
[Tool,GlobalClass]
public partial class StorySession : Node,IStoryDialogueController
{
    /// <summary>
    /// Optional custom game adapter. Leave empty to use the built-in adapter, or the adapter supplied by a
    /// StorySession subclass. The adapter connects state and lifecycle services; it does not
    /// execute the graph.
    /// </summary>
    [ExportGroup("Integration")]
    [Export] public StoryHostAdapter? Adapter {get;set;}
    /// <summary>
    /// Committed facts and completed event IDs used by the built-in adapter. Share this Resource across
    /// scenes to retain progress. A private state is created when needed if none is assigned. Custom
    /// adapters may use their own save store and ignore this property.
    /// </summary>
    [Export] public StoryState? PersistentState {get;set;}
    /// <summary>Runtime state for the built-in adapter. Created lazily; custom game adapters need not allocate it.</summary>
    public StoryState State=>PersistentState??=new();
    /// <summary>
    /// Optional root of the scene area this session operates on. For example, two independently scripted
    /// areas in one level can each assign their own subtree as Scope for local binding validation and
    /// actor/interaction lookup. Leave empty for the scene/parent default chosen by the host integration.
    /// This supplies context to validation and adapters; it is not a sandbox for arbitrary C# commands.
    /// </summary>
    [Export] public Node? Scope {get;set;}
    /// <summary>
    /// Optional mapping from reusable resource identities to actual nodes in this scene. For example,
    /// a graph references a Beacon resource and each scene binds that identity to its own light node;
    /// a command provider uses Bindings.Resolve to find it without hardcoding node names.
    /// Leave empty when providers use direct exported node references or an adapter's own binding system.
    /// Bindings identifies scene targets; CommandProviders identifies objects implementing callable methods.
    /// </summary>
    [Export] public StoryBindings? Bindings {get;set;}
    /// <summary>
    /// Optional custom state transaction participant used by the built-in adapter. For example, a service
    /// can snapshot currency in Begin, retain a reward in Commit, and restore it in Rollback if that individual operation fails. Completed operation segments survive later cancellation
    /// or failure. The service implements that bookkeeping; StoryGraph cannot undo arbitrary effects.
    /// Leave empty if no extra transactional state is needed, or a custom adapter already handles it.
    /// Custom adapters that override ExecuteOperation must explicitly invoke Services if they want it used.
    /// Assigning this field does not register the service as a command provider; list it in CommandProviders
    /// as well if it exposes StoryCallable methods.
    /// </summary>
    [Export] public StoryServices? Services {get;set;}
    /// <summary>
    /// Additional scene command providers, listed as NodePaths relative to this host. There are no routing
    /// keys: instance commands require exactly one bound provider compatible with their declaring type.
    /// Only StoryCallable methods are exposed. Adapters may add providers, so an empty list is valid.
    /// </summary>
    [Export] public Godot.Collections.Array<NodePath> CommandProviders {get;set;}=new();
    /// <summary>
    /// Optional existing StoryDialogueView in the scene. Use this OR ConversationScene. When
    /// ConversationScene is assigned, its instantiated view takes precedence. Leave empty when the host or
    /// adapter supplies a conversation scene; no view is also valid for a headless host.
    /// </summary>
    [ExportGroup("Dialogue presentation")]
    [Export] public StoryDialogueView? View {get;set;}
    /// <summary>
    /// Optional PackedScene whose root is StoryDialogueView. Its controls and theme define the dialogue
    /// layout. The host instantiates it when needed and binds content/input automatically. Overrides View;
    /// a game adapter may supply a default scene.
    /// </summary>
    [Export] public PackedScene? ConversationScene {get;set;}
    /// <summary>
    /// Optional parent for an instantiated ConversationScene. Leave empty to reuse the current view's
    /// parent, or the host node. Use this to place dialogue in another authored
    /// CanvasLayer or screen.
    /// </summary>
    [Export] public Node? ConversationParent {get;set;}
    /// <summary>
    /// Optional shared runtime name/portrait overrides. Leave empty for a private context created on first
    /// use. Character resources supply default portraits; adapters can register generated actor portraits
    /// and hidden identities in this context.
    /// </summary>
    [Export] public StoryCharacterContext? PresentationContext {get;set;}
    public StoryCharacterContext CharacterContext=>PresentationContext??=new();
    internal bool IsWarmup { get; init; }
    internal bool DeferDialogueView { get; set; }
    public StoryRunner Runner {get;private set;}=null!;
    public StoryDialogueView Presenter=>View!;
    public StoryHostAdapter EffectiveAdapter {get;private set;}=null!;
    public StoryExecution? Execution=>Runner?.GraphExecution;
    public bool Active=>Runner?.Active==true;
    public bool IsBound=>EffectiveAdapter?.IsBound==true;
    public bool Faulted {get;private set;}
    public bool InputBlocked=>!IsBound||Runner.Line!=null||Runner.Starting||Faulted;
    public bool CanAdvanceDialogue=>IsBound&&!Runner.Busy&&Runner.Line!=null&&Runner.Active;
    public bool HasDialogueFailure=>Faulted;
    public StorySpeakerPresentation ResolveSpeaker(StoryLine line)=>CharacterContext.Resolve(line.Speaker,line.Character);
    public Task AdvanceDialogue()=>Runner.Advance();
    public Task<bool> SelectDialogueResponse(int index)=>Runner.SelectResponse(index);
    public bool CancelDialogue()=>CancelIfAllowed();
    public void ClearDialogueFailure()=>ClearFailure();
    /// <summary>Committed or externally changed state; adapters notify after load, rollback or typed writes.</summary>
    public event Action? StateChanged;
    public event Action<StoryDurableChange>? DurableChanged;
    public event Action<Exception>? DurableNotificationFailed;
    public Exception? LastDurableNotificationError=>Runner?.DurableExecution?.LastNotificationError;
    public StoryDurableInfo DurableInfo=>Runner?.DurableExecution?.DurableInfo??default;
    internal void NotifyDurableChanged(StoryDurableChange change){
        if(DurableChanged is {} subscribers)foreach(Action<StoryDurableChange> observer in subscribers.GetInvocationList())try{observer(change);}catch(Exception error){Runner.DurableExecution!.ReportNotificationFailure(error);}
    }
    internal void NotifyDurableNotificationFailed(Exception error){if(DurableNotificationFailed is {} subscribers)foreach(Action<Exception> observer in subscribers.GetInvocationList())try{observer(error);}catch(Exception){/* Observer diagnostics cannot affect execution. */}}
    public void NotifyStateChanged()=>StateChanged?.Invoke();
    readonly Dictionary<StoryCondition,Func<bool>> _conditions=new();
    public bool Matches(StoryCondition? condition){if(condition==null)return true;if(!_conditions.TryGetValue(condition,out var match)){match=condition.Compile(ReadFact,call=>StoryCommandRegistry.Evaluate(call,CollectProviders()));EffectiveAdapter.PrepareCondition(condition);_conditions[condition]=match;}return match();}
    public event Action? Capturing,Released;
    public event Action? Began,ActionBeginning,LineShown,Presented,Completed,Cancelled;
    public event Action<string>? Finished,Failed;
    bool _leaving,_subscribed,_ownsView;PackedScene? _configuredScene;
    TaskCompletionSource<bool>? _result;
    internal string CompletionId {get;private set;}="";
    /// <summary>
    /// Override only to supply a game adapter automatically. Assigning Adapter in the scene takes
    /// precedence.
    /// </summary>
    protected virtual StoryHostAdapter CreateAdapter()=>new();
    public override void _EnterTree()
    {
        using var timing = StoryActivationTrace.Enter("create session components");
        EnsureComponents();
    }
    public void EnsureComponents(){
        if(GodotObject.IsInstanceValid(Runner))return;
        Runner=new(){Name="Runner",GraphSession=this};AddChild(Runner,false,InternalMode.Back);
        EffectiveAdapter=Adapter??CreateAdapter();
        if(EffectiveAdapter.GetParent()==null)AddChild(EffectiveAdapter,false,InternalMode.Back);
        EffectiveAdapter.Attach(this);Runner.Bind(EffectiveAdapter);
        Runner.Started+=Started;Runner.LineReady+=Line;Runner.Finished+=Complete;Runner.Failed+=Failure;Runner.Cancelled+=CancelCompleted;Runner.PreparingSave+=Capture;_subscribed=true;

    }
    public override void _Ready()
    {
        if (Engine.IsEditorHint()) { UpdateConfigurationWarnings(); return; }
        using (StoryActivationTrace.Enter("create dialogue view on ready"))
        {
            if (DeferDialogueView && ConversationScene != null) View?.Bind(this);
            else EnsureView();
        }
        using (StoryActivationTrace.Enter("initialize host adapter")) EffectiveAdapter.Initialize();
    }
    internal bool PrepareDialogueView()
    {
        if (!DeferDialogueView || ConversationScene == null || _configuredScene == ConversationScene && View != null)
            return false;
        using var timing = StoryProfiler.Measure("prepare dialogue view");
        EnsureView();
        return true;
    }

    void EnsureView(){
        if(ConversationScene!=null&&(_configuredScene!=ConversationScene||View==null)){
            using var timing = StoryProfiler.Measure("instantiate dialogue view");
            var parent=ConversationParent??View?.GetParent()??this;
            if(View!=null){View.Hide();View.Unbind();if(_ownsView)View.QueueFree();}
            View=ConversationScene.Instantiate<StoryDialogueView>();View.Name="Dialogue";parent.AddChild(View);_ownsView=true;_configuredScene=ConversationScene;
        }
        View?.Bind(this);
    }
    /// <summary>Get the explicitly assigned adapter (also available before entering the tree), or the active built-in adapter.</summary>
    public T GetAdapter<T>() where T:StoryHostAdapter => (Adapter??EffectiveAdapter) as T??throw new InvalidOperationException("This story host requires an adapter of type "+typeof(T).Name+".");
    /// <summary>Read a canonical fact through the active adapter without depending on a game's save schema.</summary>
    public bool ReadFact(FactDefinition fact)=>EffectiveAdapter.ReadFact(fact);
    public bool HasFact(string id)=>IsBound&&EffectiveAdapter.HasFact(id);
    public bool HasCompleted(string id)=>IsBound&&EffectiveAdapter.HasCompleted(id);
    /// <summary>Resolve scene references and append adapter providers for one graph execution.</summary>
    public List<GodotObject> CollectProviders() => CollectProviders(null);
    internal List<GodotObject> CollectProviders(Node[]? resolved)
    {
        var providers = new List<GodotObject>();
        void Add(Node node)
        {
            if (node is IStoryProviderSource source) source.CollectStoryProviders(providers);
            else providers.Add(node);
        }
        if (resolved != null)
            foreach (var node in resolved) Add(node);
        else
            foreach (var path in CommandProviders) Add(GetNode(path));
        EffectiveAdapter.AddProviders(providers);
        return providers;
    }
    public void CaptureCheckpointState()=>Capture();
    void Capture(){EffectiveAdapter.Capture();Capturing?.Invoke();}
    List<Func<Func<System.Threading.CancellationToken,Task>>>? _afterCommit;
    /// <summary>Register a factory that detaches one root's deferred work immediately after commit,
    /// before completion callbacks can start another story. The returned work runs after completion.</summary>
    public IDisposable RegisterAfterCommitSource(Func<Func<System.Threading.CancellationToken,Task>> capture){(_afterCommit??=new()).Add(capture);return new HandlerSubscription(()=>_afterCommit.Remove(capture));}
    internal Func<System.Threading.CancellationToken,Task>[] CaptureAfterCommit(){if(_afterCommit==null||_afterCommit.Count==0)return Array.Empty<Func<System.Threading.CancellationToken,Task>>();var work=new Func<System.Threading.CancellationToken,Task>[_afterCommit.Count];for(int i=0;i<work.Length;i++)work[i]=_afterCommit[i]();return work;}
    internal async Task AfterCommit(Func<System.Threading.CancellationToken,Task>[] work,System.Threading.CancellationToken cancellation){await EffectiveAdapter.AfterCommit(cancellation);foreach(var handler in work)await handler(cancellation);}
    sealed class HandlerSubscription : IDisposable {Action? _remove;public HandlerSubscription(Action remove)=>_remove=remove;public void Dispose(){_remove?.Invoke();_remove=null;}}
    public async Task<bool> Start(CutsceneDefinition definition,object? caller=null){if(Active||InputBlocked)return false;Runner.AttachChoices=true;CompletionId=definition.Id;var actions=CollectProviders();return await Runner.Start(definition,actions,caller);}
    public Task<bool> StartStaged(CutsceneDefinition definition,object? caller=null){if(Active||InputBlocked)return Task.FromResult(false);Runner.AttachChoices=true;CompletionId=definition.Id;return Runner.StartStaged(definition,CollectProviders,caller);}
    public Task<bool> Run(CutsceneDefinition definition,string completedId="")=>RunCore(definition,completedId,false,null,false);
    /// <summary>Await the whole story while spreading first-use preparation over frames. No gameplay work
    /// occurs during preparation; cancel/teardown resolves false through the same host lifecycle.</summary>
    public Task<bool> RunStaged(CutsceneDefinition definition,string completedId="",object? caller=null)=>RunCore(definition,completedId,true,caller,true);
    internal Task<bool> RunPreparedTrigger(CutsceneDefinition definition, string completedId, bool staged,
        StoryInteractionPreparation? prepared) => RunCore(definition, completedId, staged, null, false, prepared);

    Task<bool> RunCore(CutsceneDefinition definition,string completedId,bool staged,object? caller,bool attachChoices,StoryInteractionPreparation? prepared=null){
        if(Active||InputBlocked)throw new InvalidOperationException("A story is already running or this host is unavailable.");
        var graph=definition.Graph??throw new InvalidOperationException("Assign a graph.");
        if(!staged)
        {
            List<string> errors;
            using(Diagnostics.StoryProfiler.Measure("early graph validation",graph))
                errors=StoryRuntimeValidation.Errors(graph);
            if(errors.Count==0)
            {
                using var timing=Diagnostics.StoryProfiler.Measure("early scene bindings",graph);
                errors.AddRange(ValidateBindings(graph,Scope??StorySceneValidation.ScopeFor(this)));
            }
            if(errors.Count>0)throw new InvalidOperationException(string.Join("\n",errors));
        }
        CompletionId=completedId;Runner.AttachChoices=attachChoices;
        using (StoryActivationTrace.Enter("session view setup")) EnsureView();
        _result=new();var result=_result.Task;
        var effective=definition;
        if(string.IsNullOrWhiteSpace(definition.Id)){effective=new(){Id=Guid.NewGuid().ToString("N"),Graph=definition.Graph,AllowCancel=definition.AllowCancel,Outcomes=definition.Outcomes,InputValues=definition.InputValues};}
        Task<bool> start;
        using (StoryActivationTrace.Enter("runner dispatch and orchestration"))
            start = StartOwned(effective, staged, caller, prepared);
        if(start.IsFaulted){_result.TrySetException(start.Exception!.InnerExceptions);}
        else if(start.IsCompletedSuccessfully){if(!start.Result)_result.TrySetResult(false);}
        else _=ObserveStart(start,_result);
        return result;
    }
    async Task<bool> StartOwned(CutsceneDefinition definition, bool staged, object? caller,
        StoryInteractionPreparation? prepared) => staged
        ? await Runner.StartStaged(definition, CollectProviders, caller, prepared)
        : await Runner.StartPrepared(definition, CollectProviders, caller, prepared);
    static async Task ObserveStart(Task<bool> start,TaskCompletionSource<bool> result){try{if(!await start)result.TrySetResult(false);}catch(Exception e){result.TrySetException(e);}}
    public void Advance(int choice=-1){if(choice>=0)_=Runner.SelectResponse(choice);else _=Runner.Advance();}
    public bool Cancel()=>CancelIfAllowed();
    void Started(){EnsureView();Faulted=false;EffectiveAdapter.Started();Began?.Invoke();}
    public void BeforeAction(){View?.Hide();ActionBeginning?.Invoke();}
    public async Task RunAction(Func<Task> action){if(_leaving||!Runner.Active)return;BeforeAction();try{await action();}catch(OperationCanceledException)when(_leaving||!Runner.Active){}}
    void Line(StoryLine line)
    {
        using (Diagnostics.StoryProfiler.Measure("dialogue view"))
            View?.Present(line);
        using var timing = StoryActivationTrace.Enter("line callbacks");
        LineShown?.Invoke();
        Presented?.Invoke();
    }
    void Release(){View?.Hide();EffectiveAdapter.Release();Released?.Invoke();}
    void Complete(CutsceneDefinition definition,string outcome){EffectiveAdapter.Completed();Release();_result?.TrySetResult(true);Completed?.Invoke();Finished?.Invoke(outcome);}
    void CancelCompleted(){EffectiveAdapter.Cancelled();Release();_result?.TrySetResult(false);if(!_leaving)Cancelled?.Invoke();}
    void Failure(string message){Faulted=true;EffectiveAdapter.Failed();View?.ShowError(message);Presented?.Invoke();_result?.TrySetResult(false);Failed?.Invoke(message);}
    public void ClearFailure(){if(!Faulted)return;Faulted=false;Release();Cancelled?.Invoke();}
    public bool CancelIfAllowed(){if(!Runner.Active||Runner.Definition?.AllowCancel!=true)return false;Runner.Cancel();return true;}
    public override string[] _GetConfigurationWarnings()=>Array.Empty<string>();
    public override void _ExitTree(){if(!_subscribed)return;_leaving=true;Runner.Cancel();if(!Engine.IsEditorHint())Release();Runner.Started-=Started;Runner.LineReady-=Line;Runner.Finished-=Complete;Runner.Failed-=Failure;Runner.Cancelled-=CancelCompleted;Runner.PreparingSave-=Capture;View?.Unbind();EffectiveAdapter.Detach();_subscribed=false;}
    public List<string> ValidateBindings(StoryGraph graph,Node scope){
        var errors=Bindings?.Errors(scope)??new List<string>();
        bool Inside(Node node)=>node==scope||scope.IsAncestorOf(node);
        if(Scope!=null&&!Inside(Scope))errors.Add("Story scope belongs to another scene.");
        foreach(var path in CommandProviders)if(GetNodeOrNull(path) is not {} provider||!Inside(provider))errors.Add("Missing or out-of-scene command provider.");
        foreach(var component in new Node?[]{Bindings,Services,View,Adapter})if(component!=null&&!Inside(component))errors.Add("Story component belongs to another scene: "+component.Name);
        return errors;
    }
}
