using Godot;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
namespace StoryGraphKit;
/// <summary>Optional deferred work. Runs only after successful root commit; cancellation/failure discards
/// pending work. Providers supply effects, including any consumer-specific travel or scene policy.</summary>
[Tool,GlobalClass]
public partial class StoryAfterCommitQueue : StorySessionComponent
{
    readonly List<Func<CancellationToken,Task>> _work=new();readonly HashSet<object> _keys=new(ReferenceEqualityComparer.Instance);
    IDisposable? _registration;
    static readonly Func<CancellationToken,Task> NoWork=_=>Task.CompletedTask;
    protected override void ConnectSession(){_registration=Host.RegisterAfterCommitSource(Capture);Host.Began+=Clear;Host.Cancelled+=Clear;Host.Failed+=Failed;}
    void Failed(string error)=>Clear();
    void Clear(){_work.Clear();_keys.Clear();}
    public void Enqueue(Func<CancellationToken,Task> work,object? uniqueKey=null){if(!Host.Active)throw new InvalidOperationException("Deferred work requires an active story.");if(uniqueKey!=null&&!_keys.Add(uniqueKey))throw new InvalidOperationException("This deferred effect is already queued for the story.");_work.Add(work);}
    Func<CancellationToken,Task> Capture(){if(_work.Count==0){Clear();return NoWork;}var pending=_work.ToArray();Clear();return cancellation=>Flush(pending,cancellation);}
    static async Task Flush(Func<CancellationToken,Task>[] pending,CancellationToken cancellation){foreach(var work in pending){cancellation.ThrowIfCancellationRequested();await work(cancellation);}}
    protected override void DisconnectSession(){_registration?.Dispose();_registration=null;Host.Began-=Clear;Host.Cancelled-=Clear;Host.Failed-=Failed;Clear();}
}
