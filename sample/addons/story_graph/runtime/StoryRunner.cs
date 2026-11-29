using Godot;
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
    // Startup holds its host's input/pause while first-use CLR and graph work is
    // prepared in separate frames. No dummy execution or gameplay effects.
    public Task<bool> StartStaged(CutsceneDefinition definition,Func<System.Collections.Generic.List<GodotObject>> actions,object? caller=null)=>StartCore(definition,actions,caller,true);
    internal async Task PreparationFrame()=>await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
    async Task<bool> StartCore(CutsceneDefinition definition,Func<System.Collections.Generic.List<GodotObject>> resolveActions,object? caller,bool staged)
    {
        if(Active||Busy||_leaving||_starting)return false;
        int generation=++_startGeneration;_starting=true;_faulted=false;
        bool Current()=>!_leaving&&generation==_startGeneration;
        try{
            if(staged){await PreparationFrame();if(!Current())return false;await PreparationFrame();if(!Current())return false;}
            var actions=resolveActions();
            if(staged){await StoryGraphKit.StoryCommandRegistry.PrepareAsync();if(!Current())return false;await PreparationFrame();if(!Current())return false;}
            if(definition.Graph==null||string.IsNullOrWhiteSpace(definition.Id)||definition.Outcomes.Length==0)throw new InvalidOperationException("Incomplete cutscene definition.");
            System.Collections.Generic.List<string> errors;
            using(var profile=Diagnostics.StoryProfiler.Measure("preflight", definition.Graph))
            using(var timing=_adapter.Measure("StoryPreflight")){
                errors=StoryGraphKit.GraphValidator.Errors(definition.Graph);
                errors.AddRange(StoryInputs.Errors(definition.Graph,definition.InputValues));
                foreach(var beat in definition.Graph.Beats)if(beat?.Kind==StoryGraphKit.StoryBeat.BeatKind.Finish&&Array.IndexOf(definition.Outcomes,beat.Outcome)<0)errors.Add("Undeclared graph outcome: "+beat.Outcome);
            }
            if(staged){await PreparationFrame();if(!Current())return false;}
            using(var profile=Diagnostics.StoryProfiler.Measure("preflight", definition.Graph))
            using(var timing=_adapter.Measure("StoryPreflight")){
                if(GraphSession!=null)errors.AddRange(StoryGraphKit.StorySceneValidation.Errors(definition.Graph,StoryGraphKit.StorySceneValidation.ScopeFor(GraphSession),GraphSession,actions));
                if(errors.Count>0)throw new InvalidOperationException(string.Join("\n",errors));
            }
            if(staged){await PreparationFrame();if(!Current())return false;}
            PreparingSave?.Invoke();
            if(staged){await PreparationFrame();if(!Current())return false;}
            Definition=definition;Caller=caller;_active=true;_faulted=false;_starting=false;
            var context=new System.Collections.Generic.List<GodotObject>(actions);
            _adapter.AddExecutionProviders(context);Started?.Invoke();
            await StartGraph(context,staged);
            return true;
        }catch(Exception error){if(Active&&!_leaving)Abort(error.Message);throw;}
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
