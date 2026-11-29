using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using StoryGraphKit;
namespace StoryGraphSdkTests;
public static class DurableRegression
{
    sealed class Store : IStoryDurableStore
    {
        public Dictionary<string,StoryDurableCheckpoint> Saved=new();public Dictionary<string,StoryVersionedFact> Facts=new();public bool Reject;
        public StoryVersionedFact Read(string scope,FactDefinition fact)=>Facts.GetValueOrDefault(scope+":"+fact.Id,new(fact.DefaultValue,0));
        public void Commit(long expected,StoryDurableCheckpoint checkpoint,IReadOnlyDictionary<string,long> reads,IReadOnlyDictionary<string,bool> writes){
            if(Reject)throw new InvalidOperationException("Injected save failure.");
            if(Saved.GetValueOrDefault(checkpoint.Execution)?.Revision is long revision?revision!=expected:expected!=0)throw new InvalidOperationException("Revision conflict.");
            foreach(var pair in reads)if(Facts.GetValueOrDefault(checkpoint.Scope+":"+pair.Key,new(false,0)).Version!=pair.Value)throw new InvalidOperationException("Fact conflict.");
            foreach(var pair in writes){string key=checkpoint.Scope+":"+pair.Key;Facts[key]=new(pair.Value,Facts.GetValueOrDefault(key,new(false,0)).Version+1);}
            Saved[checkpoint.Execution]=JsonSerializer.Deserialize<StoryDurableCheckpoint>(JsonSerializer.Serialize(checkpoint))!;
        }
    }
    sealed class Host : IStoryDurableHost
    {
        public double Time;public int Effects;public bool Ready,CrashAfterEffect;public HashSet<string> Ledger=new();public string ClockDomain=>"campaign";
        public double Now(string clock)=>clock==ClockDomain?Time:throw new InvalidOperationException("Wrong clock.");
        public bool Supports(string command)=>command=="Fixture.ChangeTokens";
        public object? Query(StoryCall call,StoryParticipantContext context)=>true;
        public StoryOperationResult Reconcile(StoryDurableOperation operation,StoryParticipantContext context){
            if(!Ready)return new(StoryOperationStatus.Suspended,"validated-condition");
            if(Ledger.Add(operation.Id))Effects++;
            if(CrashAfterEffect){CrashAfterEffect=false;throw new InvalidOperationException("Crash after effect before acknowledgement.");}
            return new(StoryOperationStatus.Completed,Result:"contributor-a");
        }
        public void ConfigurePresentation(StoryPresentationRequest request){request.RequiredParticipants=new(){"a","b"};request.Audience=new(){"a","b"};}
        public StoryPresentationDecision Respond(StoryPresentationRequest request,StoryParticipantResponse response){
            var heard=request.PolicyState.Split(',',StringSplitOptions.RemoveEmptyEntries).ToHashSet();
            if(!request.RequiredParticipants.Contains(response.Participant)||!heard.Add(response.Participant))return new(false,false);
            return new(true,heard.Count==2,response.Choice,string.Join(',',heard.OrderBy(x=>x)));
        }
        public void ReleasePresentation(string requestId){}
    }
    static bool Rejects(Action action){try{action();return false;}catch(InvalidOperationException){return true;}}
    public static void Run(Action<bool,string> check){
        var item=new TestItem();var f=new FactDefinition{Id="durable.first",Title="First"};var other=new FactDefinition{Id="durable.other",Title="Other"};var catalog=new FactCatalog{Facts=new(){f,other}};
        StoryGraph Linear(string title,params StoryAction[] actions)=>new(){Title=title,Catalog=catalog,FactAccess=new(){new(){Fact=f,Access=FactBinding.Permission.ReadWrite},new(){Fact=other,Access=FactBinding.Permission.ReadWrite}},Beats=new(){new(){Id="entry",Kind=StoryBeat.BeatKind.Entry},new(){Id="actions",Kind=StoryBeat.BeatKind.Actions,Actions=new(actions)},new(){Id="end",Kind=StoryBeat.BeatKind.Finish}},Links=new(){new(){From="entry",To="actions"},new(){From="actions",To="end"}}};
        var child=Linear("child",new(){Kind=StoryAction.ActionKind.SetFact,Fact=f},TestServices.Change(item,true,1),TestServices.Change(item,true,1));
        var quantity=new StoryInput{Name="quantity",Kind=StoryArgument.ValueKind.Integer};child.Inputs.Add(quantity);child.Beats[1].Actions[1].Call!.Arguments[2].Input=quantity;
        var root=Linear("root");root.Beats[1].Kind=StoryBeat.BeatKind.CallGraph;root.Beats[1].CalledGraph=child;root.Beats[1].InputValues.Add(new(){Input=quantity,Value=new(){Kind=StoryArgument.ValueKind.Integer,Integer=3}});root.Links[1].ResponseId="done";
        var resources=new Dictionary<string,Resource>{{"root",root},{"child",child},{"item",item}};
        var bindings=new StoryResourceCheckpointBindings(r=>resources.Single(p=>p.Value==r).Key,id=>resources[id]);var store=new Store();var host=new Host();
        StoryDurableRunner Runner(string id="run")=>new(root,bindings,store,host,id,"campaign",new(){Group="party",Policy="two-contributors",PolicyRevision="1"});
        var run=Runner();run.Start();string first=run.Operation!.Id;var saved=JsonSerializer.Deserialize<StoryDurableCheckpoint>(JsonSerializer.Serialize(run.LastDurable))!;
        check(run.Execution.CallDepth==1&&bindings.Decode(run.Operation.Arguments[2]).Integer==3&&store.Read("campaign",f).Value,"Nested durable wait commits preceding facts without holding a transaction");
        var restored=Runner();restored.Restore(saved);check(host.Effects==0&&restored.Operation!.Id==first,"Restore validates without effects and retains operation identity");
        check(restored.Complete(first,"first-result")&&!restored.Complete(first),"Duplicate/stale operation delivery advances only once");
        check(restored.Operation!.Id!=first&&restored.Execution.CallDepth==1,"Multiple actions and repeated command calls receive different occurrence identities");
        host.Ready=true;host.CrashAfterEffect=true;string second=restored.Operation.Id;check(Rejects(restored.Resume)&&host.Effects==1,"Crash injection interrupts after the authoritative effect");
        var recovery=Runner();recovery.Restore(restored.LastDurable!);recovery.Resume();check(host.Effects==1&&recovery.Execution.State==StoryExecution.ExecutionState.Finished&&host.Ledger.Contains(second),"Recovery reconciles the same ID without repeating the reward");
        var layoutCheckpoint=recovery.LastDurable!;root.Beats[0].EditorPosition=new(321,456);check(!Rejects(()=>Runner().Restore(layoutCheckpoint)),"Editor layout changes preserve durable content compatibility");
        child.Beats[1].Heading="changed content";check(Rejects(()=>Runner().Restore(saved)),"Referenced graph revision changes reject restore before effects");child.Beats[1].Heading="New beat";
        var timer=Linear("timer",new StoryAction{Kind=StoryAction.ActionKind.Wait,Seconds=10});resources["timer"]=timer;
        var timeRun=new StoryDurableRunner(timer,bindings,store,host,"timer-run","campaign");timeRun.Start();long timerRevision=timeRun.DurableInfo.Revision;host.Time=9;timeRun.Resume();
        check(timeRun.DurableInfo.Revision==timerRevision && store.Saved["timer-run"].Revision==timerRevision,
            "An unchanged timer wait does not write a checkpoint");
        check(timeRun.Operation!.Clock=="campaign"&&timeRun.Operation.Deadline==10,"Timers persist their clock domain and deadline");host.Time=10;timeRun.Resume();check(timeRun.Execution.State==StoryExecution.ExecutionState.Finished,"Campaign timer resumes only when its supplied clock reaches the deadline");
        var speaker=new CharacterDefinition{Id="speaker",DisplayName="Speaker"};var dialogue=Linear("dialogue");resources["dialogue"]=dialogue;dialogue.Cast.Add(speaker);dialogue.Beats[1].Kind=StoryBeat.BeatKind.Dialogue;dialogue.Beats[1].Character=speaker;dialogue.Beats[1].Text="Together";
        var talk=new StoryDurableRunner(dialogue,bindings,store,host,"talk","campaign");talk.Start();string request=talk.Presentation!.Id;
        check(talk.Respond(request,new("a"))&&!talk.Respond(request,new("a"))&&talk.Active,"Repeated acknowledgement cannot count as another participant");
        var talkRestored=new StoryDurableRunner(dialogue,bindings,store,host,"talk","campaign");talkRestored.Restore(talk.LastDurable!);check(!talkRestored.Respond("old-request",new("b"))&&talkRestored.Respond(request,new("b"))&&!talkRestored.Active,"Presentation membership and acknowledgement aggregation survive restart; stale requests are rejected");
        var a=Linear("a",new(){Kind=StoryAction.ActionKind.SetFact,Fact=f},new(){Kind=StoryAction.ActionKind.Wait,Seconds=2});var b=Linear("b",new(){Kind=StoryAction.ActionKind.SetFact,Fact=other},new(){Kind=StoryAction.ActionKind.Wait,Seconds=2});resources["a"]=a;resources["b"]=b;
        new StoryDurableRunner(a,bindings,store,host,"a","shared").Start();new StoryDurableRunner(b,bindings,store,host,"b","shared").Start();check(store.Read("shared",f).Value&&store.Read("shared",other).Value&&!store.Read("separate",f).Value,"Scoped patch commits preserve other executions' facts and isolate campaign scopes");
        var detach=new StoryDurableRunner(timer,bindings,store,host,"detached","campaign");detach.Start();var detachCheckpoint=detach.LastDurable!;detach.Detach();
        check(!detach.Active&&!detach.LastDurable!.Abandoned,"Detaching releases the in-memory execution without abandoning the saved quest");
        var resumed=StoryDurableRunner.FromCheckpoint(timer,bindings,store,host,detachCheckpoint);resumed.Abandon();check(store.Saved["detached"].Abandoned&&!resumed.Active,"Explicit abandonment is durably distinct from scene detach");
        var alreadyReady=Runner("already-ready");alreadyReady.Start();check(alreadyReady.Execution.State==StoryExecution.ExecutionState.Finished,"A provider condition satisfied before wait registration completes immediately");
        a.Beats[1].Actions[1].AwaitCompletion=false;check(Rejects(()=>new StoryDurableRunner(a,bindings,store,host,"invalid","shared")),"Untracked parallel commands are rejected before durable execution");
        store.Reject=true;int effects=host.Effects;check(Rejects(()=>new StoryDurableRunner(root,bindings,store,host,"save-fail","campaign").Start())&&host.Effects==effects,"Failed intent persistence prevents effect dispatch");
    }
}
