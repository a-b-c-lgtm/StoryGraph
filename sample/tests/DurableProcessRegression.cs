using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using StoryGraphKit;
namespace StoryGraphSdkTests;
/// <summary>Invoked in three separate Godot processes by tools/verify.py.</summary>
public static class DurableProcessRegression
{
    sealed class DiskStore : IStoryDurableStore
    {
        readonly string _path;public StoryDurableCheckpoint? Saved;
        public DiskStore(string path){_path=path;if(File.Exists(path))Saved=JsonSerializer.Deserialize<StoryDurableCheckpoint>(File.ReadAllText(path));}
        public StoryVersionedFact Read(string scope,FactDefinition fact)=>new(fact.DefaultValue,0);
        public void Commit(long expected,StoryDurableCheckpoint checkpoint,IReadOnlyDictionary<string,long> reads,IReadOnlyDictionary<string,bool> writes){if((Saved?.Revision??0)!=expected||writes.Count!=0)throw new InvalidOperationException("Invalid disk commit.");File.WriteAllText(_path+".tmp",JsonSerializer.Serialize(checkpoint));File.Move(_path+".tmp",_path,true);Saved=checkpoint;}
    }
    sealed class Host : IStoryDurableHost
    {
        public string Stage="",LedgerPath="";public HashSet<string> Ledger=new();
        public bool Supports(string command)=>command=="Fixture.ChangeTokens";
        public object? Query(StoryCall call,StoryParticipantContext context)=>null;
        public string ClockDomain=>"campaign";public double Now(string domain)=>0;
        public StoryOperationResult Reconcile(StoryDurableOperation operation,StoryParticipantContext context){
            if(Stage=="write")return new(StoryOperationStatus.Suspended,"condition");
            Ledger.Add(operation.Id);File.WriteAllText(LedgerPath,JsonSerializer.Serialize(Ledger));
            if(Stage=="crash")throw new InvalidOperationException("injected crash after reward");
            return new(StoryOperationStatus.Completed,Result:"reward-applied");
        }
        public void ConfigurePresentation(StoryPresentationRequest request){}
        public StoryPresentationDecision Respond(StoryPresentationRequest request,StoryParticipantResponse response)=>new(false,false);
        public void ReleasePresentation(string requestId){}
    }
    public static bool Run(string[] args){
        int at=Array.IndexOf(args,"--sdk-durable-process");if(at<0)return false;
        string stage=args[at+1],path=args[at+2];var item=new TestItem();var input=new StoryInput{Name="amount",Kind=StoryArgument.ValueKind.Integer};
        var action=TestServices.Change(item,true,3);action.Call!.Arguments[2].Input=input;
        var child=new StoryGraph{Title="process child",Catalog=new(),Inputs=new(){input},Beats=new(){new(){Id="e",Kind=StoryBeat.BeatKind.Entry},new(){Id="a",Kind=StoryBeat.BeatKind.Actions,Actions=new(){action}},new(){Id="f",Kind=StoryBeat.BeatKind.Finish}},Links=new(){new(){From="e",To="a"},new(){From="a",To="f"}}};
        var root=new StoryGraph{Title="process root",Catalog=child.Catalog,Beats=new(){new(){Id="e",Kind=StoryBeat.BeatKind.Entry},new(){Id="c",Kind=StoryBeat.BeatKind.CallGraph,CalledGraph=child,InputValues=new(){new(){Input=input,Value=new(){Kind=StoryArgument.ValueKind.Integer,Integer=3}}}},new(){Id="f",Kind=StoryBeat.BeatKind.Finish}},Links=new(){new(){From="e",To="c"},new(){From="c",To="f",ResponseId="done"}}};
        var resources=new Dictionary<string,Resource>{{"root",root},{"child",child},{"item",item}};var codec=new StoryResourceCheckpointBindings(r=>resources.Single(p=>p.Value==r).Key,id=>resources[id]);
        var store=new DiskStore(path);var host=new Host{Stage=stage,LedgerPath=path+".ledger"};if(File.Exists(host.LedgerPath))host.Ledger=JsonSerializer.Deserialize<HashSet<string>>(File.ReadAllText(host.LedgerPath))!;
        var runner=new StoryDurableRunner(root,codec,store,host,"process-execution","campaign");
        if(stage=="write"){runner.Start();if(runner.Execution.CallDepth!=1||codec.Decode(runner.Operation!.Arguments[2]).Integer!=3)throw new InvalidOperationException("Nested input checkpoint failed.");}
        else {runner.Restore(store.Saved!);if(stage=="crash"){try{runner.Resume();throw new Exception("Expected injected crash.");}catch(InvalidOperationException e)when(e.Message.Contains("injected crash")){} }
            else{runner.Resume();if(runner.Execution.State!=StoryExecution.ExecutionState.Finished||host.Ledger.Count!=1||runner.Complete(host.Ledger.Single()))throw new InvalidOperationException("Process recovery repeated reward or accepted stale completion.");}}
        GD.Print("PASS · Separate-process durable "+stage);return true;
    }
}
