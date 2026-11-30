using Godot;
using StoryGraphKit.Diagnostics;
using System;
using System.Collections.Generic;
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
    StoryPreparationQueue? _preparationQueue;
    StoryInteractionPreparation? _prepared;
    IEnumerator<int>? _preparing;
    public bool IsInteractionPrepared => PreparedInteraction(StoryPreparationQueue.For(this)) != null;
    public override void _Ready()
    {
        if (Engine.IsEditorHint()) return;
        using var timing = StoryActivationTrace.Enter("initialize trigger");
        _lifetime = new();
        if (Definition?.Graph is {} graph)
        {
            Diagnostics.StoryProfiler.Current?.ObserveGraph(graph);
            if (StoryPreparationQueue.For(this) is { RegisterSceneGraphs: true } queue)
                queue.Register(graph);
        }
        if (OnSceneReady) Callable.From(StartWhenReady).CallDeferred();
    }

    /// <summary>Request budgeted graph and interaction preparation without starting execution.</summary>
    public void PrioritizePreparation()
    {
        if (Definition?.Graph is not {} graph || StoryPreparationQueue.For(this) is not {} queue)
            return;
        if (Session == null)
        {
            queue.Prioritize(graph);
            return;
        }
        if (_preparationQueue != queue) _preparationQueue?.Remove(this);
        _preparationQueue = queue;
        queue.Prioritize(this, graph);
    }

    StoryInteractionPreparation? PreparedInteraction(StoryPreparationQueue? queue) =>
        queue != null && _preparationQueue == queue && Definition is {} definition && Session is {} session &&
        _prepared?.Matches(queue, definition, session) == true ? _prepared : null;

    internal bool StepInteractionPreparation(StoryPreparationQueue queue, StoryGraph graph, object token)
    {
        if (Definition is not {} definition || Session is not {} session || !GodotObject.IsInstanceValid(session) ||
            !session.IsInsideTree() || !session.IsBound)
            return false;
        _preparing ??= StoryInteractionPreparation.Prepare(queue, definition, session, graph, token,
            result => _prepared = result).GetEnumerator();
        return _preparing.MoveNext();
    }

    internal void StopInteractionPreparation()
    {
        _preparing?.Dispose();
        _preparing = null;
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
            StoryInteractionPreparation? prepared = null;
            if (definition.Graph is {} graph && StoryPreparationQueue.For(this) is {} queue)
            {
                staged = queue.StageActivation && double.IsFinite(queue.FrameBudgetMs) && queue.FrameBudgetMs > 0;
                Task<bool> preparation;
                using (StoryActivationTrace.Enter("queue request and prepared graph check"))
                    preparation = queue.PrepareForActivation(graph, cancellation);
                if (!preparation.IsCompletedSuccessfully)
                {
                    await preparation;
                    cancellation.ThrowIfCancellationRequested();
                    if (!session.IsBound || session.InputBlocked || !session.Matches(Condition) || Once && session.HasCompleted(definition.Id))
                        return false;
                }
                using (StoryActivationTrace.Enter("prepared interaction check"))
                    prepared = PreparedInteraction(queue);
            }
            string completion = Once ? definition.Id : "";
            Task<bool> run;
            using (StoryActivationTrace.Enter("session dispatch and orchestration"))
                run = session.RunPreparedTrigger(definition, completion, staged, prepared);
            bool ok = await run;
            if (ok) _completed = true;
            return ok;
        }finally{_running=false;}
    }
    public override void _ExitTree()
    {
        _preparationQueue?.Remove(this);
        _preparationQueue = null;
        _prepared = null;
        _lifetime?.Cancel();
        _lifetime?.Dispose();
        _lifetime = null;
    }
    public override string[] _GetConfigurationWarnings()=>Definition?.Graph==null||Session==null?new[]{"Assign a StorySession and a definition with a graph."}:Condition?.Errors().ToArray()??Array.Empty<string>();
}
