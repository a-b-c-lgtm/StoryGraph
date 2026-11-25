using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
namespace StoryGraphKit;
/// <summary>One task queue for all hosts; game mutations are delegated to the scene's adapter.</summary>
internal sealed class StoryLiveEffects : IStoryTaskEffects
{
    readonly StorySession _session;readonly GodotObject[] _providers;readonly Func<bool> _active;readonly List<Task> _tasks=new();
    readonly CancellationTokenSource _cancel=new();readonly StoryFlowCommands _flow;
    bool _cancelled,_disposed;
    public Task LastCall {get;private set;}=Task.CompletedTask;
    public StoryLiveEffects(StorySession session,GodotObject[] providers,Func<bool> active){_session=session;_flow=new(this);_providers=providers.Append(_flow).ToArray();_active=active;}
    public void Call(StoryAction action){if(_cancelled||!_active())throw new OperationCanceledException();LastCall=Execute(action);_tasks.Add(LastCall);}
    public Task Join()=>Task.WhenAll(_tasks.ToArray());
    public void Cancel(){if(_cancelled||_disposed)return;_cancelled=true;_cancel.Cancel();_ = DisposeAfterTasks();}
    public async Task AfterCommit(Func<CancellationToken,Task>[] work){try{if(!_cancelled&&_session.IsInsideTree())await _session.AfterCommit(work,_cancel.Token);}finally{Dispose();}}
    async Task DisposeAfterTasks(){try{await Join();}catch(Exception){/* Cancellation/failure is reported by the runner. */}finally{Dispose();}}
    void Dispose(){if(_disposed)return;_disposed=true;_flow.Dispose();_cancel.Dispose();}
    async Task Execute(StoryAction action){
        switch(action.Kind){
            case StoryAction.ActionKind.CallCommand:await StoryCommandRegistry.Invoke(action.Call!,_providers,_cancel.Token);break;
            case StoryAction.ActionKind.Wait:await Wait(action.Seconds);break;
            default:throw new InvalidOperationException("Unsupported story action: "+action.Kind);
        }
    }
    async Task Wait(double seconds){var done=new TaskCompletionSource();void Timeout()=>done.TrySetResult();var timer=_session.GetTree().CreateTimer(seconds);timer.Timeout+=Timeout;using var registration=_cancel.Token.Register(()=>done.TrySetCanceled());try{await done.Task;}finally{if(GodotObject.IsInstanceValid(timer))timer.Timeout-=Timeout;}}
}
