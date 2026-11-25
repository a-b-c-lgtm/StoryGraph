using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using StoryGraphKit;
namespace SignalHouseSample.Examples;

/// <summary>Consumer services; all runner methods execute on one authoritative owner.
/// CheckAndSubscribe must atomically check retained state and register the callback.
/// Callbacks may arrive on another thread and must never reenter the interpreter.</summary>
public interface IReferenceQuestWorld
{
    double CampaignTime {get;}
    bool CheckAndSubscribe(string signal,string operationId,Action completed,out IDisposable? subscription);
    void ReleasePresentation(string requestId);
    void GrantReward(string operationId);
}
public sealed record ReferenceQuestUpdate(StoryDurableInfo Info,StoryPresentationRequest? Presentation){public long Revision=>Info.Revision;public bool Finished=>Info.IsTerminal;}
/// <summary>Reference adapter, not a transport or save implementation. Supply an atomic durable store,
/// authenticated connection mapping, and a publisher that routes only to the persisted audience.</summary>
public sealed class ReferenceQuestHost : IStoryDurableHost
{
    public const string AwaitSignal="Sample.AwaitSignal";
    public const string GrantReward="Sample.GrantReward";
    readonly IReferenceQuestWorld _world;readonly IStoryCheckpointBindings _bindings;
    readonly Func<string,string?> _authenticate;readonly Action<ReferenceQuestUpdate> _publish;
    readonly string[] _party;readonly Dictionary<string,IDisposable> _subscriptions=new();
    readonly ConcurrentQueue<string> _completed=new();long _publishedRevision;bool _detached;
    public StoryDurableRunner Runner {get;}
    public bool HasQueuedCompletions=>!_completed.IsEmpty;
    public ReferenceQuestHost(StoryGraph graph,IStoryCheckpointBindings bindings,IStoryDurableStore store,IReferenceQuestWorld world,
        string execution,string scope,IEnumerable<string> stableParty,Func<string,string?> authenticate,Action<ReferenceQuestUpdate> publish){
        _world=world;_bindings=bindings;_authenticate=authenticate;_publish=publish;_party=stableParty.Distinct().ToArray();
        if(_party.Length==0||_party.Any(string.IsNullOrWhiteSpace))throw new InvalidOperationException("Supply stable eligible participant identities.");
        Runner=new(graph,bindings,store,this,execution,scope,new(){Group="sample.party",Policy="sample.party",PolicyRevision="1"});
        Runner.DurableChanged+=OnDurableChanged;
    }
    // Declaration for authoring/type validation. The durable provider implements it in Reconcile.
    [StoryCallable(AwaitSignal,Help="Wait for an authoritative retained signal.")]
    public static void DeclareAwaitSignal(string signal)=>throw new InvalidOperationException("Use the durable reference host.");
    [StoryCallable(GrantReward,Help="Grant a reward atomically with its operation receipt.")]
    public static void DeclareGrantReward()=>throw new InvalidOperationException("Use the durable reference host.");
    void OnDurableChanged(StoryDurableChange change)=>PublishCurrent();
    public void Start()=>Runner.Start();
    public void RestoreAndResume(StoryDurableCheckpoint checkpoint){Runner.Restore(checkpoint);Runner.Resume();}
    public void Resume()=>Runner.Resume();
    public void PumpCompletions(){
        if(_detached)return;
        for(int budget=0;budget<64&&_completed.TryDequeue(out var operation);budget++)Runner.Complete(operation);
    }
    public bool Reply(string authenticatedConnection,string requestId,string choice=""){
        // Actor identity is derived from the server's connection/session mapping, never the payload.
        string? participant=_authenticate(authenticatedConnection);
        if(string.IsNullOrEmpty(participant)||_detached)return false;
        return Runner.Respond(requestId,new(participant,choice));
    }
    public void PublishCurrent(bool force=false){
        var info=Runner.DurableInfo;if(!info.HasCheckpoint||!force&&info.Revision==_publishedRevision)return;
        var request=!info.IsTerminal&&!info.PresentationCompleted&&info.State is StoryExecution.ExecutionState.Dialogue or StoryExecution.ExecutionState.Choice?Runner.Presentation:null;
        _publish(new(info,request));
        _publishedRevision=info.Revision; // A failed transport publish may be retried without advancing.
    }
    public void Detach(){Runner.Detach();Runner.DurableChanged-=OnDurableChanged;_detached=true;_completed.Clear();}
    public bool Supports(string command)=>command==AwaitSignal||command==GrantReward;
    public object? Query(StoryCall call,StoryParticipantContext context)=>throw new InvalidOperationException("This small example defines no queries.");
    public string ClockDomain=>"campaign";
    public double Now(string clockDomain)=>clockDomain==ClockDomain?_world.CampaignTime:throw new InvalidOperationException("Unknown clock domain.");
    public StoryOperationResult Reconcile(StoryDurableOperation operation,StoryParticipantContext context){
        if(operation.Command==GrantReward){_world.GrantReward(operation.Id);return new(StoryOperationStatus.Completed);}
        if(operation.Command!=AwaitSignal)return new(StoryOperationStatus.Failed,Error:"Unsupported command.");
        if(_subscriptions.ContainsKey(operation.Id))return new(StoryOperationStatus.Suspended,"sample.signal.v1");
        var argument=_bindings.Decode(operation.Arguments.Single());
        if(argument.Kind!=StoryArgument.ValueKind.Text)throw new InvalidOperationException("Signal identity must be text.");
        bool ready=_world.CheckAndSubscribe(argument.Text,operation.Id,()=>_completed.Enqueue(operation.Id),out var subscription);
        if(ready){subscription?.Dispose();return new(StoryOperationStatus.Completed);}
        _subscriptions.Add(operation.Id,subscription??throw new InvalidOperationException("Missing signal subscription."));
        return new(StoryOperationStatus.Suspended,"sample.signal.v1");
    }
    public void ReleaseOperation(StoryDurableOperation operation,bool abandoned){if(_subscriptions.Remove(operation.Id,out var subscription))subscription.Dispose();}
    public void ConfigurePresentation(StoryPresentationRequest request){
        if(request.Context.Policy!="sample.party"||request.Context.PolicyRevision!="1")throw new InvalidOperationException("Unknown presentation policy.");
        request.Audience=_party.ToList();request.ControlParticipants=_party.ToList();
        // This authored policy requires everyone to acknowledge lines; the first member answers choices.
        request.RequiredParticipants=request.Choices.Count==0?_party.ToList():new(){_party[0]};
    }
    public StoryPresentationDecision Respond(StoryPresentationRequest request,StoryParticipantResponse authenticatedResponse){
        if(!request.RequiredParticipants.Contains(authenticatedResponse.Participant))return new(false,false);
        var acknowledgements=request.PolicyState.Length==0?new HashSet<string>():JsonSerializer.Deserialize<HashSet<string>>(request.PolicyState)!;
        if(!acknowledgements.Add(authenticatedResponse.Participant))return new(false,false);
        return new(true,request.RequiredParticipants.All(acknowledgements.Contains),authenticatedResponse.Choice,JsonSerializer.Serialize(acknowledgements));
    }
    public void ReleasePresentation(string requestId)=>_world.ReleasePresentation(requestId);
}
