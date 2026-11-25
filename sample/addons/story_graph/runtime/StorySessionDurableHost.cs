using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
namespace StoryGraphKit;
/// <summary>Local presentation/provider adapter for the same durable driver used by headless hosts.</summary>
internal sealed class StorySessionDurableHost : IStoryDurableHost,IDisposable
{
    readonly StorySession _session;readonly GodotObject[] _providers;readonly IStoryCheckpointBindings _bindings;readonly CancellationTokenSource _cancel=new();
    readonly Dictionary<string,Task> _tasks=new();bool _disposed;
    public StorySessionDurableHost(StorySession session,GodotObject[] providers,IStoryCheckpointBindings bindings){_session=session;_providers=providers;_bindings=bindings;}
    public bool Supports(string command)=>StoryCommandRegistry.Commands.ContainsKey(command);
    public object? Query(StoryCall call,StoryParticipantContext context)=>StoryCommandRegistry.Evaluate(call,_providers,new("",_session.Runner.DurableExecution?.DurableInfo.ExecutionId??"",_session.Runner.Definition?.Id??"",context));
    public string ClockDomain=>"utc";
    public double Now(string clockDomain)=>clockDomain=="utc"?DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()/1000.0:throw new InvalidOperationException("Unsupported clock: "+clockDomain);
    public StoryOperationResult Reconcile(StoryDurableOperation op,StoryParticipantContext context){
        if(!_tasks.TryGetValue(op.Id,out var task)){
            _session.BeforeAction();
            var call=new StoryCall{CommandId=op.Command};var names=call.Arguments.Select(a=>a.Parameter).ToArray();call.Arguments.Clear();
            for(int i=0;i<op.Arguments.Count;i++){var argument=_bindings.Decode(op.Arguments[i]);argument.Parameter=names[i];call.Arguments.Add(argument);}
            task=_session.EffectiveAdapter.ExecuteOperation(op,()=>StoryCommandRegistry.Invoke(call,_providers,_cancel.Token,new(op.Id,_session.Runner.DurableExecution!.DurableInfo.ExecutionId,_session.Runner.DurableExecution.DurableInfo.ScopeId,context)));_tasks.Add(op.Id,task);
        }
        if(!task.IsCompleted)return new(StoryOperationStatus.Suspended,"local-provider");
        task.GetAwaiter().GetResult();return new(StoryOperationStatus.Completed);
    }
    public Task Pending(string id)=>_tasks.TryGetValue(id,out var task)?task:Task.CompletedTask;
    public async Task WaitForDeadline(string clock,double deadline){
        while(true){double remaining=deadline-Now(clock);if(remaining<=0)return;
            await Task.Delay(TimeSpan.FromMilliseconds(Math.Max(1,Math.Ceiling(Math.Min(remaining,86400)*1000))),_cancel.Token);
        }
    }
    public void ConfigurePresentation(StoryPresentationRequest request){request.Audience.Add("local");request.ControlParticipants.Add("local");}
    public StoryPresentationDecision Respond(StoryPresentationRequest request,StoryParticipantResponse response)=>new(response.Participant=="local",response.Participant=="local",response.Choice);
    public void ReleasePresentation(string requestId){}
    public void Dispose(){if(_disposed)return;_disposed=true;_cancel.Cancel();_cancel.Dispose();}
}
internal sealed class StoryAdapterDurableStore : IStoryDurableStore
{
    readonly StoryHostAdapter _adapter;readonly CutsceneDefinition _definition;long _revision;
    public StoryAdapterDurableStore(StoryHostAdapter adapter,CutsceneDefinition definition,long revision=0){_adapter=adapter;_definition=definition;_revision=revision;}
    public StoryVersionedFact Read(string scope,FactDefinition fact)=>_adapter.ReadVersionedFact(fact);
    public void Commit(long expectedRevision,StoryDurableCheckpoint checkpoint,IReadOnlyDictionary<string,long> reads,IReadOnlyDictionary<string,bool> writes){
        if(expectedRevision!=_revision)throw new InvalidOperationException("Concurrent execution checkpoint update.");
        foreach(var pair in reads){var fact=_definition.Graph!.Catalog.Find(pair.Key)??throw new InvalidOperationException("Unknown fact.");if(Read(checkpoint.Scope,fact).Version!=pair.Value)throw new InvalidOperationException("Conflicting fact update: "+pair.Key);}
        _adapter.CommitCheckpoint(_definition,checkpoint,writes);_revision=checkpoint.Revision;
    }
}
