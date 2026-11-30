using System;
using System.Collections.Generic;
using System.Linq;
namespace StoryGraphKit;

/// <summary>Single-owner synchronous durable driver of StoryExecution. It never owns a scene or transport.
/// A failed save/provider call freezes this instance; restore LastDurable with a new runner to recover.</summary>
public sealed class StoryDurableRunner : IStoryEffects
{
    readonly StoryGraph _graph;readonly IStoryCheckpointBindings _bindings;readonly IStoryDurableStore _store;readonly IStoryDurableHost _host;
    readonly Dictionary<string,long> _reads=new();readonly Dictionary<string,bool> _writes=new();
    StoryDurableCheckpoint _checkpoint;StoryDurableCheckpoint? _last;bool _entered,_frozen,_notifying,_startingInStages;
    StoryDurableChangeKind? _pendingChange;
    /// <summary>Coalesced on the execution owner after the current driver call unwinds. Queue commands from handlers.</summary>
    public event Action<StoryDurableChange>? DurableChanged;
    /// <summary>Observer failures are isolated from persistence and execution; diagnostic observers are isolated too.</summary>
    public event Action<Exception>? NotificationFailed;
    public Exception? LastNotificationError {get;private set;}
    public StoryDurableInfo DurableInfo {get;private set;}
    public StoryExecution Execution {get;private set;}
    WeakReference<Diagnostics.StoryProfiler>? _profile;
    long _profileWaitStarted;
    internal bool ProfileExecuting => _entered;
    internal void ObserveProfile()
    {
        if (Diagnostics.StoryProfiler.Current is not {} profiler ||
            _profile != null && _profile.TryGetTarget(out var previous) && previous == profiler) return;
        _profile = new(profiler);
        _profileWaitStarted = 0;
        profiler.ObserveRunner(this, Execution.ProfileSources);
    }
    void ProfileWait()
    {
        if (Diagnostics.StoryProfiler.Current != null && _profileWaitStarted == 0)
            _profileWaitStarted = System.Diagnostics.Stopwatch.GetTimestamp();
    }

    void ProfileWaitCompleted()
    {
        if (_profileWaitStarted == 0) return;
        Diagnostics.StoryProfiler.Current?.RecordWait(_graph, _checkpoint.Execution, _profileWaitStarted);
        _profileWaitStarted = 0;
    }

    public string Error {get;private set;}="";
    public bool AttachChoices {get;set;}
    public StoryDurableCheckpoint? LastDurable=>_last?.Copy();
    public StoryPresentationRequest? Presentation=>_last?.Presentation?.Copy();
    public StoryDurableOperation? Operation=>_last?.Operation?.Copy();
    public string LastResult=>_checkpoint.LastResult;
    public bool Active=>!_frozen&&!_checkpoint.Abandoned&&Execution.State!=StoryExecution.ExecutionState.Finished;
    public StoryDurableRunner(StoryGraph graph,IStoryCheckpointBindings bindings,IStoryDurableStore store,IStoryDurableHost host,string execution,string scope,StoryParticipantContext? context=null,IEnumerable<StoryInputValue>? inputs=null)
    {
        if(string.IsNullOrWhiteSpace(execution)||string.IsNullOrWhiteSpace(scope))throw new InvalidOperationException("Durable execution and scope identities are required.");
        _graph=graph;_bindings=bindings;_store=store;_host=host;
        // Keep the identities already verified during durable validation for this snapshot only.
        Dictionary<StoryGraph, (string Id, string Revision)> content;
        using (Diagnostics.StoryProfiler.Measure("durable validation", graph, execution))
            content=Validate(graph,bindings,host,inputs??Array.Empty<StoryInputValue>());
        _checkpoint=new(){Execution=execution,Scope=scope,Context=context?.Copy()??new()};
        DurableInfo=new(execution,scope,0,StoryExecution.ExecutionState.Stopped,"",false,"","",null,"",null,false);
        using (Diagnostics.StoryProfiler.Measure("execution preparation", graph, execution))
        {
            Execution=Create(inputs, content);
            Execution.ProfileExecution=execution;
            Execution.PinCheckpointContent(bindings, content);
        }
        ObserveProfile();
    }
    public static StoryDurableRunner FromCheckpoint(StoryGraph graph,IStoryCheckpointBindings bindings,IStoryDurableStore store,IStoryDurableHost host,StoryDurableCheckpoint checkpoint){
        var root=checkpoint.Interpreter.Stack.FirstOrDefault()??checkpoint.Interpreter.Current;
        var inputs=graph.Inputs.Select(input=>new StoryInputValue{Input=input,Value=bindings.Decode(root.Inputs.TryGetValue(input.Name,out var value)?value:throw new InvalidOperationException("Missing saved root input: "+input.Name))}).ToArray();
        var runner=new StoryDurableRunner(graph,bindings,store,host,checkpoint.Execution,checkpoint.Scope,checkpoint.Context,inputs);runner.Restore(checkpoint);return runner;
    }
    static Dictionary<StoryGraph, (string Id, string Revision)> Validate(StoryGraph graph,
        IStoryCheckpointBindings bindings, IStoryDurableHost host, IEnumerable<StoryInputValue> inputs)
    {
        var ids = new HashSet<string>();
        var content = new Dictionary<StoryGraph, (string Id, string Revision)>();
        foreach(var member in StoryGraphCalls.Graphs(graph)){
            string id = bindings.GraphId(member);
            if (string.IsNullOrWhiteSpace(id) || !ids.Add(id))
                throw new InvalidOperationException("Graphs require unique stable identities and content revisions.");
            string revision = bindings.Revision(member);
            if (string.IsNullOrWhiteSpace(revision))
                throw new InvalidOperationException("Graphs require unique stable identities and content revisions.");
            content.Add(member, (id, revision));
            if(member.Inputs.Select(i=>i.Name).Distinct().Count()!=member.Inputs.Count)throw new InvalidOperationException("Durable input names must be unique.");
            foreach(var input in member.Inputs)if(input.DefaultValue!=null&&input.DefaultValue.Input==null)bindings.Decode(bindings.Encode(input.DefaultValue));
            foreach(var beat in member.Beats){
                foreach(var pair in beat.InputValues)if(pair.Value.Input==null)bindings.Decode(bindings.Encode(pair.Value));
                foreach(var action in beat.Actions){
                    if(action.Kind==StoryAction.ActionKind.SetFact)continue;
                    if(!action.AwaitCompletion)throw new InvalidOperationException("Durable actions must be awaited: "+beat.Id);
                    if(action.Kind==StoryAction.ActionKind.Wait&&(!double.IsFinite(action.Seconds)||action.Seconds<0))throw new InvalidOperationException("Invalid durable timer: "+beat.Id);
                    if(action.Call is {} call){if(!host.Supports(call.CommandId))throw new InvalidOperationException("Command has no durable provider: "+call.CommandId);foreach(var argument in call.Arguments)if(argument.Input==null)bindings.Decode(bindings.Encode(argument));}
                }
            }
        }
        foreach(var input in inputs)if(input.Value.Input==null)bindings.Decode(bindings.Encode(input.Value));
        return content;
    }
    StoryExecution Create(IEnumerable<StoryInputValue>? inputs, IReadOnlyDictionary<StoryGraph, (string Id, string Revision)> content) =>
        new(_graph,this,Read,(f,v)=>{Read(f);_writes[f.Id]=v;},call=>_host.Query(call,_checkpoint.Context?.Copy()!),
            pauseAtConditions:false,inputs:inputs,content:content,
            allowCertificate: _bindings is StoryResourceCheckpointBindings { UsesExportedRevisions: true });
    bool Read(FactDefinition fact){if(_writes.TryGetValue(fact.Id,out var value))return value;var read=_store.Read(_checkpoint.Scope,fact);if(_reads.TryGetValue(fact.Id,out var version)&&version!=read.Version)throw new InvalidOperationException("Fact changed during execution segment: "+fact.Id);_reads[fact.Id]=read.Version;return read.Value;}
    void IStoryEffects.Call(StoryAction action){} // Dispatch occurs only after the interpreter suspends and intent is saved.
    internal void CheckNotificationAccess(){if(_notifying)throw new InvalidOperationException("Queue commands on the execution owner after notification delivery.");}
    void Guard(Action work, bool startupStep = false){
        CheckNotificationAccess();
        if (_startingInStages && !startupStep) throw new InvalidOperationException("Durable startup has not finished.");
        if(_entered)throw new InvalidOperationException("Queue completions on the execution owner; reentrant delivery is unsupported.");
        if(_frozen)throw new InvalidOperationException("Execution is frozen; restore its last durable checkpoint. "+Error);
        ObserveProfile();
        _entered=true;
        try{work();}catch(Exception e){_frozen=true;Error=e.Message;throw;}
        finally
        {
            _entered = false;
            using (Diagnostics.StoryActivationTrace.Enter("dispatch durable notification")) DeliverChange();
        }
    }
    void CaptureDurableInfo(StoryDurableChangeKind kind){
        var saved=_last!;var operation=saved.Operation;var request=saved.Presentation;
        DurableInfo=new(saved.Execution,saved.Scope,saved.Revision,saved.Interpreter.State,request?.Id??"",request?.Completed??false,
            operation?.Id??"",operation?.Command??"",operation?.Status,operation?.Clock??"",string.IsNullOrEmpty(operation?.Clock)?null:operation.Deadline,saved.Abandoned);
        _pendingChange=kind;
    }
    void DeliverChange(){
        if(_pendingChange is not {} kind)return;
        _pendingChange=null;var change=new StoryDurableChange(DurableInfo,kind);_notifying=true;
        try{if(DurableChanged is {} subscribers)foreach(Action<StoryDurableChange> observer in subscribers.GetInvocationList()){
            try{observer(change);}catch(Exception error){ReportNotificationFailure(error);}
        }}finally{_notifying=false;}
    }
    internal void ReportNotificationFailure(Exception error){
        LastNotificationError=error;
        if(NotificationFailed is {} subscribers)foreach(Action<Exception> observer in subscribers.GetInvocationList())try{observer(error);}catch(Exception diagnosticError){LastNotificationError=diagnosticError;}
    }
    void Save()
    {
        if (Execution.State == StoryExecution.ExecutionState.Faulted) throw new InvalidOperationException(Execution.Error);
        long previous = _checkpoint.Revision;
        StoryDurableCheckpoint next, forStore;
        using (Diagnostics.StoryProfiler.Measure("checkpoint encoding", _graph, _checkpoint.Execution))
        {
            var interpreter = Execution.CaptureCheckpoint(_bindings, shareRevisions: true);
            next = _checkpoint.CopyWithInterpreter(interpreter, previous + 1);
            forStore = next.Copy();
        }
        using (Diagnostics.StoryProfiler.Measure("host persistence", _graph, _checkpoint.Execution))
            _store.Commit(previous, forStore, new Dictionary<string,long>(_reads), new Dictionary<string,bool>(_writes));

        // The store owns forStore. The candidate is private and remains
        // untouched by future updates to the working envelopes.
        using (Diagnostics.StoryActivationTrace.Enter("publish committed checkpoint"))
        {
            _last = next;
            _checkpoint.Revision = next.Revision;
            CaptureDurableInfo(StoryDurableChangeKind.Committed);
            _reads.Clear();
            _writes.Clear();
        }
    }
    public void Start() => Guard(() =>
    {
        using (Diagnostics.StoryActivationTrace.Enter("start interpreter")) Execution.Start();
        using (Diagnostics.StoryActivationTrace.Enter("durable drive and dispatch")) Drive();
    });

    internal void BeginStagedStart() => Guard(() =>
    {
        Execution.Start();
        _startingInStages = true;
    });

    internal void PrepareStagedPresentation() => Guard(() =>
    {
        if (Execution.State is StoryExecution.ExecutionState.Dialogue or StoryExecution.ExecutionState.Choice)
            PreparePresentation();
    }, startupStep: true);

    internal void FinishStagedStart() => Guard(() =>
    {
        if (_checkpoint.Presentation != null) Save();
        else Drive();
        _startingInStages = false;
    }, startupStep: true);

    public void Restore(StoryDurableCheckpoint checkpoint)=>Guard(()=>{
        if(checkpoint.Version!=1||checkpoint.Execution!=_checkpoint.Execution||checkpoint.Scope!=_checkpoint.Scope||checkpoint.Revision<1)throw new InvalidOperationException("Checkpoint identity/version mismatch.");
        if(checkpoint.Operation is {} pending && !double.IsFinite(pending.Deadline))throw new InvalidOperationException("Pending operation deadline is nonfinite.");
        var saved=checkpoint.Copy();Execution.RestoreCheckpoint(saved.Interpreter,_bindings);
        if((Execution.State==StoryExecution.ExecutionState.ExternalWait)!=(saved.Operation!=null)||((Execution.State is StoryExecution.ExecutionState.Dialogue or StoryExecution.ExecutionState.Choice)!=(saved.Presentation!=null)))throw new InvalidOperationException("Checkpoint suspension envelope is inconsistent.");
        if(saved.Operation is {} operation){
            var action=Execution.ActiveAction!;string command=action.Call?.CommandId??"$timer";
            if(operation.Id!=saved.Execution+":"+saved.Sequence||operation.Command!=command||!Enum.IsDefined(operation.Status)||!(action.Call?.Arguments.Select(argument => _bindings.Encode(argument.Copy()))??Enumerable.Empty<string>()).SequenceEqual(operation.Arguments)||command=="$timer"&&(string.IsNullOrEmpty(operation.Clock)||!double.IsFinite(operation.Deadline)))throw new InvalidOperationException("Pending operation does not match checkpoint graph/beat.");
        }
        if(saved.Presentation is {} request&&(request.Id!=saved.Execution+":"+saved.Sequence||request.Execution!=saved.Execution||request.Scope!=saved.Scope))throw new InvalidOperationException("Presentation request identity does not match checkpoint.");
        _checkpoint=saved.CopyWithInterpreter(new(), saved.Revision);_last=saved;CaptureDurableInfo(StoryDurableChangeKind.Restored); // Restore validates only; explicit Resume reattaches providers/presentation.
    });
    public void Resume()=>Guard(Drive);
    string NextId()=>_checkpoint.Execution+":"+(++_checkpoint.Sequence).ToString(System.Globalization.CultureInfo.InvariantCulture);
    void Drive(){
        if(_checkpoint.Abandoned)return;
        for(int turns=0;turns<256;turns++){
            switch(Execution.State){
                case StoryExecution.ExecutionState.ExternalWait:
                    if(_checkpoint.Operation==null){
                        var action=Execution.ActiveAction!;var op=new StoryDurableOperation{Id=NextId(),Command=action.Call?.CommandId??"$timer",Arguments=action.Call?.Arguments.Select(argument => _bindings.Encode(argument.Copy())).ToList()??new()};
                        if(action.Kind==StoryAction.ActionKind.Wait){op.Clock=_host.ClockDomain;op.Deadline=_host.Now(op.Clock)+action.Seconds;if(string.IsNullOrEmpty(op.Clock)||!double.IsFinite(op.Deadline))throw new InvalidOperationException("A durable timer requires a valid clock/deadline.");}
                        _checkpoint.Operation=op;Save();
                    }
                    var pending=_checkpoint.Operation;
                    if(pending.Status==StoryOperationStatus.Failed)throw new InvalidOperationException("Operation "+pending.Id+": "+pending.Error);
                    if(pending.Status!=StoryOperationStatus.Completed){
                        StoryOperationResult result;
                        using (Diagnostics.StoryProfiler.Measure("host operation", _graph, _checkpoint.Execution))
                            result=pending.Command=="$timer"?new StoryOperationResult(_host.Now(pending.Clock)>=pending.Deadline?StoryOperationStatus.Completed:StoryOperationStatus.Suspended):_host.Reconcile(pending.Copy(),_checkpoint.Context?.Copy()!);
                        // An SDK timer has no provider work or fact changes while it waits.
                        if (pending.Command == "$timer" && pending.Status == StoryOperationStatus.Suspended &&
                            result.Status == StoryOperationStatus.Suspended)
                        {
                            ProfileWait();
                            return;
                        }
                        pending.Status=result.Status;pending.Descriptor=result.Descriptor;pending.Result=result.Result;pending.Error=result.Error;Save();pending=_checkpoint.Operation!;
                        if(pending.Status==StoryOperationStatus.Failed)throw new InvalidOperationException("Operation "+pending.Id+": "+pending.Error);
                        if (pending.Status == StoryOperationStatus.Suspended) { ProfileWait(); return; }
                    }
                    ProfileWaitCompleted();
                    _host.ReleaseOperation(pending.Copy(),false);_checkpoint.LastResult=pending.Result;_checkpoint.Operation=null;Execution.Advance();continue;
                case StoryExecution.ExecutionState.Dialogue:case StoryExecution.ExecutionState.Choice:
                    if (_checkpoint.Presentation == null)
                    {
                        using (Diagnostics.StoryActivationTrace.Enter("build presentation request")) PreparePresentation();
                        using (Diagnostics.StoryActivationTrace.Enter("checkpoint save dispatch")) Save();
                    }
                    var presentation = _checkpoint.Presentation!;
                    if (!presentation.Completed) return;
                    int choice = -1;
                    if(presentation.Choices.Count>0){if(Execution.State==StoryExecution.ExecutionState.Dialogue)Execution.Advance();choice=Execution.ActiveBeat.Choices.ToList().FindIndex(c=>c.Id==presentation.Choice);if(choice<0||!Execution.ChoiceAllowed(choice))throw new InvalidOperationException("Saved choice is no longer eligible: "+presentation.Id);}
                    _host.ReleasePresentation(presentation.Id);_checkpoint.Presentation=null;Execution.Advance(choice);continue;
                case StoryExecution.ExecutionState.Finished:Save();return;
                default:throw new InvalidOperationException("Durable execution cannot continue: "+Execution.State+" "+Execution.Error);
            }
        }
        throw new InvalidOperationException("Durable continuation exceeded 256 immediate operations; add a suspension.");
    }
    void PreparePresentation()
    {
        var beat = Execution.ActiveBeat;
        var request = new StoryPresentationRequest
        {
            Id = NextId(), Execution = _checkpoint.Execution, Scope = _checkpoint.Scope,
            Speaker = beat.Character?.Id ?? "", Context = _checkpoint.Context?.Copy()!,
        };
        using (Diagnostics.StoryActivationTrace.Enter("render dialogue text"))
            request.Text = Execution.State == StoryExecution.ExecutionState.Dialogue ? Execution.RenderText() : "";
        var choiceBeat = Execution.State == StoryExecution.ExecutionState.Choice ? beat
            : AttachChoices ? Execution.FindFollowingChoice() : null;
        if (choiceBeat != null)
            request.Choices = choiceBeat.Choices.Select(choice => new StoryDurableChoice(choice.Id, choice.Text,
                choice.Condition == null || Execution.Read(choice.Condition) == choice.Expected)).ToList();
        using (Diagnostics.StoryActivationTrace.Enter("configure presentation audience")) _host.ConfigurePresentation(request);
        // The host can retain the request and any lists it assigned.
        using (Diagnostics.StoryActivationTrace.Enter("copy presentation request")) _checkpoint.Presentation = request.Copy();
    }

    public bool Complete(string operationId,string result=""){
        CheckNotificationAccess();
        if(_frozen||_checkpoint.Abandoned||_checkpoint.Operation is not {} op||op.Id!=operationId||op.Status!=StoryOperationStatus.Suspended)return false;
        Guard(()=>{op.Status=StoryOperationStatus.Completed;op.Result=result;Save();Drive();});return true;
    }
    public bool Respond(string requestId,StoryParticipantResponse response){
        CheckNotificationAccess();
        if(_frozen||_startingInStages||_checkpoint.Abandoned||_checkpoint.Presentation is not {} request||request.Id!=requestId||request.Completed)return false;
        bool accepted=false;Guard(()=>{
            if(request.Choices.Count>0){var beat=Execution.State==StoryExecution.ExecutionState.Choice?Execution.ActiveBeat:Execution.FindFollowingChoice();if(beat==null)return;var choice=beat.Choices.FirstOrDefault(c=>c.Id==response.Choice);if(choice==null||!request.Choices.Any(c=>c.Id==response.Choice&&c.Available)||choice.Condition!=null&&Execution.Read(choice.Condition)!=choice.Expected)return;}
            var decision=_host.Respond(request.Copy(),response);if(!decision.Accepted)return;
            if(decision.Completed&&request.Choices.Count>0&&!request.Choices.Any(c=>c.Id==decision.Choice&&c.Available))throw new InvalidOperationException("Presentation policy returned an unavailable choice.");
            accepted=true;request.PolicyState=decision.PolicyState;request.Completed=decision.Completed;request.Choice=decision.Choice;Save();if(decision.Completed)Drive();
        });if(!accepted)_reads.Clear();return accepted;
    }
    /// <summary>Release only presentation capture. Quest progress and its durable request survive.</summary>
    public void ReleasePresentation(){CheckNotificationAccess();if(_checkpoint.Presentation is {} request)_host.ReleasePresentation(request.Id);}
    public void Detach(){
        CheckNotificationAccess();
        if(_entered)throw new InvalidOperationException("Queue detach on the execution owner.");
        if(_checkpoint.Operation is {} operation)_host.ReleaseOperation(operation.Copy(),false);
        ReleasePresentation();_frozen=true;Error="Execution detached; restore its saved continuation to resume.";
    }
    public void Abandon()=>Guard(()=>{_checkpoint.Abandoned=true;Save();if(_checkpoint.Operation is {} operation)_host.ReleaseOperation(operation.Copy(),true);ReleasePresentation();});
}
