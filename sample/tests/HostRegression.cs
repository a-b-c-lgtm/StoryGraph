using Godot;
using System;
using System.Threading;
using System.Threading.Tasks;
using StoryGraphKit;
namespace StoryGraphSdkTests;

public partial class HostTestAdapter : StoryHostAdapter
{
    public int Begins,Commits,Rollbacks,Starts,Releases,Failures;public bool RejectEffect;
    public override void Rollback(){base.Rollback();Rollbacks++;}
    public override void CommitCheckpoint(CutsceneDefinition definition,StoryDurableCheckpoint checkpoint,System.Collections.Generic.IReadOnlyDictionary<string,bool> writes){base.CommitCheckpoint(definition,checkpoint,writes);Begins++;if(checkpoint.Interpreter.State==StoryExecution.ExecutionState.Finished)Commits++;}
    public override void Started()=>Starts++;
    public override void Release()=>Releases++;
    public override void Failed()=>Failures++;
    public override void AddProviders(System.Collections.Generic.List<GodotObject> providers){base.AddProviders(providers);providers.Add(this);}
    public StoryInvocationContext? Invocation;
    [StoryCallable("Fixture.Effect")]
    public Task Effect(StoryInvocationContext context,CancellationToken cancellation){Invocation=context;return RejectEffect?Task.FromException(new System.InvalidOperationException("Test service rejected the change.")):Task.CompletedTask;}
    public override Task AfterCommit(CancellationToken cancellation){PostCommits++;return Task.CompletedTask;}
    public int PostCommits;

}
public static class HostRegression
{
    public static async Task Run(Node root,Action<bool,string> check){
        var fact=new FactDefinition{Id="host.ready"};var catalog=new FactCatalog{Facts=new(){fact}};
        var adapter=new HostTestAdapter();var session=new StorySession{Scope=root,Adapter=adapter};session.AddChild(adapter);root.AddChild(session);
        StoryGraph Graph(params StoryAction[] actions)=>new(){Catalog=catalog,FactAccess=new(){new(){Fact=fact,Access=FactBinding.Permission.ReadWrite}},Beats=new(){new(){Id="entry",Kind=StoryBeat.BeatKind.Entry},new(){Id="action",Kind=StoryBeat.BeatKind.Actions,Actions=new(actions)},new(){Id="finish",Kind=StoryBeat.BeatKind.Finish}},Links=new(){new(){From="entry",To="action"},new(){From="action",To="finish"}}};
        CutsceneDefinition Definition(StoryGraph graph)=>new(){Id=Guid.NewGuid().ToString("N"),Graph=graph,Outcomes=new[]{"done"},AllowCancel=true};
        var definition=Definition(Graph(new StoryAction{Kind=StoryAction.ActionKind.SetFact,Fact=fact,Value=true}));
        Action<StoryDurableChange> recursiveCancel=_=>session.Runner.Cancel();int observedChanges=0;
        session.DurableChanged+=recursiveCancel;session.DurableChanged+=_=>observedChanges++;
        var started=await session.Start(definition);session.DurableChanged-=recursiveCancel;
        check(observedChanges==1&&session.LastDurableNotificationError is InvalidOperationException,"Local-session notification handlers cannot cancel a committed execution during delivery");check(started&&adapter.Begins==1&&adapter.Commits==1&&adapter.Starts==1&&adapter.Releases==1,$"Package host checkpoint lifecycle: started={started} saves={adapter.Begins} commits={adapter.Commits} starts={adapter.Starts} releases={adapter.Releases} error={session.Runner.DurableExecution?.Error}");
        check(session.State.Read(fact)&&session.HasCompleted(definition.Id),"Adapter commits facts and completion identity through the shared host");
        session.Runner.Cancel();session.Runner.Cancel();check(!session.Active,"Repeated teardown after completion is safe");
        int began=adapter.Begins;var staged=session.StartStaged(definition);session.Runner.Cancel();await staged;
        check(adapter.Begins==began&&!session.Runner.Starting,"Canceling staged preflight never starts a transaction");
        adapter.RejectEffect=true;string failure="";session.Failed+=message=>failure=message;
        definition=Definition(Graph(new(){Kind=StoryAction.ActionKind.SetFact,Fact=fact,Value=false},new(){Kind=StoryAction.ActionKind.CallCommand,Call=new(){CommandId="Fixture.Effect"}}));
        await session.Start(definition);
        check(session.Faulted&&!session.Active&&adapter.Failures==1&&failure.Contains("rejected"),"Adapter effect failures reach the common failure lifecycle");
        check(adapter.Invocation!=null&&adapter.Invocation.OperationId.Length>0&&adapter.Invocation.ScopeId==definition.Id&&new StoryCall{CommandId="Fixture.Effect"}.Arguments.Count==0,"Provider invocation context is injected by the host and never exposed as an authored argument");
        check(!session.State.Read(fact)&&!session.HasCompleted(definition.Id),"Failed effects preserve facts committed at the previous segment without recording completion");
        session.ClearFailure();check(!session.Faulted&&!session.InputBlocked,"Failure recovery releases the reusable host");
        check(adapter.PostCommits==1,"Generic post-commit hooks run only after a successful transaction");
        var copy=GraphCopy.Of(definition.Graph!);check(copy.Beats[1].Actions[1].Call!.CommandId=="Fixture.Effect","Consumer command calls survive graph snapshots without core action extensions");
        async Task Frame() => await root.ToSignal(root.GetTree(), SceneTree.SignalName.ProcessFrame);
        var dialogue = Definition(StoryPerformance.Graph(3));
        int checkpointsBefore = adapter.Begins;
        var cancelledRun = session.RunStaged(dialogue);
        for (int frame = 0; frame < 20 && session.Runner.DurableExecution?.Execution.State != StoryExecution.ExecutionState.Dialogue; frame++)
            await Frame();
        var pending = session.Runner.DurableExecution!;
        check(pending.Execution.State == StoryExecution.ExecutionState.Dialogue && pending.LastDurable == null,
            "Staged activation can reach the first dialogue on a frame before its checkpoint commit");
        session.Runner.Cancel();
        check(!await cancelledRun && adapter.Begins == checkpointsBefore,
            "Cancelling before the first staged commit leaves no checkpoint behind");

        ulong committedFrame = 0, lineFrame = 0;
        void Committed(StoryDurableChange change)
        {
            if (change.Info.PresentationId.Length != 0) committedFrame = Engine.GetProcessFrames();
        }
        void Presented() => lineFrame = Engine.GetProcessFrames();
        session.DurableChanged += Committed;
        session.LineShown += Presented;
        var stagedRun = session.RunStaged(dialogue);
        for (int frame = 0; frame < 20 && lineFrame == 0; frame++) await Frame();
        session.DurableChanged -= Committed;
        session.LineShown -= Presented;
        check(committedFrame != 0 && lineFrame > committedFrame &&
            session.Runner.DurableExecution?.LastDurable?.Presentation != null,
            "Staged activation commits the first request before presenting on a later frame");
        await session.Runner.Advance();
        check(await stagedRun, "A staged dialogue completes through the ordinary runner");
        session.QueueFree();await root.ToSignal(root.GetTree(),SceneTree.SignalName.ProcessFrame);
        await VerifyApproachZone(root, check);
        var oldIntegration = StoryHostIntegration.Current;
        var integration = new WarmupHostIntegration();
        StoryHostIntegration.Current = integration;
        bool wasPaused = root.GetTree().Paused;
        try
        {
            int children = root.GetTree().Root.GetChildCount();
            root.GetTree().Paused = true;
            var firstWarmup = StoryWarmup.PrepareAsync(root.GetTree());
            var secondWarmup = StoryWarmup.PrepareAsync(root.GetTree());
            check(ReferenceEquals(firstWarmup, secondWarmup), "Concurrent warm-up callers share the same probe");
            await firstWarmup;
            await Frame();
            check(integration.Calls == 0 && root.GetTree().Root.GetChildCount() == children,
                "Warm-up completes in a paused tree, bypasses game integration, and releases its viewport");
            check(ReferenceEquals(firstWarmup, StoryWarmup.PrepareAsync(root.GetTree())),
                "A later warm-up request returns the completed task");
        }
        finally
        {
            root.GetTree().Paused = wasPaused;
            StoryHostIntegration.Current = oldIntegration;
        }
    }

    sealed class WarmupHostIntegration : StoryHostIntegration
    {
        internal int Calls;
        public override System.Collections.Generic.List<string> ValidateScene(StoryGraph graph, Node scope,
            Node? session, System.Collections.Generic.IEnumerable<GodotObject>? providers = null)
        {
            Calls++;
            return base.ValidateScene(graph, scope, session, providers);
        }
    }

    static async Task VerifyApproachZone(Node owner, Action<bool, string> check)
    {
        using var profile = StoryGraphKit.Diagnostics.StoryProfiler.Start("approach-zone-regression");
        var scope = new Node2D();
        owner.AddChild(scope);
        var queue = new StoryPreparationQueue { RegisterSceneGraphs = false };
        var adapter = new HostTestAdapter { Name = "Provider" };
        var session = new StorySession { Adapter = adapter, CommandProviders = new() { "Provider" } };
        session.AddChild(adapter);
        scope.AddChild(queue);
        scope.AddChild(session);

        StoryTrigger AddTrigger(string id)
        {
            var trigger = new StoryTrigger
            {
                Session = session,
                Repeat = StoryTrigger.RepeatPolicy.EveryActivation,
                Definition = new() { Id = id, Graph = StoryPerformance.Graph(3, identity: id), Outcomes = new[] { "done" } }
            };
            scope.AddChild(trigger);
            return trigger;
        }

        var approached = AddTrigger("approached");
        var untouched = AddTrigger("untouched");
        var area = new Area2D { CollisionLayer = 0, CollisionMask = 1 };
        area.AddChild(new CollisionShape2D { Shape = new CircleShape2D { Radius = 10 } });
        area.AddChild(new StoryPreparationZone { Trigger = approached });
        var player = new CharacterBody2D { Position = new Vector2(100, 0) };
        player.AddChild(new CollisionShape2D { Shape = new CircleShape2D { Radius = 1 } });
        scope.AddChild(area);
        scope.AddChild(player);

        async Task Frame() => await owner.ToSignal(owner.GetTree(), SceneTree.SignalName.ProcessFrame);
        async Task WaitUntil(Func<bool> condition)
        {
            for (int i = 0; i < 120 && !condition(); i++) await Frame();
        }

        await Frame();
        check(queue.PendingCount == 0 && queue.ReadyCount == 0,
            "Targeted preparation leaves unapproached interactions unqueued");
        player.Position = Vector2.Zero;
        await WaitUntil(() => approached.IsInteractionPrepared);
        check(approached.IsInteractionPrepared && queue.IsPrepared(approached.Definition!.Graph!) &&
            !untouched.IsInteractionPrepared && !queue.IsPrepared(untouched.Definition!.Graph!),
            "A player entering an approach zone prepares only its graph and scene interaction");
        check(adapter.Starts == 0 && adapter.Begins == 0 && session.Execution == null,
            "Approach preparation never starts a story or commits a checkpoint");

        var run = approached.Run();
        await WaitUntil(() => session.Runner.Line != null || run.IsCompleted);
        check(session.Runner.Line != null && adapter.Begins == 1 &&
            profile.Sample().Timings.ContainsKey("interaction preparation reuse"),
            "Activation reuses the prepared scene providers and commits its dialogue");
        await session.Runner.Advance();
        check(await run, "A prepared interaction completes normally");

        // Move the authored provider to a new path before activation. The old preparation
        // must be ignored even though this interaction still has a prepared graph snapshot.
        adapter.Name = "MovedProvider";
        session.CommandProviders[0] = "MovedProvider";
        check(!approached.IsInteractionPrepared && queue.IsPrepared(approached.Definition!.Graph!),
            "Changed provider paths invalidate interaction preparation independently of the graph snapshot");
        long reused = profile.Sample().Timings["interaction preparation reuse"].Count;
        var fallback = approached.Run();
        await WaitUntil(() => session.Runner.Line != null || fallback.IsCompleted);
        check(session.Runner.Line != null && profile.Sample().Timings["interaction preparation reuse"].Count == reused,
            "An activation with changed scene bindings collects current providers");
        await session.Runner.Advance();
        check(await fallback, "The live provider fallback completes normally");

        // A second interaction can still activate without an approach hint.
        var unhinted = untouched.Run();
        await WaitUntil(() => session.Runner.Line != null || unhinted.IsCompleted);
        check(queue.IsPrepared(untouched.Definition!.Graph!) && session.Runner.Line != null,
            "Direct activation still prepares and runs an unapproached interaction");
        await session.Runner.Advance();
        check(await unhinted, "The unapproached interaction completes normally");
        scope.QueueFree();
        await Frame();
        await Frame();
    }
}
