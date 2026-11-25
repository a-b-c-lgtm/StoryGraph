using Godot;
using System;
using System.Threading;
using System.Threading.Tasks;
using StoryGraphKit;
namespace StoryGraphSdkTests;

public partial class HostTestAdapter : StoryHostAdapter
{
    public int Begins,Commits,Rollbacks,Starts,Releases,Failures;public bool RejectEffect;
    public override void Begin(CutsceneDefinition definition){base.Begin(definition);Begins++;}
    public override void Commit(CutsceneDefinition definition,string outcome){base.Commit(definition,outcome);Commits++;}
    public override void Rollback(){base.Rollback();Rollbacks++;}
    public override void Started()=>Starts++;
    public override void Release()=>Releases++;
    public override void Failed()=>Failures++;
    public override void AddProviders(System.Collections.Generic.List<GodotObject> providers){base.AddProviders(providers);providers.Add(this);}
    [StoryCallable("Fixture.Effect")]
    public Task Effect(CancellationToken cancellation)=>RejectEffect?Task.FromException(new System.InvalidOperationException("Test service rejected the change.")):Task.CompletedTask;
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
        check(await session.Start(definition)&&adapter.Begins==1&&adapter.Commits==1&&adapter.Starts==1&&adapter.Releases==1,"Package host drives an injected adapter through one complete lifecycle");
        check(session.State.Read(fact)&&session.HasCompleted(definition.Id),"Adapter commits facts and completion identity through the shared host");
        session.Runner.Cancel();session.Runner.Cancel();check(!session.Active,"Repeated teardown after completion is safe");
        int began=adapter.Begins;var staged=session.StartStaged(definition);session.Runner.Cancel();await staged;
        check(adapter.Begins==began&&!session.Runner.Starting,"Canceling staged preflight never starts a transaction");
        adapter.RejectEffect=true;string failure="";session.Failed+=message=>failure=message;
        definition=Definition(Graph(new(){Kind=StoryAction.ActionKind.SetFact,Fact=fact,Value=false},new(){Kind=StoryAction.ActionKind.CallCommand,Call=new(){CommandId="Fixture.Effect"}}));
        await session.Start(definition);
        check(session.Faulted&&!session.Active&&adapter.Failures==1&&failure.Contains("rejected"),"Adapter effect failures reach the common failure lifecycle");
        check(session.State.Read(fact)&&!session.HasCompleted(definition.Id),"Failed effects roll back pending facts without recording completion");
        session.ClearFailure();check(!session.Faulted&&!session.InputBlocked,"Failure recovery releases the reusable host");
        check(adapter.PostCommits==1,"Generic post-commit hooks run only after a successful transaction");
        var copy=GraphCopy.Of(definition.Graph!);check(copy.Beats[1].Actions[1].Call!.CommandId=="Fixture.Effect","Consumer command calls survive graph snapshots without core action extensions");
        session.QueueFree();await root.ToSignal(root.GetTree(),SceneTree.SignalName.ProcessFrame);
    }
}
