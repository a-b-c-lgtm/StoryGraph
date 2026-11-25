using Godot;
using System;
using System.Collections.Generic;
using System.Text.Json;
using StoryGraphKit;
using SignalHouseSample.Examples;
namespace StoryGraphSdkTests;
public static class ReferenceHostRegression
{
    sealed class Store : IStoryDurableStore
    {
        public StoryDurableCheckpoint? Saved;public bool Reject;
        public StoryVersionedFact Read(string scope,FactDefinition fact)=>new(fact.DefaultValue,0);
        public void Commit(long expected,StoryDurableCheckpoint checkpoint,IReadOnlyDictionary<string,long> reads,IReadOnlyDictionary<string,bool> writes){
            if(Reject||(Saved?.Revision??0)!=expected||writes.Count!=0)throw new InvalidOperationException("Rejected example checkpoint.");
            Saved=JsonSerializer.Deserialize<StoryDurableCheckpoint>(JsonSerializer.Serialize(checkpoint));
        }
    }
    sealed class World : IReferenceQuestWorld
    {
        sealed class Lease : IDisposable {readonly Action _release;bool _disposed;public Lease(Action release)=>_release=release;public void Dispose(){if(_disposed)return;_disposed=true;_release();}}
        public double CampaignTime=>0;public int Subscriptions;public Action? Signal;
        public bool CheckAndSubscribe(string signal,string operation,Action completed,out IDisposable? subscription){Subscriptions++;Signal=completed;subscription=new Lease(()=>{Subscriptions--;Signal=null;});return false;}
        public void ReleasePresentation(string requestId){}
        public void GrantReward(string operationId)=>throw new InvalidOperationException("This fixture does not grant rewards.");
    }
    public static void Run(Action<bool,string> check){
        var speaker=new CharacterDefinition{Id="example.speaker",DisplayName="Speaker"};
        var call=new StoryCall{CommandId=ReferenceQuestHost.AwaitSignal};call.Arguments[0].Text="ready";
        var graph=new StoryGraph{Title="Reference host",Catalog=new(),Cast=new(){speaker},Beats=new(){new(){Id="entry",Kind=StoryBeat.BeatKind.Entry},new(){Id="wait",Kind=StoryBeat.BeatKind.Actions,Actions=new(){new(){Kind=StoryAction.ActionKind.CallCommand,Call=call}}},new(){Id="line",Kind=StoryBeat.BeatKind.Dialogue,Character=speaker,Text="Ready together"},new(){Id="finish",Kind=StoryBeat.BeatKind.Finish}},Links=new(){new(){From="entry",To="wait"},new(){From="wait",To="line"},new(){From="line",To="finish"}}};
        var codec=new StoryResourceCheckpointBindings(r=>"reference.graph",id=>graph);var store=new Store();var world=new World();int publications=0;bool publicationsPersisted=true;
        ReferenceQuestHost Create(Store saved,World events)=>new(graph,codec,saved,events,"reference","campaign",new[]{"a","b"},connection=>connection=="connection-a"?"a":connection=="connection-b"?"b":null,update=>{publicationsPersisted&=saved.Saved?.Revision==update.Revision;publications++;});
        var host=Create(store,world);host.Start();check(publications==1,"Reference host publishes a coalesced durable change without manual polling");world.Signal!();check(host.Runner.Execution.State==StoryExecution.ExecutionState.ExternalWait&&host.HasQueuedCompletions,"Reference host queues event completion outside provider dispatch");host.PumpCompletions();
        string request=host.Runner.Presentation!.Id;check(world.Subscriptions==0,"Completed operations release their subscription");
        int before=publications;check(!host.Reply("untrusted",request)&&publications==before,"Unauthenticated participant replies cannot advance or publish");
        check(host.Reply("connection-a",request)&&!host.Reply("connection-a",request)&&host.Runner.Active,"Server identity mapping and persisted acknowledgement state reject duplicate participants");
        check(host.Reply("connection-b",request)&&!host.Runner.Active,"Required participants resolve one authoritative presentation outcome");
        var detachedWorld=new World();var detached=Create(new(),detachedWorld);detached.Start();detached.Detach();check(detachedWorld.Subscriptions==0&&!detached.Runner.LastDurable!.Abandoned,"Scene detach cleans subscriptions while preserving the quest");
        var retryStore=new Store();var retryWorld=new World();bool rejectPublish=true;int delivered=0;
        var retry=new ReferenceQuestHost(graph,codec,retryStore,retryWorld,"reference","campaign",new[]{"a"},_=>"a",_=>{if(rejectPublish)throw new InvalidOperationException("Transport offline");delivered++;});
        retry.Start();check(retry.Runner.Active&&retry.Runner.LastNotificationError!=null&&delivered==0,"Transport failure is observable without freezing the authoritative quest");
        rejectPublish=false;retry.PublishCurrent();retry.PublishCurrent();check(delivered==1,"Failed transport publication can retry the latest revision without duplicate successful publication");retry.Detach();
        check(publicationsPersisted,"Reference host publishes only after checkpoint persistence");
        var failedStore=new Store{Reject=true};var failed=Create(failedStore,new());before=publications;try{failed.Start();throw new Exception("Expected persistence failure.");}catch(InvalidOperationException){}check(publications==before,"Failed persistence never publishes a new request");
    }
}
