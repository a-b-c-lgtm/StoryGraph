using Godot;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
namespace StoryGraphKit;
/// <summary>Optional consumer-owned state and lifecycle integration. Gameplay is supplied by command providers.</summary>
[Tool,GlobalClass]
public partial class StoryHostAdapter : Node
{
    public StorySession Host {get;private set;}=null!;
    Dictionary<string,bool> _values=new();bool _transaction,_observingState;
    /// <summary>Whether the consumer state context is ready to accept a graph.</summary>
    public virtual bool IsBound=>true;
    /// <summary>Bind the host while it enters the tree. Overrides must call base.Attach.</summary>
    public virtual void Attach(StorySession host)=>Host=host;
    /// <summary>Connect consumer services after host children are ready.</summary>
    public virtual void Initialize(){Host.State.Committed+=Host.NotifyStateChanged;_observingState=true;}
    /// <summary>Release consumer subscriptions and owned resources during scene teardown.</summary>
    public virtual void Detach(){if(_observingState&&Host.PersistentState!=null)Host.PersistentState.Committed-=Host.NotifyStateChanged;_observingState=false;}
    /// <summary>Supply scene command/query providers before preflight. Do not retain the temporary list.</summary>
    public virtual void AddProviders(System.Collections.Generic.List<GodotObject> providers){if(Host.Bindings!=null)providers.Add(Host.Bindings);}
    /// <summary>Supply execution-only request objects after preflight; use AddProviders for scene-validated targets.</summary>
    public virtual void AddExecutionProviders(System.Collections.Generic.List<GodotObject> providers){}
    /// <summary>Optional diagnostic scope; returning null disables instrumentation.</summary>
    public virtual IDisposable? Measure(string phase)=>null;
    /// <summary>Optional consumer snapshot hook immediately before transaction begin or commit.</summary>
    public virtual void Capture(){}
    /// <summary>Start a root transaction. The default isolates pending facts and begins the optional transaction participant.</summary>
    public virtual void Begin(CutsceneDefinition definition){_values=Host.State.Begin(this,definition.Graph!.Catalog);_transaction=true;try{Host.Services?.Begin();if(Host.Bindings!=null)Host.Bindings.Scope=Host.Scope??StorySceneValidation.ScopeFor(Host);}catch{Rollback();throw;}}
    /// <summary>Bind a condition before the first graph. Custom state adapters override this without allocating built-in state.</summary>
    public virtual void PrepareCondition(StoryCondition condition){Host.State.Catalog??=condition.Catalog;if(Host.State.Catalog!=condition.Catalog)throw new InvalidOperationException("Condition and session must use the same canonical fact catalog.");}
    /// <summary>Read a canonical fact through the active state context.</summary>
    public virtual bool ReadFact(FactDefinition fact){Host.State.Catalog?.Require(fact);return _transaction?_values.GetValueOrDefault(fact.Id,fact.DefaultValue):Host.State.Read(fact);}
    /// <summary>Write a pending fact after the interpreter has checked its graph permissions.</summary>
    public virtual void WriteFact(FactDefinition fact,bool value)=>_values[fact.Id]=value;
    /// <summary>Consumer eligibility lookup by identity; graph logic uses validated fact resources.</summary>
    public virtual bool HasFact(string id)=>Host.State.Read(Host.State.Catalog?.Find(id)??throw new InvalidOperationException("Unknown fact identity: "+id));
    /// <summary>Check a stable completion identity for once-only triggers.</summary>
    public virtual bool HasCompleted(string id)=>Host.State.HasCompleted(id);
    /// <summary>Commit root effects and completion state. Nested graph returns do not call this hook.</summary>
    public virtual void Commit(CutsceneDefinition definition,string outcome){Host.Services?.Commit();Host.State.Commit(this,_values,Host.CompletionId,definition.Id);_transaction=false;}
    /// <summary>Restore consumer pending state; safe before Begin and when called repeatedly.</summary>
    public virtual void Rollback(){if(!_transaction)return;Host.State.Rollback(this);Host.Services?.Rollback();_transaction=false;}
    /// <summary>Optional consumer work after successful root commit. Does not prescribe what effect runs.</summary>
    public virtual Task AfterCommit(CancellationToken cancellation)=>Task.CompletedTask;
    /// <summary>Notify the consumer before the first line or effect.</summary>
    public virtual void Started(){}
    /// <summary>Notify the consumer after a successful commit; Release follows.</summary>
    public virtual void Completed(){}
    /// <summary>Notify the consumer after rollback; Release follows.</summary>
    public virtual void Cancelled(){}
    /// <summary>Notify the consumer after rollback; error recovery determines when Release runs.</summary>
    public virtual void Failed(){}
    /// <summary>Release consumer-owned activity reservations; must be idempotent.</summary>
    public virtual void Release(){}
}
