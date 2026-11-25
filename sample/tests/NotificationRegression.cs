using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using StoryGraphKit;
namespace StoryGraphSdkTests;
public static class NotificationRegression
{
    sealed class Store : IStoryDurableStore
    {
        public StoryDurableCheckpoint? Saved;public int Commits;public bool Reject;
        public StoryVersionedFact Read(string scope,FactDefinition fact)=>new(false,0);
        public void Commit(long expected,StoryDurableCheckpoint checkpoint,IReadOnlyDictionary<string,long> reads,IReadOnlyDictionary<string,bool> writes){
            if(Reject)throw new InvalidOperationException("Injected notification save failure");
            if((Saved?.Revision??0)!=expected)throw new InvalidOperationException("Revision conflict");
            Saved=JsonSerializer.Deserialize<StoryDurableCheckpoint>(JsonSerializer.Serialize(checkpoint));Commits++;
        }
    }
    sealed class Host : IStoryDurableHost
    {
        public bool Ready,Fail;public int Calls;
        public bool Supports(string command)=>command=="Fixture.Effect";
        public object? Query(StoryCall call,StoryParticipantContext context)=>null;
        public StoryOperationResult Reconcile(StoryDurableOperation operation,StoryParticipantContext context){Calls++;if(Fail)throw new InvalidOperationException("Injected provider failure");return new(Ready?StoryOperationStatus.Completed:StoryOperationStatus.Suspended);}
        public string ClockDomain=>"campaign";public double Now(string clock)=>10;
        public void ConfigurePresentation(StoryPresentationRequest request){}
        public StoryPresentationDecision Respond(StoryPresentationRequest request,StoryParticipantResponse response)=>new(true,true,response.Choice);
        public void ReleasePresentation(string requestId){}
    }
    static bool Rejects(Action action){try{action();return false;}catch(InvalidOperationException){return true;}}
    public static void Run(Action<bool,string> check){
        var actor=new CharacterDefinition{Id="notifications.speaker",DisplayName="Speaker"};
        StoryAction Effect()=>new(){Kind=StoryAction.ActionKind.CallCommand,Call=new(){CommandId="Fixture.Effect"}};
        StoryGraph Graph(bool dialogue,params StoryAction[] actions)=>new(){Title="Notifications",Catalog=new(),Cast=new(){actor},Beats=new(){new(){Id="entry",Kind=StoryBeat.BeatKind.Entry},new(){Id="actions",Kind=StoryBeat.BeatKind.Actions,Actions=new(actions)},new(){Id="line",Kind=dialogue?StoryBeat.BeatKind.Dialogue:StoryBeat.BeatKind.Relay,Character=actor,Text="Persist first"},new(){Id="finish",Kind=StoryBeat.BeatKind.Finish}},Links=new(){new(){From="entry",To="actions"},new(){From="actions",To="line"},new(){From="line",To="finish"}}};
        var graph=Graph(false,Effect(),Effect());var codec=new StoryResourceCheckpointBindings(r=>"notifications",id=>graph);
        var store=new Store();var host=new Host{Ready=true};var runner=new StoryDurableRunner(graph,codec,store,host,"notify","scope");
        var changes=new List<StoryDurableChange>();bool persisted=true;
        runner.DurableChanged+=change=>{persisted&=store.Saved?.Revision==change.Info.Revision&&runner.DurableInfo==change.Info;changes.Add(change);};
        runner.Start();check(changes.Count==1&&store.Commits>changes.Count&&changes[0].Info.IsTerminal&&persisted,"Notifications coalesce intermediate commits and expose only the saved stable boundary");
        long before=GC.GetAllocatedBytesForCurrentThread(),sum=0;for(int i=0;i<10000;i++)sum+=runner.DurableInfo.Revision;long allocated=GC.GetAllocatedBytesForCurrentThread()-before;
        check(sum==runner.DurableInfo.Revision*10000&&allocated==0,"Reading durable metadata does not allocate or serialize a checkpoint");
        graph=Graph(true,Effect());store=new();host=new();runner=new(graph,codec,store,host,"notify","scope");changes.Clear();int errors=0,following=0;
        runner.NotificationFailed+=error=>{errors++;throw new Exception("Broken diagnostic observer");};
        runner.DurableChanged+=change=>throw new Exception("Broken subscriber");
        runner.DurableChanged+=change=>{check(Rejects(runner.Resume),"Notification handlers queue commands instead of recursively advancing the interpreter");following++;changes.Add(change);};
        runner.Start();string operation=runner.DurableInfo.OperationId;
        check(following==1&&errors==1&&runner.Active&&runner.Error.Length==0&&runner.LastNotificationError!=null,"Subscriber and diagnostic failures preserve committed execution and other subscribers");
        check(runner.Complete(operation)&&!runner.Complete(operation)&&changes.Count==2&&runner.DurableInfo.PresentationId.Length>0,"Completion notifies the final presentation once; duplicate delivery emits nothing");
        check(!runner.Respond("stale",new("a"))&&changes.Count==2,"Stale presentation replies emit no change");
        var saved=runner.LastDurable!;var restored=new StoryDurableRunner(graph,codec,store,host,"notify","scope");StoryDurableChange? restoration=null;restored.DurableChanged+=change=>restoration=change;int calls=host.Calls;
        restored.Restore(saved);check(restoration?.Kind==StoryDurableChangeKind.Restored&&restoration?.Info.Revision==saved.Revision&&host.Calls==calls,"Validated restore announces current durable metadata without effects or a new commit");
        check(restored.Respond(saved.Presentation!.Id,new("a"))&&restored.DurableInfo.IsTerminal,"Presentation completion notifies terminal state");
        restored.Detach();check(restored.DurableInfo.IsTerminal,"Detach preserves the cheap last-durable status for late readers");
        graph=Graph(false,new StoryAction{Kind=StoryAction.ActionKind.Wait,Seconds=5});store=new();host=new();runner=new(graph,codec,store,host,"timer","scope");int notifications=0;runner.DurableChanged+=change=>notifications++;runner.Start();
        var info=runner.DurableInfo;check(info.Clock=="campaign"&&info.Deadline==15&&info.OperationStatus==StoryOperationStatus.Suspended,"Notifications provide persisted clock/deadline metadata for host scheduling");
        store.Reject=true;check(Rejects(()=>runner.Complete(info.OperationId))&&notifications==1&&runner.DurableInfo==info&&runner.Operation!.Status==StoryOperationStatus.Suspended,"Failed persistence exposes no new notification, metadata, or uncommitted operation envelope");
        graph=Graph(true,Effect());store=new();host=new(){Fail=true};runner=new(graph,codec,store,host,"partial","scope");StoryDurableChange? partial=null;runner.DurableChanged+=change=>partial=change;
        check(Rejects(runner.Start)&&partial?.Info.Revision==store.Saved?.Revision&&partial?.Info.State==StoryExecution.ExecutionState.ExternalWait&&runner.Presentation==null,"A later provider fault still announces its preceding successful commit without exposing an uncommitted presentation");
        var invalid=JsonSerializer.Deserialize<StoryDurableCheckpoint>(JsonSerializer.Serialize(store.Saved))!;invalid.Interpreter.Current.Beat="missing";
        var badRestore=new StoryDurableRunner(graph,codec,store,host,"partial","scope");int badEvents=0;badRestore.DurableChanged+=change=>badEvents++;
        check(Rejects(()=>badRestore.Restore(invalid))&&badEvents==0&&!badRestore.DurableInfo.HasCheckpoint,"An invalid restore emits no durable change");
        graph=Graph(false,new StoryAction{Kind=StoryAction.ActionKind.Wait,Seconds=5});store=new();host=new();runner=new(graph,codec,store,host,"abandon","scope");changes.Clear();runner.DurableChanged+=changes.Add;runner.Start();runner.Abandon();
        check(changes.Count==2&&changes[^1].Info.Abandoned&&changes[^1].Info.IsTerminal,"Explicit abandonment emits a committed terminal notification");
    }
}
