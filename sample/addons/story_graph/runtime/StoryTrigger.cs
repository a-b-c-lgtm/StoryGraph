using Godot;
using System;
using System.Threading;
using System.Threading.Tasks;
namespace StoryGraphKit;
/// <summary>Generic activation/lifecycle policy. Game events decide when to call Run;
/// optional readiness waits are supplied through ReadyGate and cancelled on scene teardown.</summary>
[Tool,GlobalClass]
public partial class StoryTrigger : Node
{
    public enum RepeatPolicy {EveryActivation,OncePerSceneInstance,OnceInPersistentState}
    [Export] public CutsceneDefinition? Definition {get;set;}
    [Export] public StorySession? Session {get;set;}
    [Export] public StoryCondition? Condition {get;set;}
    [Export] public bool OnSceneReady {get;set;}
    [Export] public RepeatPolicy Repeat {get;set;}=RepeatPolicy.OnceInPersistentState;
    // Programmatic compatibility; new authoring uses the explicit repeat policy.
    public bool Once {get=>Repeat==RepeatPolicy.OnceInPersistentState;set=>Repeat=value?RepeatPolicy.OnceInPersistentState:RepeatPolicy.EveryActivation;}
    public Func<CancellationToken,Task<bool>>? ReadyGate {get;set;}
    CancellationTokenSource? _lifetime;bool _running,_completed;
    public override void _Ready()
    {
        if (Engine.IsEditorHint()) return;
        _lifetime = new();
        if (Definition?.Graph is {} graph)
        {
            Diagnostics.StoryProfiler.Current?.ObserveGraph(graph);
            StoryPreparationQueue.For(this)?.Register(graph);
        }
        if (OnSceneReady) Callable.From(StartWhenReady).CallDeferred();
    }

    /// <summary>Call when a player approaches this interaction to raise its graph in the scene queue.</summary>
    public void PrioritizePreparation()
    {
        if (Definition?.Graph is {} graph) StoryPreparationQueue.For(this)?.Prioritize(graph);
    }

    async void StartWhenReady(){try{await Run();}catch(OperationCanceledException){}catch(Exception e){GD.PushError(e.Message);}}
    public async Task<bool> Run(){
        var definition=Definition??throw new InvalidOperationException("Assign a story definition.");
        var session=Session??throw new InvalidOperationException("Assign a story session.");
        if(_running||Repeat==RepeatPolicy.OncePerSceneInstance&&_completed)return false;
        if(Once&&definition.Id.Length==0)throw new InvalidOperationException("Once-only triggers need a stable definition ID.");
        _running=true;
        try{
            var cancellation=_lifetime?.Token??CancellationToken.None;
            if(ReadyGate!=null&&!await ReadyGate(cancellation))return false;
            cancellation.ThrowIfCancellationRequested();
            if(!session.IsBound||session.InputBlocked||!session.Matches(Condition)||Once&&session.HasCompleted(definition.Id))return false;
            bool staged = false;
            if (definition.Graph is {} graph && StoryPreparationQueue.For(this) is {} queue)
            {
                staged = queue.StageActivation && double.IsFinite(queue.FrameBudgetMs) && queue.FrameBudgetMs > 0;
                var preparation = queue.PrepareForActivation(graph, cancellation);
                if (!preparation.IsCompletedSuccessfully)
                {
                    await preparation;
                    cancellation.ThrowIfCancellationRequested();
                    if (!session.IsBound || session.InputBlocked || !session.Matches(Condition) || Once && session.HasCompleted(definition.Id))
                        return false;
                }
            }
            string completion = Once ? definition.Id : "";
            bool ok = staged ? await session.RunTriggerStaged(definition, completion) : await session.Run(definition, completion);if(ok)_completed=true;return ok;
        }finally{_running=false;}
    }
    public override void _ExitTree(){_lifetime?.Cancel();_lifetime?.Dispose();_lifetime=null;}
    public override string[] _GetConfigurationWarnings()=>Definition?.Graph==null||Session==null?new[]{"Assign a StorySession and a definition with a graph."}:Condition?.Errors().ToArray()??Array.Empty<string>();
}
