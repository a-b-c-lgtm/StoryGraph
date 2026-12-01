using Godot;
using StoryGraphKit;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace StoryGraphSdkTests;

public static class StoryDispatchPerformance
{
    public const int Batches=32, Operations=512, WarmupBatches=4;
    public const int GraphBatches=12, GraphOperations=4;
    public sealed record Metric(int batches,int operations_per_batch,double median_ns_per_operation,double p95_ns_per_operation,double median_allocated_bytes_per_operation,int gen0_collections,int gen1_collections,int gen2_collections);
    static long sink;

    static Metric Measure(Func<long> operation,int batches,int operations,int warmups)
    {
        long Batch(){long value=0;for(int i=0;i<operations;i++)value+=operation();sink=value;return value;}
        for(int i=0;i<warmups;i++)Batch();
        var times=new double[batches];var allocations=new double[batches];
        int gen0=GC.CollectionCount(0),gen1=GC.CollectionCount(1),gen2=GC.CollectionCount(2);
        for(int i=0;i<batches;i++){
            long bytes=GC.GetAllocatedBytesForCurrentThread();long start=Stopwatch.GetTimestamp();
            Batch();
            long elapsed=Stopwatch.GetTimestamp()-start;
            times[i]=elapsed*(1e9/Stopwatch.Frequency)/operations;
            allocations[i]=(GC.GetAllocatedBytesForCurrentThread()-bytes)/(double)operations;
        }
        Array.Sort(times);Array.Sort(allocations);
        return new(batches,operations,times[times.Length/2],times[(int)Math.Ceiling(times.Length*.95)-1],allocations[allocations.Length/2],GC.CollectionCount(0)-gen0,GC.CollectionCount(1)-gen1,GC.CollectionCount(2)-gen2);
    }
    static Metric Cold(Func<long> operation)=>Measure(operation,1,1,0);
    static Metric Warm(Func<long> operation,int batches,int operations)=>Measure(operation,batches,operations,WarmupBatches);
    static long Invoke(StoryCall call,GodotObject[] providers,StoryInvocationContext context)
    {
        var task=StoryCommandRegistry.Invoke(call,providers,context:context);
        if(!task.IsCompleted)throw new InvalidOperationException("Completed-task dispatch unexpectedly suspended.");
        return task.GetAwaiter().GetResult() is int value?value:0;
    }
    static StoryCall Add(){var call=new StoryCall{CommandId=DispatchBenchmarkProvider.AddId};call.Arguments[0].Integer=1;call.Arguments[1].Boolean=true;return call;}
    static StoryCall TaskCall(string id){var call=new StoryCall{CommandId=id};call.Arguments[0].Integer=1;return call;}
    static StoryCall Ready(Resource item,int expected){var call=new StoryCall{CommandId=DispatchBenchmarkProvider.ReadyId};call.Arguments[0].Reference=item;call.Arguments[1].Integer=expected;return call;}
    static StoryCall Value(int bias){var call=new StoryCall{CommandId=DispatchBenchmarkProvider.ValueId};call.Arguments[0].Integer=bias;return call;}
    static StoryCall Typed(Resource item){var call=new StoryCall{CommandId=DispatchBenchmarkProvider.TypedId};call.Arguments[0].Reference=item;call.Arguments[1].Text="Second";call.Arguments[2].Vector=new(2,3);call.Arguments[3].Colour=Colors.Red;call.Arguments[4].Number=1.5;call.Arguments[5].Text="benchmark";return call;}

    public static void Run(Node owner,string output,string scenario)
    {
        if(scenario is not ("commands" or "queries" or "graph"))throw new ArgumentException("Unknown dispatch scenario.");
        if(StoryCommandRegistry.IsPrepared)throw new InvalidOperationException("Dispatch benchmark started with a warm catalog.");
        var rows=new Dictionary<string,Metric>();
        rows["cold_catalog"]=Cold(()=>StoryCommandRegistry.Commands.Count);
        var ids=StoryCommandRegistry.Commands.Keys.OrderBy(id=>id,StringComparer.Ordinal).ToArray();
        using var item=new Resource();
        var provider=new DispatchBenchmarkProvider{Item=item};owner.AddChild(provider);
        var context=new StoryInvocationContext("benchmark","benchmark","dispatch",new());
        var extras=Enumerable.Range(0,7).Select(_=>new RefCounted()).ToArray();
        try{
            if(scenario=="commands")Commands(rows,provider,extras,context);
            else if(scenario=="queries")Queries(rows,provider,extras,context);
            else Graphs(owner,rows,provider);
            var result=new{schema=2,scenario,command_ids=ids,warmup_batches=WarmupBatches,metrics=rows,
                checks=new{effects_verified=true,results_consumed=true,cold_catalog_verified=true},sink};
            System.IO.File.WriteAllText(output,JsonSerializer.Serialize(result,new JsonSerializerOptions{WriteIndented=true}));
            GD.Print("STORYGRAPH DISPATCH BENCHMARK PASSED · "+scenario);
        }finally{
            provider.Free();foreach(var extra in extras)extra.Dispose();
        }
    }

    static void Commands(Dictionary<string,Metric> rows,DispatchBenchmarkProvider provider,RefCounted[] extras,StoryInvocationContext context)
    {
        var add=Add();var typed=Typed(provider.Item);var completed=TaskCall(DispatchBenchmarkProvider.TaskId);var result=TaskCall(DispatchBenchmarkProvider.ResultId);
        var one=new GodotObject[]{provider};
        long first=provider.Effects;
        rows["cold_first_command"]=Cold(()=>Invoke(add,one,context));
        Require(provider.Effects==first+1,"Cold command did not execute exactly once.");
        var cases=new (string Name,StoryCall Call,Func<long> Direct)[]{
            ("sync",add,()=>{provider.Add(1,true);return 0;}),
            ("typed",typed,()=>{provider.Typed(provider.Item,DispatchBenchmarkMode.Second,new(2,3),Colors.Red,1.5,"benchmark",context,default);return 0;}),
            ("completed_task",completed,()=>{provider.Completed(1,default).GetAwaiter().GetResult();return 0;}),
            ("completed_task_result",result,()=>provider.CompletedResult(1,default).GetAwaiter().GetResult())};
        foreach(var entry in cases){
            MeasureEffect("direct_"+entry.Name,entry.Direct);
            foreach(int count in new[]{1,8}){
                var providers=count==1?one:extras.Cast<GodotObject>().Append(provider).ToArray();
                MeasureEffect(entry.Name+"_providers_"+count,()=>Invoke(entry.Call,providers,context));
            }
        }
        void MeasureEffect(string name,Func<long> action){
            long before=provider.Effects;int counter=provider.Counter;
            rows[name]=Warm(action,Batches,Operations);
            long calls=(long)(Batches+WarmupBatches)*Operations;
            Require(provider.Effects-before==calls&&provider.Counter==counter+calls,name+": command count changed.");
            long expected=name.Contains("task_result")?(long)Operations*(2L*provider.Counter-Operations+1)/2:0;
            Require(sink==expected,name+": command return checksum changed.");
        }
    }

    static void Queries(Dictionary<string,Metric> rows,DispatchBenchmarkProvider provider,RefCounted[] extras,StoryInvocationContext context)
    {
        provider.Counter=17;
        var ready=Ready(provider.Item,17);var value=Value(13);var one=new GodotObject[]{provider};
        rows["cold_first_query"]=Cold(()=>Bool(ready,one));Require(sink==1,"Cold boolean query result changed.");
        var cases=new (string Name,StoryCall Call,Func<long> Direct,Func<StoryCall,GodotObject[],long> Dispatch,long Expected)[]{
            ("boolean",ready,()=>provider.IsReady(provider.Item,17)?1:0,Bool,1),
            ("numeric",value,()=>provider.Value(13),Number,30)};
        foreach(var entry in cases){
            rows["direct_"+entry.Name]=Warm(entry.Direct,Batches,Operations);Require(sink==entry.Expected*Operations,"Direct query checksum changed.");
            foreach(int count in new[]{1,8}){
                var providers=count==1?one:extras.Cast<GodotObject>().Append(provider).ToArray();
                rows[entry.Name+"_providers_"+count]=Warm(()=>entry.Dispatch(entry.Call,providers),Batches,Operations);
                Require(sink==entry.Expected*Operations,"Dispatched query checksum changed.");
            }
        }
        Require(provider.Counter==17&&provider.Effects==0,"Queries changed provider state.");
        long Bool(StoryCall call,GodotObject[] providers)=>(bool)StoryCommandRegistry.Evaluate(call,providers,context)!?1:0;
        long Number(StoryCall call,GodotObject[] providers)=>(int)StoryCommandRegistry.Evaluate(call,providers,context)!;
    }

    static void Graphs(Node owner,Dictionary<string,Metric> rows,DispatchBenchmarkProvider provider)
    {
        var session=new StorySession{Scope=owner};owner.AddChild(session);session.CommandProviders.Add(session.GetPathTo(provider));
        var graph=MixedGraph(provider.Item);var definition=new CutsceneDefinition{Id="dispatch",Graph=graph,Outcomes=new[]{"done","rejected"}};
        string outcome="";session.Finished+=value=>outcome=value;
        long Once(){
            provider.Counter=0;long before=provider.Effects;outcome="";
            var run=session.Run(definition);
            Require(run.IsCompletedSuccessfully&&run.Result&&outcome=="done"&&provider.Counter==2&&provider.Effects==before+2,"Mixed graph skipped a call/query or suspended unexpectedly.");
            return provider.Counter;
        }
        try{
            rows["cold_mixed_graph"]=Cold(Once);
            rows["warm_mixed_graph"]=Warm(Once,GraphBatches,GraphOperations);
            Require(sink==2*GraphOperations,"Mixed graph checksum changed.");
            var control=new StoryGraph{Title="Dispatch control",Catalog=graph.Catalog};
            for(int i=0;i<8;i++){
                control.Beats.Add(new(){Id="b"+i,Kind=i==0?StoryBeat.BeatKind.Entry:i==7?StoryBeat.BeatKind.Finish:StoryBeat.BeatKind.Relay});
                if(i>0)control.Links.Add(new(){From="b"+(i-1),To="b"+i});
            }
            var controlDefinition=new CutsceneDefinition{Id="dispatch",Graph=control,Outcomes=new[]{"done"}};
            long Control(){
                provider.Counter=0;long effects=provider.Effects;outcome="";
                var run=session.Run(controlDefinition);
                Require(run.IsCompletedSuccessfully&&run.Result&&outcome=="done"&&provider.Counter==0&&provider.Effects==effects,"Command-free control executed an effect or failed.");
                return 0;
            }
            rows["warm_control_graph"]=Warm(Control,GraphBatches,GraphOperations);
            Require(sink==0,"Command-free graph checksum changed.");
        }finally{session.Free();}
    }
    static StoryGraph MixedGraph(Resource item,int readyExpected=1,int valueExpected=2)
    {
        var graph=new StoryGraph{Title="Dispatch benchmark",Catalog=new()};
        graph.Beats=new(){
            new(){Id="entry",Kind=StoryBeat.BeatKind.Entry},
            new(){Id="add",Kind=StoryBeat.BeatKind.Actions,Actions=new(){new(){Kind=StoryAction.ActionKind.CallCommand,Call=Typed(item)}}},
            new(){Id="ready",Kind=StoryBeat.BeatKind.Condition,Predicate=new(){Kind=StoryPredicate.PredicateKind.Call,Call=Ready(item,readyExpected)}},
            new(){Id="task",Kind=StoryBeat.BeatKind.Actions,Actions=new(){new(){Kind=StoryAction.ActionKind.CallCommand,Call=TaskCall(DispatchBenchmarkProvider.TaskId)}}},
            new(){Id="value",Kind=StoryBeat.BeatKind.Condition,Predicate=new(){Kind=StoryPredicate.PredicateKind.NumberCompare,Call=Value(0),Compare=StoryPredicate.Comparison.Equal,Number=valueExpected}},
            new(){Id="relay",Kind=StoryBeat.BeatKind.Relay},
            new(){Id="done",Kind=StoryBeat.BeatKind.Finish,Outcome="done"},
            new(){Id="rejected",Kind=StoryBeat.BeatKind.Finish,Outcome="rejected"}};
        graph.Links=new(){new(){From="entry",To="add"},new(){From="add",To="ready"},new(){From="ready",To="task"},new(){From="ready",Port=1,To="rejected"},new(){From="task",To="value"},new(){From="value",To="relay"},new(){From="value",Port=1,To="rejected"},new(){From="relay",To="done"}};
        return graph;
    }
    public static void Verify(Node owner,Action<bool,string> check)
    {
        using var item=new Resource();var provider=new DispatchBenchmarkProvider{Item=item};owner.AddChild(provider);
        var context=new StoryInvocationContext("test","test","dispatch",new());var providers=new GodotObject[]{provider};
        try{
            Invoke(Add(),providers,context);Invoke(Typed(item),providers,context);Invoke(TaskCall(DispatchBenchmarkProvider.TaskId),providers,context);
            long result=Invoke(TaskCall(DispatchBenchmarkProvider.ResultId),providers,context);
            check(provider.Effects==4&&result==4,"Dispatch benchmark commands verify primitive/resource/enum arguments, completed Task and Task<T> results");
            check((bool)StoryCommandRegistry.Evaluate(Ready(item,4),providers)!&&(int)StoryCommandRegistry.Evaluate(Value(3),providers)! ==7,"Dispatch benchmark boolean and numeric query results are consumed");
            var rows=new Dictionary<string,Metric>();Graphs(owner,rows,provider);
            check(rows.ContainsKey("warm_mixed_graph"),"Dispatch benchmark executes real session commands and condition queries through an eight-beat graph");
            bool Rejects(int ready,int value,int effects){
                var session=new StorySession{Scope=owner};owner.AddChild(session);session.CommandProviders.Add(session.GetPathTo(provider));
                string outcome="";session.Finished+=result=>outcome=result;provider.Counter=0;long before=provider.Effects;
                try{var run=session.Run(new(){Id="dispatch",Graph=MixedGraph(item,ready,value),Outcomes=new[]{"done","rejected"}});return run.IsCompletedSuccessfully&&run.Result&&outcome=="rejected"&&provider.Effects-before==effects;}
                finally{session.Free();}
            }
            check(Rejects(999,2,1)&&Rejects(1,999,2),"Dispatch benchmark negative branches prove both boolean and numeric queries actually execute");
        }finally{provider.Free();}
    }
    static void Require(bool condition,string message){if(!condition)throw new InvalidOperationException(message);}
}
