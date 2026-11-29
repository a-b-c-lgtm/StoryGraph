using System;
using System.Collections.Generic;
using System.Linq;
namespace StoryGraphKit;

/// <summary>Consumer codecs must use stable identities and reject unsupported values without effects.</summary>
public interface IStoryCheckpointBindings
{
    string GraphId(StoryGraph graph);
    /// <summary>Return a stable content revision that changes when executable graph content changes.</summary>
    string Revision(StoryGraph graph);
    string Encode(StoryArgument argument);
    StoryArgument Decode(string value);
}
public sealed class StoryExecutionCheckpoint
{
    public int Version {get;set;}=1;
    public Dictionary<string,string> Revisions {get;set;}=new();
    public List<StoryCheckpointFrame> Stack {get;set;}=new();
    public StoryCheckpointFrame Current {get;set;}=new();
    public int NextAction {get;set;}
    public long OperationSequence {get;set;}
    public StoryExecution.ExecutionState State {get;set;}
    public Dictionary<string,bool> Values {get;set;}=new();
    public string Outcome {get;set;}="";

    internal StoryExecutionCheckpoint Copy()
    {
        var copy = (StoryExecutionCheckpoint)MemberwiseClone();
        copy.Revisions = Revisions == null ? null! : new(Revisions);
        copy.Stack = Stack?.Select(frame => frame?.Copy()!).ToList()!;
        copy.Current = Current?.Copy()!;
        copy.Values = Values == null ? null! : new(Values);
        return copy;
    }
}
public sealed class StoryCheckpointFrame
{
    public string Graph {get;set;}="";
    public string Beat {get;set;}="";
    public Dictionary<string,string> Inputs {get;set;}=new();

    internal StoryCheckpointFrame Copy()
    {
        var copy = (StoryCheckpointFrame)MemberwiseClone();
        copy.Inputs = Inputs == null ? null! : new(Inputs);
        return copy;
    }
}
public sealed partial class StoryExecution
{
    readonly Dictionary<StoryGraph,string> _checkpointIds=new();
    readonly Dictionary<string,string> _checkpointRevisions=new();
    readonly Dictionary<StoryInput,string> _checkpointInputNames=new();
    internal void PinCheckpointContent(IStoryCheckpointBindings bindings,
        IReadOnlyDictionary<StoryGraph, (string Id, string Revision)>? content = null)
    {
        if (_checkpointIds.Count > 0) return;
        foreach (var (copy, source) in _sources)
        {
            var (id, revision) = content == null ? (bindings.GraphId(source), bindings.Revision(source)) : content[source];
            _checkpointIds.Add(copy, id);
            _checkpointRevisions.Add(id, revision);
            foreach (var input in copy.Inputs) _checkpointInputNames.TryAdd(input, input.Name);
        }
    }
    public StoryExecutionCheckpoint CaptureCheckpoint(IStoryCheckpointBindings bindings) =>
        CaptureCheckpoint(bindings, shareRevisions: false);

    // Pinned revisions are private and never change. Only runner-owned
    // checkpoints may share them. Store and public copies own their dictionaries.
    internal StoryExecutionCheckpoint CaptureCheckpoint(IStoryCheckpointBindings bindings, bool shareRevisions)
    {
        if(!_started||State is ExecutionState.Stopped or ExecutionState.Faulted)throw new InvalidOperationException("Checkpoint requires a suspended or completed execution.");
        PinCheckpointContent(bindings);
        StoryCheckpointFrame Capture(Frame frame,StoryBeat beat,Dictionary<StoryInput,StoryArgument> inputs)=>new(){Graph=_checkpointIds[frame.Graph],Beat=beat.Id,Inputs=inputs.ToDictionary(p=>_checkpointInputNames[p.Key],p=>bindings.Encode(p.Value))};
        return new(){Revisions=shareRevisions?_checkpointRevisions:new(_checkpointRevisions),Stack=_stack.Select(f=>Capture(f.Frame,f.Call,f.Inputs)).ToList(),Current=Capture(_frame,Current,_inputs),NextAction=_action,OperationSequence=OperationSequence,State=State,Values=new(_values),Outcome=Outcome};
    }
    /// <summary>Validates the entire checkpoint before replacing state; never dispatches effects.</summary>
    public void RestoreCheckpoint(StoryExecutionCheckpoint checkpoint,IStoryCheckpointBindings bindings)
    {
        if(_started)throw new InvalidOperationException("Restore requires a fresh execution.");
        if(checkpoint.Version!=1)throw new InvalidOperationException("Unsupported execution checkpoint version.");
        bool pinned = _checkpointIds.Count != 0;
        var frames=_frames.Values.ToDictionary(f=>pinned ? _checkpointIds[f.Graph] : bindings.GraphId(_sources[f.Graph]));
        if(checkpoint.Revisions.Count!=frames.Count||checkpoint.Revisions.Any(p=>!frames.TryGetValue(p.Key,out var f)||(pinned ? _checkpointRevisions[p.Key] : bindings.Revision(_sources[f.Graph]))!=p.Value))throw new InvalidOperationException("Graph closure revision mismatch ("+string.Join(", ",checkpoint.Revisions.Keys)+") at "+checkpoint.Current.Graph+"/"+checkpoint.Current.Beat+"; migrate the checkpoint or restore compatible content.");
        (Frame Frame,StoryBeat Beat,Dictionary<StoryInput,StoryArgument> Inputs) Decode(StoryCheckpointFrame saved){
            if(!frames.TryGetValue(saved.Graph,out var frame)||!frame.Beats.TryGetValue(saved.Beat,out var beat))throw new InvalidOperationException($"Unknown checkpoint graph/beat: {saved.Graph}/{saved.Beat}");
            if(saved.Inputs.Count!=frame.Graph.Inputs.Count)throw new InvalidOperationException("Checkpoint input bindings changed: "+saved.Graph);
            var inputs=new Dictionary<StoryInput,StoryArgument>();
            foreach(var input in frame.Graph.Inputs){if(!saved.Inputs.TryGetValue(input.Name,out var encoded))throw new InvalidOperationException("Missing checkpoint input: "+input.Name);var value=bindings.Decode(encoded);if(value.Input!=null||!input.Accepts(value))throw new InvalidOperationException("Invalid checkpoint input: "+input.Name);inputs.Add(input,value);}
            return(frame,beat,inputs);
        }
        var current=Decode(checkpoint.Current);var stack=checkpoint.Stack.Select(Decode).ToArray();
        if(stack.Length>StoryGraphCalls.MaxDepth||stack.Any(f=>f.Beat.Kind!=StoryBeat.BeatKind.CallGraph))throw new InvalidOperationException("Invalid checkpoint call stack.");
        var root=_frames.Keys.First();var expected=root;
        foreach(var frame in stack){if(frame.Frame.Graph!=expected)throw new InvalidOperationException("Disconnected checkpoint stack.");expected=frame.Beat.CalledGraph!;}
        if(current.Frame.Graph!=expected)throw new InvalidOperationException("Checkpoint current graph does not match caller.");
        if(checkpoint.Values.Count!=_values.Count||checkpoint.Values.Keys.Any(k=>!_values.ContainsKey(k)))throw new InvalidOperationException("Unknown checkpoint facts.");
        if(checkpoint.NextAction<0||checkpoint.NextAction>current.Beat.Actions.Count||current.Beat.Kind!=StoryBeat.BeatKind.Actions&&checkpoint.NextAction!=0)throw new InvalidOperationException("Invalid checkpoint action cursor.");
        bool valid=checkpoint.State switch{ExecutionState.Dialogue=>current.Beat.Kind==StoryBeat.BeatKind.Dialogue,ExecutionState.Choice=>current.Beat.Kind==StoryBeat.BeatKind.Choice,ExecutionState.Condition=>InteractivePreview&&current.Beat.Kind==StoryBeat.BeatKind.Condition,ExecutionState.ExternalWait=>current.Beat.Kind==StoryBeat.BeatKind.Actions&&checkpoint.NextAction>0&&current.Beat.Actions[checkpoint.NextAction-1].AwaitCompletion&&current.Beat.Actions[checkpoint.NextAction-1].Kind!=StoryAction.ActionKind.SetFact,ExecutionState.Finished=>current.Beat.Kind==StoryBeat.BeatKind.Finish&&stack.Length==0&&checkpoint.Outcome==current.Beat.Outcome,_=>false};
        if(!valid)throw new InvalidOperationException("Checkpoint suspension does not match graph/beat.");
        _frame=current.Frame;_current=current.Beat;_inputs=current.Inputs;_action=checkpoint.NextAction;
        foreach(var frame in stack)_stack.Add((frame.Frame,frame.Beat,frame.Inputs));
        _values.Clear();_before.Clear();foreach(var pair in checkpoint.Values){_values.Add(pair.Key,pair.Value);_before.Add(pair.Key,pair.Value);}
        State=checkpoint.State;Outcome=checkpoint.Outcome;OperationSequence=checkpoint.OperationSequence;_started=true;
        if(State==ExecutionState.ExternalWait){var action=_current.Actions[_action-1];_pendingAction=action.Kind==StoryAction.ActionKind.CallCommand?new(){Kind=action.Kind,Call=ResolveCall(action.Call!),AwaitCompletion=true}:action;}
        Log("RESTORED CHECKPOINT · "+State);
    }
}
