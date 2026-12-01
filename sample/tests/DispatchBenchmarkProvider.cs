using Godot;
using StoryGraphKit;
using System;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;

namespace StoryGraphSdkTests;

public enum DispatchBenchmarkMode { First, Second }

/// <summary>Small observable effects and pure queries shared by both dispatch implementations.</summary>
public partial class DispatchBenchmarkProvider : Node
{
    public const string AddId="Benchmark.Dispatch.Add", TypedId="Benchmark.Dispatch.Typed",
        TaskId="Benchmark.Dispatch.Task", ResultId="Benchmark.Dispatch.TaskResult",
        ReadyId="Benchmark.Dispatch.Ready", ValueId="Benchmark.Dispatch.Value";
    public long Effects;
    public int Counter;
    public Resource Item=null!;

    [StoryCallable(AddId),MethodImpl(MethodImplOptions.NoInlining)]
    public void Add(int amount,bool enabled){if(enabled){Counter+=amount;Effects++;}}

    [StoryCallable(TypedId),MethodImpl(MethodImplOptions.NoInlining)]
    public void Typed(Resource item,DispatchBenchmarkMode mode,Vector2 position,Color tint,double amount,string label,StoryInvocationContext context,CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        if(!ReferenceEquals(item,Item)||mode!=DispatchBenchmarkMode.Second||position!=new Vector2(2,3)||tint!=Colors.Red||amount!=1.5||label!="benchmark"||context.ScopeId!="dispatch")
            throw new InvalidOperationException("Typed dispatch changed an argument.");
        Counter++;Effects++;
    }

    [StoryCallable(TaskId),MethodImpl(MethodImplOptions.NoInlining)]
    public Task Completed(int amount,CancellationToken cancellation){cancellation.ThrowIfCancellationRequested();Counter+=amount;Effects++;return Task.CompletedTask;}

    [StoryCallable(ResultId),MethodImpl(MethodImplOptions.NoInlining)]
    public Task<int> CompletedResult(int amount,CancellationToken cancellation){cancellation.ThrowIfCancellationRequested();Counter+=amount;Effects++;return Task.FromResult(Counter);}

    [StoryCallable(ReadyId,true),MethodImpl(MethodImplOptions.NoInlining)]
    public bool IsReady(Resource item,int expected)=>ReferenceEquals(item,Item)&&Counter==expected;

    [StoryCallable(ValueId,true),MethodImpl(MethodImplOptions.NoInlining)]
    public int Value(int bias)=>Counter+bias;
}
