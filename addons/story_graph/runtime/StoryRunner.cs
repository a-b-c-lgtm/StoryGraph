using Godot;
using StoryGraphKit.Diagnostics;
using System;
using System.Linq;
using System.Threading.Tasks;
namespace StoryGraphKit;

// No story IDs, cue names, world transitions or reward rules belong here.
[Tool,GlobalClass]
public partial class StoryRunner : Node
{
    public bool Active => _active;
    public bool Busy { get; private set; }
    public CutsceneDefinition? Definition { get; private set; }
    public object? Caller { get; private set; }
    public StoryLine? Line { get; private set; }
    public event Action? PreparingSave, Started, Cancelled;
    public event Action<StoryLine>? LineReady;
    public event Action<CutsceneDefinition,string>? Finished;
    public event Action<string>? Failed;
    StoryHostAdapter _adapter = null!;
    bool _active;
    bool _leaving, _faulted;
    public void Bind(StoryHostAdapter adapter) => _adapter=adapter;
    bool _starting;int _startGeneration;
    public bool Starting=>_starting;
    public Task<bool> Start(CutsceneDefinition definition,System.Collections.Generic.List<GodotObject> actions,object? caller=null)=>StartCore(definition,()=>actions,caller,false);
    internal Task<bool> StartPrepared(CutsceneDefinition definition, Func<System.Collections.Generic.List<GodotObject>> actions,
        object? caller, StoryInteractionPreparation? prepared) => StartCore(definition, actions, caller, false, prepared);
    // Staged startup keeps input reserved and yields between owner-thread phases.
    public Task<bool> StartStaged(CutsceneDefinition definition,Func<System.Collections.Generic.List<GodotObject>> actions,object? caller=null)=>StartCore(definition,actions,caller,true);
    internal Task<bool> StartStaged(CutsceneDefinition definition, Func<System.Collections.Generic.List<GodotObject>> actions,
        object? caller, StoryInteractionPreparation? prepared) => StartCore(definition, actions, caller, true, prepared);
    internal async Task PreparationFrame()=>await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
    async Task<bool> StartCore(CutsceneDefinition definition,Func<System.Collections.Generic.List<GodotObject>> resolveActions,object? caller,bool staged,StoryInteractionPreparation? prepared=null)
    {
        if(Active||Busy||_leaving||_starting)return false;
        int generation=++_startGeneration;_starting=true;_faulted=false;
        bool Current()=>!_leaving&&generation==_startGeneration;
        var graph = definition.Graph;
        try
        {
            if (staged) { await PreparationFrame(); if (!Current()) return false; }
            if (graph == null || string.IsNullOrWhiteSpace(definition.Id) || definition.Outcomes.Length == 0)
                throw new InvalidOperationException("Incomplete cutscene definition.");

            System.Collections.Generic.List<GodotObject> actions;
            System.Collections.Generic.List<string> errors;
            using (staged ? Diagnostics.StoryProfiler.Measure("activation slice", graph) : default)
            {
                using (Diagnostics.StoryProfiler.Measure("provider collection", graph))
                    actions = GraphSession != null && prepared?.TakeProviders(GraphSession) is {} providers
                        ? GraphSession.CollectProviders(providers)
                        : resolveActions();
                using (Diagnostics.StoryProfiler.Measure("preflight", graph))
                using (_adapter.Measure("StoryPreflight"))
                {
                    errors = StoryRuntimeValidation.Errors(graph);
                    errors.AddRange(StoryInputs.Errors(graph, definition.InputValues));
                    if (prepared?.AddOutcomeErrors(definition, errors) != true)
                        foreach (var beat in graph.Beats)
                            if (beat?.Kind == StoryBeat.BeatKind.Finish && Array.IndexOf(definition.Outcomes, beat.Outcome) < 0)
                                errors.Add("Undeclared graph outcome: " + beat.Outcome);
                }
            }
            if (staged) { await PreparationFrame(); if (!Current()) return false; }
            using (staged ? Diagnostics.StoryProfiler.Measure("activation slice", graph) : default)
            {
                using (Diagnostics.StoryProfiler.Measure("preflight", graph))
                using (_adapter.Measure("StoryPreflight"))
                using (Diagnostics.StoryProfiler.Measure("scene provider validation", graph))
                {
                    if (GraphSession != null)
                    {
                        var scope = StorySceneValidation.ScopeFor(GraphSession);
                        errors.AddRange(errors.Count == 0 && (staged || StoryRuntimeValidation.IsCertified(graph))
                            ? StorySceneValidation.ErrorsAfterStructuralValidation(graph, scope, GraphSession, actions)
                            : StorySceneValidation.Errors(graph, scope, GraphSession, actions));
                    }
                    if (errors.Count > 0) throw new InvalidOperationException(string.Join("\n", errors));
                }
                using (StoryActivationTrace.Enter("host state capture")) PreparingSave?.Invoke();
                if (!Current()) return false;
                Definition = definition; Caller = caller; _active = true; _starting = false;
                var context = new System.Collections.Generic.List<GodotObject>(actions);
                using (StoryActivationTrace.Enter("execution provider setup"))
                    _adapter.AddExecutionProviders(context);
                using (StoryActivationTrace.Enter("host start callbacks")) Started?.Invoke();
                if (!Current()) return false;
                actions = context;
            }
            if (staged) { await PreparationFrame(); if (!Current()) return false; }
            Task start;
            using (StoryActivationTrace.Enter("graph startup orchestration"))
                start = StartGraph(actions, staged, Current);
            await start;
            return Current();
        }
        catch(Exception error){if(Current()&&Active&&!_leaving)Abort(error.Message);throw;}
        finally{if(generation==_startGeneration)_starting=false;}
    }
    public async Task Advance()
    {
        if(!Active || Busy || Line == null || Line.Responses.Count>0) return;
        await AdvanceGraph(-1);
    }
    public async Task<bool> SelectResponse(int index)
    {
        if(!Active||Busy||Line==null||index<0||index>=Line.Responses.Count||!Line.Responses[index].IsAllowed)return false;
        await AdvanceGraph(index);return true;
    }
    public void Abort(string message)
    {
        DurableExecution?.CheckNotificationAccess();
        _faulted = true; Cancel(); Failed?.Invoke(message);
    }
    public void Cancel()
    {
        DurableExecution?.CheckNotificationAccess();
        bool wasActive=Active||_starting;_starting=false;_startGeneration++;
        _active = false;
        CancelGraph();
        _adapter?.Rollback();Line = null;
        if(wasActive&&!_faulted)Cancelled?.Invoke();
    }
    public override void _ExitTree()
    {
        if(Engine.IsEditorHint()) return;
        _leaving = true; Cancel();
    }
}
