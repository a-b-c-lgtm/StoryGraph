using System;
using System.Collections.Generic;
using System.Linq;
namespace StoryGraphKit;

// UI-independent interpreter. The host explicitly completes awaited external actions.
// Preview describes those actions; the live host waits for their real completion.
public interface IStoryEffects { void Call(StoryAction action); }
public sealed class PreviewStoryEffects : IStoryEffects
{
    public readonly Queue<string> Calls=new();
    public void Call(StoryAction action){if(Calls.Count>=512)Calls.Dequeue();Calls.Enqueue(action.Describe());}
}
public sealed partial class StoryExecution
{
    public enum ExecutionState {Dialogue,Choice,ExternalWait,Finished,Faulted,Stopped,Condition}
    sealed class Frame {
        public readonly StoryGraph Graph;public readonly StoryBeat Entry;
        public readonly Dictionary<(string,string),int> Returns=new();
        public readonly Dictionary<string,FactBinding.Permission> Access;
        public readonly Dictionary<string,StoryBeat> Beats;
        public readonly Dictionary<(string,int),string> Links;
        public Frame(StoryGraph graph){
            Graph=graph;Entry=graph.Beats.Single(b=>b.Kind==StoryBeat.BeatKind.Entry);
            foreach(var call in graph.Beats.Where(b=>b.Kind==StoryBeat.BeatKind.CallGraph)){
                var outcomes=call.ReturnOutcomes;for(int i=0;i<outcomes.Length;i++)Returns.Add((call.Id,outcomes[i]),i);
            }
            Access=graph.FactAccess.ToDictionary(b=>b.Fact.Id,b=>b.Access);
            Beats=graph.Beats.ToDictionary(b=>b.Id);
            Links=graph.Links.ToDictionary(l=>(l.From,StoryGraph.OutputPort(l,Beats[l.From])),l=>l.To);
        }
    }
    readonly IStoryEffects _effects;
    readonly Dictionary<StoryGraph,Frame> _frames=new();
    readonly List<(Frame Frame,StoryBeat Call,Dictionary<StoryInput,StoryArgument> Inputs)> _stack=new(StoryGraphCalls.MaxDepth);
    Dictionary<StoryInput,StoryArgument> _inputs=new();
    Frame _frame;StoryGraph _graph=>_frame.Graph;
    Dictionary<string,FactBinding.Permission> _access=>_frame.Access;
    Dictionary<string,StoryBeat> _beats=>_frame.Beats;
    Dictionary<(string,int),string> _links=>_frame.Links;
    internal string? ProfileExecution { get; set; }
    internal int ProfileGraphCount => _frames.Count;
    internal IEnumerable<StoryGraph> ProfileSources => _sources.Values;
    public StoryGraph CurrentGraph=>_graph;
    public int CallDepth=>_stack.Count;
    public string GraphPath=>string.Join(" → ",_stack.Select(f=>f.Frame.Graph.Title).Append(_graph.Title));
    public string VisibleBeatId=>_stack.Count>0?_stack[0].Call.Id:Current.Id;
    readonly Dictionary<string,FactDefinition> _catalog;
    readonly Dictionary<string,bool> _values=new(),_before=new();
    readonly Queue<string> _trace=new();int _action;long _sequence;
    public long OperationSequence {get;private set;}
    public ExecutionState State {get;private set;}=ExecutionState.Stopped;
    public StoryBeat Current {get;private set;}=null!;
    public StoryAction? PendingAction {get;private set;}
    public string Error {get;private set;}="";
    public string Outcome {get;private set;}="";
    readonly Func<FactDefinition,bool>? _readState;readonly Action<FactDefinition,bool>? _writeState;readonly Func<StoryCall,object?>? _query;
    readonly bool _pauseAtConditions;bool _started;
    public bool InteractivePreview=>IsPreview&&_pauseAtConditions;
    public bool IsPreview=>_readState==null;
    public IReadOnlyDictionary<string,bool> Values=>_values;
    public string[] Trace=>_trace.ToArray();
    public StoryExecution(StoryGraph graph,IStoryEffects effects,Func<FactDefinition,bool>? readState=null,Action<FactDefinition,bool>? writeState=null,Func<StoryCall,object?>? query=null,bool pauseAtConditions=false,System.Collections.Generic.IEnumerable<StoryInputValue>? inputs=null){
        var errors=GraphValidator.Errors(graph);if(errors.Count>0)throw new InvalidOperationException(string.Join("\n",errors));
        var arguments=(inputs??System.Array.Empty<StoryInputValue>()).ToArray();var inputErrors=StoryInputs.Errors(graph,arguments);if(inputErrors.Count>0)throw new InvalidOperationException(string.Join("\n",inputErrors));
        // Keep execution detached from editor edits and from authoritative persistent state.
        var snapshot=GraphCopy.ForExecution(graph);var originals=StoryGraphCalls.Graphs(graph).ToArray();var copies=StoryGraphCalls.Graphs(snapshot).ToArray();for(int i=0;i<copies.Length;i++){_frames.Add(copies[i],new(copies[i]));_sources.Add(copies[i],originals[i]);}
        _frame=_frames[snapshot];_effects=effects;_pauseAtConditions=pauseAtConditions;_readState=readState;_writeState=writeState;_query=query;
        _inputs=StoryInputs.Bind(_graph,arguments,ResolveArgument);
        _catalog=_graph.Catalog.Facts.ToDictionary(f=>f.Id);
        foreach(var fact in _catalog.Values)_values[fact.Id]=fact.DefaultValue;
    }
    StoryArgument ResolveArgument(StoryArgument argument){
        if(argument.Input==null)return argument.Copy();
        if(!_inputs.TryGetValue(argument.Input,out var value))throw new InvalidOperationException("Missing invocation input: "+argument.Input.Name);
        var copy=value.Copy();copy.Parameter=argument.Parameter;return copy;
    }
    StoryCall ResolveCall(StoryCall call){var copy=call.Copy();copy.Arguments=new(call.Arguments.Select(ResolveArgument));foreach(var argument in copy.Arguments){if(argument.Reference is FactDefinition fact)Require(fact,false);if(argument.Reference is CharacterDefinition actor&&!_graph.Cast.Contains(actor))throw new InvalidOperationException("Input character must be declared in the current graph cast.");}return copy;}
    object? Query(StoryCall call)=>_query!(ResolveCall(call));
    void Log(string text){if(_trace.Count>=512)_trace.Dequeue();_trace.Enqueue($"{++_sequence:000}  {GraphPath} / {Current?.Heading??_graph.Title} · {text}");}
    public void Seed(FactDefinition fact,bool value){if(_started||State!=ExecutionState.Stopped)throw new InvalidOperationException("Initial values can only change before starting.");if(!_catalog.TryGetValue(fact.Id,out var defined)||defined!=fact||!_frames.Values.Any(f=>f.Access.ContainsKey(fact.Id)))throw new InvalidOperationException("Unknown or unauthorized initial fact.");_values[fact.Id]=value;}
    void Require(FactDefinition? fact,bool write){
        if(fact==null||!_catalog.TryGetValue(fact.Id,out var defined)||defined!=fact)throw new InvalidOperationException("Unknown fact definition.");
        if(!_access.TryGetValue(fact.Id,out var permission)||write&&permission!=FactBinding.Permission.ReadWrite)throw new InvalidOperationException("Unauthorized "+(write?"write":"read")+": "+fact.Title);
    }
    public bool Read(FactDefinition fact){Require(fact,false);return _readState?.Invoke(fact)??_values[fact.Id];}
    void Write(FactDefinition fact,bool value){Require(fact,true);bool old=Read(fact);_values[fact.Id]=value;_writeState?.Invoke(fact,value);Log($"FACT {fact.Title}: {old} → {value} (pending)");}
    public void Start(){if(_started||State!=ExecutionState.Stopped)throw new InvalidOperationException("Restart with a new execution session.");_started=true;foreach(var pair in _values)_before[pair.Key]=pair.Value;Current=_frame.Entry;Log(IsPreview?"START · sandbox values only":"START · execution");Pump();}
    // Resolve only side-effect-free routing while preparing a dialogue's response buttons.
    public StoryBeat? FollowingChoice {
        get {
            if(Current.Kind!=StoryBeat.BeatKind.Dialogue)return null;
            var beat=Current;var seen=new HashSet<string>();int port=0;
            while(seen.Add(beat.Id)&&_links.TryGetValue((beat.Id,port),out var id)){
                beat=_beats[id];port=0;
                if(beat.Kind==StoryBeat.BeatKind.Choice)return beat;
                if(beat.Kind==StoryBeat.BeatKind.Relay)continue;
                if(beat.Kind==StoryBeat.BeatKind.Condition){if(InteractivePreview)return null;bool result=beat.Predicate?.Evaluate(Read,Query,IsPreview)??(Read(beat.Condition!)==beat.Expected);port=result?0:1;continue;}
                return null;
            }
            return null;
        }
    }
    public string RenderText(){string text=Current.Text;foreach(var token in Current.TextTokens){object? value=IsPreview?token.Call.Arguments.FirstOrDefault()?.Reference is CharacterDefinition c?c.DisplayName:"<preview value>":Query(token.Call);text=text.Replace(token.Placeholder,value?.ToString()??"");}return text;}
    public bool ChoiceAllowed(int index){var choice=Current.Choices[index];return InteractivePreview||choice.Condition==null||Read(choice.Condition)==choice.Expected;}
    public void Advance(int choice=-1){
        if(State==ExecutionState.Condition)return;
        if(State==ExecutionState.Finished||State==ExecutionState.Stopped||State==ExecutionState.Faulted)return;
        if(State==ExecutionState.Choice){if(choice<0||choice>=Current.Choices.Count||!ChoiceAllowed(choice))return;Log("CHOICE "+Current.Choices[choice].Text);Next(choice);}
        else if(State==ExecutionState.ExternalWait){Log((IsPreview?"SIMULATED COMPLETION · ":"COMPLETED · ")+PendingAction!.Describe());PendingAction=null;}
        else {Log("CONTINUE");Next(0);}
        Pump();
    }
    public void ChooseCondition(bool result){
        if(!InteractivePreview||State!=ExecutionState.Condition)throw new InvalidOperationException("Only an interactive preview may choose a condition's result.");
        Log("PREVIEW BRANCH · "+(result?"TRUE":"FALSE")+" (authored facts unchanged)");Next(result?0:1);Pump();
    }
    public string ConditionText=>Current.Predicate?.Describe()??$"{Current.Condition?.Title??"Missing fact"} = {Current.Expected}";
    void Next(int port){Current=_beats[_links[(Current.Id,port)]];_action=0;}
    void Pump(){
        using var timing = Diagnostics.StoryProfiler.Current == null ? default : Diagnostics.StoryProfiler.Measure("interpreter", _sources[_graph], ProfileExecution);

        try{for(int steps=0;steps<256;steps++){
            switch(Current.Kind){
                case StoryBeat.BeatKind.Entry:case StoryBeat.BeatKind.Relay:Next(0);continue;
                case StoryBeat.BeatKind.Dialogue:State=ExecutionState.Dialogue;Log("SAY · "+Current.Character!.DisplayName+": "+Current.Text);return;
                case StoryBeat.BeatKind.Choice:State=ExecutionState.Choice;if(!Enumerable.Range(0,Current.Choices.Count).Any(ChoiceAllowed))throw new InvalidOperationException("No responses are available.");return;
                case StoryBeat.BeatKind.Condition:if(InteractivePreview){State=ExecutionState.Condition;Log("CHOOSE CONDITION · "+ConditionText);return;}bool result=Current.Predicate?.Evaluate(Read,Query,IsPreview)??(Read(Current.Condition!)==Current.Expected);Log($"CHECK {Current.Heading} = {result}");Next(result?0:1);continue;
                case StoryBeat.BeatKind.Actions:
                    while(_action<Current.Actions.Count){var action=Current.Actions[_action++];if(action.Kind==StoryAction.ActionKind.SetFact){Write(action.Fact!,action.Value);continue;}
                        if(action.Kind==StoryAction.ActionKind.CallCommand&&action.Call!=null)action=new(){Kind=action.Kind,Call=ResolveCall(action.Call),AwaitCompletion=action.AwaitCompletion,Seconds=action.Seconds};
                        OperationSequence++;_effects.Call(action);Log((IsPreview?"WOULD CALL · ":"CALL · ")+action.Describe());
                        if(action.AwaitCompletion){PendingAction=action;State=ExecutionState.ExternalWait;Log(IsPreview?"WAIT · explicitly simulate completion to continue":"WAIT · real action completion");return;}
                    }Next(0);continue;
                case StoryBeat.BeatKind.CallGraph:
                    if(_stack.Count>=StoryGraphCalls.MaxDepth)throw new InvalidOperationException("Maximum graph call depth exceeded.");
                    Log("CALL GRAPH · "+Current.CalledGraph!.Title);
                    var childInputs=StoryInputs.Bind(Current.CalledGraph!,Current.InputValues,ResolveArgument);_stack.Add((_frame,Current,_inputs));_inputs=childInputs;_frame=_frames[Current.CalledGraph!];Current=_frame.Entry;_action=0;continue;
                case StoryBeat.BeatKind.Finish:
                    if(_stack.Count>0){
                        string returned=Current.Outcome;Log("RETURN · "+returned+" (caller continues)");
                        var caller=_stack[^1];_stack.RemoveAt(_stack.Count-1);_frame=caller.Frame;_inputs=caller.Inputs;Current=caller.Call;
                        if(!_frame.Returns.TryGetValue((Current.Id,returned),out int port))throw new InvalidOperationException("Unmapped graph return outcome: "+returned);
                        Next(port);continue;
                    }
                    Outcome=Current.Outcome;State=ExecutionState.Finished;Log((IsPreview?"COMMIT SANDBOX · ":"READY TO CHECKPOINT · ")+"outcome="+Outcome);return;
            }
        }throw new InvalidOperationException("Automatic cycle exceeded 256 steps. Add a dialogue/wait or repair the loop.");}
        catch(Exception error){Error=error.Message;Restore();State=ExecutionState.Faulted;Log("ERROR / ROLLBACK · "+Error);}
    }
    void Restore(){_values.Clear();foreach(var pair in _before)_values[pair.Key]=pair.Value;PendingAction=null;}
    public void Stop(){if(State==ExecutionState.Finished||State==ExecutionState.Stopped)return;Restore();State=ExecutionState.Stopped;Log("STOP / ROLLBACK · sandbox reset to its initial values");}
}
